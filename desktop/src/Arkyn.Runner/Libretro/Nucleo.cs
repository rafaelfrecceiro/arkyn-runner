// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Entrada;
using Arkyn.Runner.Video;
using static SDL.SDL3;

namespace Arkyn.Runner.Libretro;

/// <summary>Núcleo ausente ou inválido (código de saída 10).</summary>
internal sealed class NucleoInvalidoException(string mensagem, Exception? interna = null) : Exception(mensagem, interna);

/// <param name="Dispositivo">(v10, T-159) <c>entrada.dispositivo</c> do pedido: o tipo de controle pedido na porta 1
/// (<c>"dualshock"</c> no PS1); nulo = o padrão (RetroPad).</param>
internal sealed record ConfigNucleo(string PastaSistema, string PastaSaves, IReadOnlyDictionary<string, string>? Opcoes = null, double HzTela = 60,
    string? Dispositivo = null, bool PermitirOpenGl = false);

/// <summary>Um tipo de controle que o núcleo publica numa porta (<c>retro_controller_description</c>).</summary>
internal readonly record struct DescricaoControle(string Nome, uint Id);

/// <summary>
/// Host de um núcleo libretro carregado com <see cref="NativeLibrary"/>. Os callbacks da API são estáticos
/// (<c>UnmanagedCallersOnly</c>) e encaminham para <see cref="Atual"/>: um núcleo por processo (ADR-001).
/// Toda chamada ao núcleo acontece na thread que o carregou (§6.4).
/// </summary>
internal sealed unsafe class Nucleo : IDisposable, Video.IQuadroNucleo
{
    private const int MaxArgsLog = 12;

    public static Nucleo? Atual { get; private set; }

    private readonly nint _lib;
    private readonly ConfigNucleo _config;
    private readonly nint _pastaSistema;
    private readonly nint _pastaSaves;
    private void* _romNativa;
    private nint _caminhoRom;
    private Rom? _rom;
    private bool _jogoCarregado;

    private readonly delegate* unmanaged[Cdecl]<void> _init, _deinit, _run, _reset, _unloadGame;
    private readonly delegate* unmanaged[Cdecl]<uint> _apiVersion;
    private readonly delegate* unmanaged[Cdecl]<RetroSystemInfo*, void> _getSystemInfo;
    private readonly delegate* unmanaged[Cdecl]<RetroSystemAvInfo*, void> _getAvInfo;
    private readonly delegate* unmanaged[Cdecl]<uint, uint, void> _setControllerPortDevice;
    private readonly delegate* unmanaged[Cdecl]<nuint> _serializeSize;
    private readonly delegate* unmanaged[Cdecl]<void*, nuint, byte> _serialize, _unserialize;
    private readonly delegate* unmanaged[Cdecl]<RetroGameInfo*, byte> _loadGame;
    private readonly delegate* unmanaged[Cdecl]<uint, void*> _getMemoryData;
    private readonly delegate* unmanaged[Cdecl]<uint, nuint> _getMemorySize;

    private byte[] _quadro = [];
    private VideoOpenGl? _videoOpenGl;
    private bool _contextoIniciado;
    private bool _negociacaoOpenGlEncerrada;
    private bool _pixelsOpenGlPendentes;
    private FormatoPixel _formatoSoftware = FormatoPixel.Rgb1555;
    public RetroHwRender? PedidoOpenGl { get; private set; }
    public bool UltimoQuadroOpenGl { get; private set; }
    public long NumeroQuadroOpenGl { get; private set; }
    private short[] _audio = new short[8192];

    private Nucleo(nint lib, ConfigNucleo config)
    {
        _lib = lib;
        _config = config;
        Opcoes = new Opcoes(config.Opcoes);
        _pastaSistema = Marshal.StringToCoTaskMemUTF8(config.PastaSistema);
        _pastaSaves = Marshal.StringToCoTaskMemUTF8(config.PastaSaves);

        _init = (delegate* unmanaged[Cdecl]<void>)Exportacao("retro_init");
        _deinit = (delegate* unmanaged[Cdecl]<void>)Exportacao("retro_deinit");
        _run = (delegate* unmanaged[Cdecl]<void>)Exportacao("retro_run");
        _reset = (delegate* unmanaged[Cdecl]<void>)Exportacao("retro_reset");
        _unloadGame = (delegate* unmanaged[Cdecl]<void>)Exportacao("retro_unload_game");
        _apiVersion = (delegate* unmanaged[Cdecl]<uint>)Exportacao("retro_api_version");
        _getSystemInfo = (delegate* unmanaged[Cdecl]<RetroSystemInfo*, void>)Exportacao("retro_get_system_info");
        _getAvInfo = (delegate* unmanaged[Cdecl]<RetroSystemAvInfo*, void>)Exportacao("retro_get_system_av_info");
        _setControllerPortDevice = (delegate* unmanaged[Cdecl]<uint, uint, void>)Exportacao("retro_set_controller_port_device");
        _serializeSize = (delegate* unmanaged[Cdecl]<nuint>)Exportacao("retro_serialize_size");
        _serialize = (delegate* unmanaged[Cdecl]<void*, nuint, byte>)Exportacao("retro_serialize");
        _unserialize = (delegate* unmanaged[Cdecl]<void*, nuint, byte>)Exportacao("retro_unserialize");
        _loadGame = (delegate* unmanaged[Cdecl]<RetroGameInfo*, byte>)Exportacao("retro_load_game");
        _getMemoryData = (delegate* unmanaged[Cdecl]<uint, void*>)Exportacao("retro_get_memory_data");
        _getMemorySize = (delegate* unmanaged[Cdecl]<uint, nuint>)Exportacao("retro_get_memory_size");
    }

    // ---------- Estado público ----------

    public Opcoes Opcoes { get; }
    public string NomeNucleo { get; private set; } = "";
    public string VersaoNucleo { get; private set; } = "";
    public bool PrecisaCaminho { get; private set; }

    /// <summary><c>valid_extensions</c> do núcleo (ex.: <c>"gb|gbc|dmg"</c>): escolhe a entrada certa dentro de um zip.</summary>
    public string ExtensoesValidas { get; private set; } = "";
    public RetroSystemAvInfo Av { get; private set; }
    public FormatoPixel Formato => UltimoQuadroOpenGl ? FormatoPixel.Xrgb8888 : _formatoSoftware;
    public ulong QuirksSerializacao { get; private set; }
    public IEntradaRetroPad? Entrada { get; set; }

    /// <summary>(T-159) Os tipos de controle que o núcleo publicou para a porta 1 em <c>SET_CONTROLLER_INFO</c> (vazio se não publicou).</summary>
    public IReadOnlyList<DescricaoControle> ControlesPorta1 { get; private set; } = [];

    /// <summary>
    /// (T-117) A interface de discos que o núcleo registrou: a estendida, ou a antiga como reserva. Nula em núcleo de
    /// cartucho. Quantos discos e em qual está só valem depois do <see cref="CarregarJogo"/>.
    /// </summary>
    public IControleDiscos? Discos { get; private set; }

    /// <summary>O caminho que o núcleo recebeu no <c>retro_load_game</c> (o <c>.m3u</c> dos discos; o extraído, se veio num zip).</summary>
    public string CaminhoJogo => _rom?.Caminho ?? "";
    internal byte[]? DadosRom => _rom?.Dados;

    internal Conquistas.Rcheevos.Descritor[] MapaMemoria { get; private set; } = [];
    internal bool? AceitaConquistas { get; private set; }

    internal void MemoriaParaConquistas(uint tipo, Conquistas.Rcheevos.Memoria* info)
    {
        info->Tamanho = _getMemorySize(tipo);
        info->Ponteiro = (nint)_getMemoryData(tipo);
    }

    /// <summary>
    /// (v21, T-176) Chamado com o caminho que o núcleo vai receber, logo antes do <c>retro_load_game</c>: é a hora de pôr no
    /// diretório de save os arquivos que o núcleo lê no load (<see cref="Saves.SalvosSessao"/>).
    /// </summary>
    public Action<string>? AntesDoLoad { get; set; }

    /// <summary>Último quadro, compactado (pitch = largura × bytes por pixel).</summary>
    public ReadOnlySpan<byte> Quadro
    {
        get
        {
            var tamanho = checked(LarguraQuadro * AlturaQuadro * BytesPorPixel);
            if (_pixelsOpenGlPendentes)
            {
                if (_quadro.Length < tamanho)
                {
                    _quadro = new byte[tamanho];
                }
                _videoOpenGl!.LerQuadro(_quadro.AsSpan(0, tamanho), LarguraQuadro, AlturaQuadro);
                _pixelsOpenGlPendentes = false;
            }
            return _quadro.AsSpan(0, tamanho);
        }
    }
    public int LarguraQuadro { get; private set; }
    public int AlturaQuadro { get; private set; }
    public int BytesPorPixel => Formato == FormatoPixel.Xrgb8888 ? 4 : 2;
    public bool QuadroNovo { get; set; }
    public float Aspecto => Av.Geometry.AspectRatio;
    public long QuadrosRepetidos { get; private set; }

    /// <summary>Amostras estéreo (L,R intercaladas) produzidas desde o último <see cref="DescartarAudio"/>.</summary>
    public ReadOnlySpan<short> Audio => _audio.AsSpan(0, AmostrasAudio * 2);
    public int AmostrasAudio { get; private set; }

    /// <summary>Comandos de ambiente pedidos: comando → (vezes, respondido com sucesso).</summary>
    public SortedDictionary<uint, (int Vezes, bool Suportado)> Ambiente { get; } = [];

    // ---------- Ciclo de vida ----------

    /// <exception cref="NucleoInvalidoException">DLL ausente, que não carrega, sem as exportações da API ou de outra versão (código 10).</exception>
    public static Nucleo Carregar(string dll, ConfigNucleo config)
    {
        if (Atual is not null)
        {
            throw new InvalidOperationException("Já há um núcleo carregado neste processo.");
        }
        var caminho = Path.GetFullPath(dll);
        if (!File.Exists(caminho))
        {
            throw new NucleoInvalidoException($"Núcleo não encontrado: {caminho}");
        }
        nint lib;
        try
        {
            lib = NativeLibrary.Load(caminho);
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        {
            throw new NucleoInvalidoException($"O núcleo não carrega ({caminho}): {ex.Message}", ex);
        }
        Nucleo n;
        try
        {
            n = new Nucleo(lib, config);
        }
        catch (EntryPointNotFoundException ex)
        {
            NativeLibrary.Free(lib);
            throw new NucleoInvalidoException($"Núcleo inválido ({caminho}): {ex.Message}", ex);
        }
        var versao = n._apiVersion();
        if (versao != Retro.VersaoApi)
        {
            NativeLibrary.Free(lib);
            throw new NucleoInvalidoException($"API libretro {versao} não suportada ({caminho}).");
        }
        Atual = n;
        n.Iniciar();
        return n;
    }

    private bool _bloquearExtracao;

    private void Iniciar()
    {

        var setEnv = (delegate* unmanaged[Cdecl]<delegate* unmanaged[Cdecl]<uint, void*, byte>, void>)Exportacao("retro_set_environment");
        setEnv(&CbAmbiente);

        RetroSystemInfo info;
        _getSystemInfo(&info);
        NomeNucleo = Marshal.PtrToStringUTF8((nint)info.LibraryName) ?? "?";
        VersaoNucleo = Marshal.PtrToStringUTF8((nint)info.LibraryVersion) ?? "?";
        PrecisaCaminho = info.NeedFullpath != 0;
        _bloquearExtracao = info.BlockExtract != 0;
        ExtensoesValidas = Marshal.PtrToStringUTF8((nint)info.ValidExtensions) ?? "";

        _init();

        ((delegate* unmanaged[Cdecl]<delegate* unmanaged[Cdecl]<void*, uint, uint, nuint, void>, void>)Exportacao("retro_set_video_refresh"))(&CbVideo);
        ((delegate* unmanaged[Cdecl]<delegate* unmanaged[Cdecl]<short, short, void>, void>)Exportacao("retro_set_audio_sample"))(&CbAudioAmostra);
        ((delegate* unmanaged[Cdecl]<delegate* unmanaged[Cdecl]<short*, nuint, nuint>, void>)Exportacao("retro_set_audio_sample_batch"))(&CbAudioLote);
        ((delegate* unmanaged[Cdecl]<delegate* unmanaged[Cdecl]<void>, void>)Exportacao("retro_set_input_poll"))(&CbEntradaPoll);
        ((delegate* unmanaged[Cdecl]<delegate* unmanaged[Cdecl]<uint, uint, uint, uint, short>, void>)Exportacao("retro_set_input_state"))(&CbEntradaEstado);

        Log.Info($"Núcleo {NomeNucleo} {VersaoNucleo} (precisa de caminho: {PrecisaCaminho})");
    }

    /// <summary>
    /// Carrega a ROM (em memória, salvo se o núcleo pedir caminho; zip aberto por <see cref="Libretro.Rom"/>).
    /// Falso = o núcleo recusou (código 13).
    /// </summary>
    /// <param name="tmp">Onde extrair um zip quando o núcleo pede caminho (padrão: <c>%TEMP%\Arkyn</c>).</param>
    /// <exception cref="RomIlegivelException">Arquivo ausente, ilegível ou zip sem entrada aceita (código 12).</exception>
    public bool CarregarJogo(string rom, string? tmp = null)
    {
        if (_rom is not null)
        {
            throw new InvalidOperationException("Já há um jogo carregado neste núcleo.");
        }
        _rom = Libretro.Rom.Abrir(rom, PrecisaCaminho, ExtensoesValidas, tmp ?? Path.Combine(Path.GetTempPath(), "Arkyn"),
            _bloquearExtracao);
        _caminhoRom = Marshal.StringToCoTaskMemUTF8(_rom.Caminho);
        var info = new RetroGameInfo { Path = (byte*)_caminhoRom };
        if (_rom.Dados is { } bytes)
        {
            _romNativa = NativeMemory.Alloc((nuint)Math.Max(1, bytes.Length));
            bytes.CopyTo(new Span<byte>(_romNativa, bytes.Length));
            info.Data = _romNativa;
            info.Size = (nuint)bytes.Length;
        }
        Log.Info($"ROM: {(_rom.Dados is null ? "pelo caminho" : $"em memória ({_rom.Dados.Length:N0} bytes)")} · {_rom.Caminho}");
        // (v10, T-159) O dispositivo pedido vai antes do retro_load_game (§6.3) e de novo depois: o PCSX ReARMed volta todas
        // as portas para o controle padrão dentro do retro_load_game, e só o pedido de depois vale nele (como no RetroArch).
        var dispositivo = EscolherDispositivo(ControlesPorta1, _config.Dispositivo, out var aviso);
        if (aviso is not null)
        {
            Log.Aviso(aviso);
        }
        if (dispositivo is { } antes)
        {
            _setControllerPortDevice(0, antes.Id);
        }
        AntesDoLoad?.Invoke(_rom.Caminho);
        if (_loadGame(&info) == 0)
        {
            return false;
        }
        _jogoCarregado = true;

        RetroSystemAvInfo av;
        _getAvInfo(&av);
        Av = av;
        var g = av.Geometry;
        if (PedidoOpenGl is null)
        {
            _quadro = new byte[g.MaxWidth * g.MaxHeight * 4];
        }
        _setControllerPortDevice(0, dispositivo?.Id ?? Retro.DispositivoJoypad);
        if (dispositivo is { } d)
        {
            Log.Info($"Controle na porta 1: {d.Nome} (dispositivo {d.Id}).");
        }
        _negociacaoOpenGlEncerrada = true;
        Log.Info($"Jogo carregado: {g.BaseWidth}x{g.BaseHeight} (máx {g.MaxWidth}x{g.MaxHeight}, aspecto {g.AspectRatio:0.###}), {av.Timing.Fps:0.####} fps, {av.Timing.SampleRate:0.##} Hz, pixel {Formato}");
        return true;
    }

    /// <summary>
    /// (T-159) O tipo de controle pedido entre os que o núcleo publica na porta 1: o nome igual (sem caixa) e, na falta, o
    /// que contém o nome. Nulo = o padrão (RetroPad); pedido que o núcleo não publica devolve nulo e o <paramref name="aviso"/>.
    /// </summary>
    internal static DescricaoControle? EscolherDispositivo(IReadOnlyList<DescricaoControle> publicados, string? pedido, out string? aviso)
    {
        aviso = null;
        if (string.IsNullOrWhiteSpace(pedido))
        {
            return null;
        }
        foreach (var d in publicados)
        {
            if (string.Equals(d.Nome, pedido, StringComparison.OrdinalIgnoreCase))
            {
                return d;
            }
        }
        foreach (var d in publicados)
        {
            if (d.Nome.Contains(pedido, StringComparison.OrdinalIgnoreCase))
            {
                return d;
            }
        }
        aviso = publicados.Count == 0
            ? $"Controle \"{pedido}\" pedido, mas o núcleo não publica tipos de controle: fica o padrão do núcleo."
            : $"Controle \"{pedido}\" pedido, mas o núcleo só publica {string.Join(", ", publicados.Select(x => x.Nome))} na porta 1: fica o padrão do núcleo.";
        return null;
    }

    public void LigarOpenGl(VideoOpenGl video)
    {
        var pedido = PedidoOpenGl ?? throw new InvalidOperationException("O núcleo não pediu OpenGL.");
        _videoOpenGl = video;
        using var contexto = new ContextoNucleo(video);
        pedido.Reset();
        _contextoIniciado = true;
    }

    public void Rodar()
    {
        using var contexto = new ContextoNucleo(_videoOpenGl);
        _run();
    }

    public void Reiniciar()
    {
        using var contexto = new ContextoNucleo(_videoOpenGl);
        _reset();
    }

    private readonly ref struct ContextoNucleo
    {
        private readonly VideoOpenGl? _video;

        public ContextoNucleo(VideoOpenGl? video)
        {
            _video = video;
            _video?.UsarNucleo();
        }

        public void Dispose() => _video?.UsarRenderer();
    }

    public void DescartarAudio() => AmostrasAudio = 0;

    public byte[] Serializar()
    {
        using var contexto = new ContextoNucleo(_videoOpenGl);
        var tamanho = _serializeSize();
        var dados = new byte[(int)tamanho];
        fixed (byte* p = dados)
        {
            if (_serialize(p, tamanho) == 0)
            {
                throw new InvalidOperationException("retro_serialize falhou.");
            }
        }
        return dados;
    }

    /// <summary>Tamanho do estado agora (<c>retro_serialize_size</c>); alguns núcleos mudam depois dos primeiros quadros.</summary>
    public int TamanhoEstado => (int)_serializeSize();

    /// <summary>Serializa no buffer do chamador, sem alocar (rewind). Falso se o núcleo recusar.</summary>
    public bool SerializarEm(Span<byte> destino)
    {
        using var contexto = new ContextoNucleo(_videoOpenGl);
        fixed (byte* p = destino)
        {
            return _serialize(p, (nuint)destino.Length) != 0;
        }
    }

    public bool Desserializar(ReadOnlySpan<byte> dados)
    {
        using var contexto = new ContextoNucleo(_videoOpenGl);
        fixed (byte* p = dados)
        {
            return _unserialize(p, (nuint)dados.Length) != 0;
        }
    }

    public ReadOnlySpan<byte> Memoria(uint id)
    {
        var p = _getMemoryData(id);
        var t = _getMemorySize(id);
        return p == null || t == 0 ? [] : new ReadOnlySpan<byte>(p, (int)t);
    }

    /// <summary>A mesma memória, para escrever (o <c>.srm</c> volta para a SAVE_RAM logo depois do <c>retro_load_game</c>).</summary>
    public Span<byte> MemoriaGravavel(uint id)
    {
        var p = _getMemoryData(id);
        var t = _getMemorySize(id);
        return p == null || t == 0 ? [] : new Span<byte>(p, (int)t);
    }

    public void Dispose()
    {
        using (new ContextoNucleo(_videoOpenGl))
        {
            // O PPSSPP descarta o objeto que recebe context_destroy dentro de retro_unload_game.
            if (_contextoIniciado && PedidoOpenGl is { } pedido && pedido.Destruir != null)
            {
                pedido.Destruir();
                _contextoIniciado = false;
            }
            if (_jogoCarregado)
            {
                _unloadGame();
                _jogoCarregado = false;
            }
            _deinit();
        }
        NativeLibrary.Free(_lib);
        if (_romNativa != null)
        {
            NativeMemory.Free(_romNativa);
            _romNativa = null;
        }
        Marshal.FreeCoTaskMem(_caminhoRom);
        _rom?.Dispose(); // depois do unload: o núcleo pode estar com o arquivo extraído aberto
        _rom = null;
        // _pastaSistema/_pastaSaves e os valores de opções ficam vivos até o fim do processo: o núcleo pode ter guardado o ponteiro.
        Atual = null;
    }

    /// <summary>
    /// <c>SET_CONTROLLER_INFO</c>: um <c>retro_controller_info</c> por porta, terminado por um com <c>types</c> nulo. Só a
    /// porta 1 interessa (o Arkyn tem um jogador).
    /// </summary>
    private static List<DescricaoControle> LerControlesPorta1(RetroControllerInfo* info)
    {
        var lista = new List<DescricaoControle>();
        if (info == null || info->Types == null)
        {
            return lista;
        }
        for (var i = 0u; i < info->NumTypes && i < 64; i++)
        {
            var d = info->Types[i];
            if (Marshal.PtrToStringUTF8((nint)d.Desc) is { Length: > 0 } nome)
            {
                lista.Add(new DescricaoControle(nome, d.Id));
            }
        }
        return lista;
    }

    private nint Exportacao(string nome) =>
        NativeLibrary.TryGetExport(_lib, nome, out var p) ? p : throw new EntryPointNotFoundException($"O núcleo não exporta {nome}.");

    // ---------- Ambiente ----------

    private bool TratarAmbiente(uint comando, void* dados)
    {
        const uint setHwRenderExperimental = ComandosAmbiente.SetHwRender | Retro.Experimental;
        var ok = comando switch
        {
            ComandosAmbiente.SetHwSharedContext => _config.PermitirOpenGl,
            setHwRenderExperimental => NegociarOpenGl((RetroHwRender*)dados, experimental: true),
            _ => Responder(comando & ~Retro.Experimental, dados),
        };
        var chave = comando == ComandosAmbiente.SetHwSharedContext ? comando : comando & ~Retro.Experimental;
        Ambiente[chave] = Ambiente.TryGetValue(chave, out var r) ? (r.Vezes + 1, ok) : (1, ok);
        return ok;
    }

    private bool Responder(uint cmd, void* dados)
    {
        switch (cmd)
        {
            case ComandosAmbiente.GetCanDupe:
            case ComandosAmbiente.GetJitCapable:
                *(byte*)dados = 1;
                return true;
            case ComandosAmbiente.GetOverscan:
            case ComandosAmbiente.GetFastforwarding:
                *(byte*)dados = 0;
                return true;
            case ComandosAmbiente.SetControllerInfo:
                ControlesPorta1 = LerControlesPorta1((RetroControllerInfo*)dados);
                return true;
            case ComandosAmbiente.SetMemoryMaps:
                if (dados != null)
                {
                    var mapa = (Conquistas.Rcheevos.Mapa*)dados;
                    MapaMemoria = mapa->Regioes == null ? [] :
                        new ReadOnlySpan<Conquistas.Rcheevos.Descritor>(mapa->Regioes, checked((int)mapa->Quantidade)).ToArray();
                }
                return true;
            case ComandosAmbiente.SetSupportAchievements:
                AceitaConquistas = dados != null && *(byte*)dados != 0;
                return true;
            case ComandosAmbiente.SetPerformanceLevel:
            case ComandosAmbiente.SetInputDescriptors:
            case ComandosAmbiente.SetSubsystemInfo:
            case ComandosAmbiente.SetCoreOptionsDisplay:
            case ComandosAmbiente.SetCoreOptionsUpdateDisplayCallback:
            case ComandosAmbiente.GetInputBitmasks:
                return true;
            case ComandosAmbiente.SetSupportNoGame:
                return true; // anotado; o Arkyn sempre carrega um jogo
            case ComandosAmbiente.GetSystemDirectory:
                *(nint*)dados = _pastaSistema;
                return true;
            case ComandosAmbiente.GetSaveDirectory:
                *(nint*)dados = _pastaSaves;
                return true;
            case ComandosAmbiente.SetPixelFormat:
                var f = *(int*)dados;
                if (f is < 0 or > 2)
                {
                    return false;
                }
                _formatoSoftware = (FormatoPixel)f;
                return true;
            case ComandosAmbiente.GetVariable:
                return Opcoes.Responder((RetroVariable*)dados);
            case ComandosAmbiente.SetVariables:
                Opcoes.DeclararLegado((RetroVariable*)dados);
                return true;
            case ComandosAmbiente.SetVariable:
                // dados nulo = o núcleo só pergunta se o host aceita
                return dados == null || Opcoes.Definir((RetroVariable*)dados);
            case ComandosAmbiente.GetVariableUpdate:
                *(byte*)dados = Opcoes.Alteradas ? (byte)1 : (byte)0;
                Opcoes.Alteradas = false;
                return true;
            case ComandosAmbiente.GetCoreOptionsVersion:
                *(uint*)dados = 2;
                return true;
            case ComandosAmbiente.SetCoreOptions:
                Opcoes.DeclararV1((byte*)dados);
                return true;
            case ComandosAmbiente.SetCoreOptionsIntl:
                Opcoes.DeclararV1(*(byte**)dados); // { us*, local* }: usa o us
                return true;
            case ComandosAmbiente.SetCoreOptionsV2:
                Opcoes.DeclararV2((byte*)dados);
                return true;
            case ComandosAmbiente.SetCoreOptionsV2Intl:
                Opcoes.DeclararV2(*(byte**)dados);
                return true;
            case ComandosAmbiente.GetLogInterface:
                *(nint*)dados = (nint)(delegate* unmanaged[Cdecl]<uint, byte*, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, void>)&CbLog;
                return true;
            case ComandosAmbiente.GetRumbleInterface:
                *(nint*)dados = (nint)(delegate* unmanaged[Cdecl]<uint, int, ushort, byte>)&CbRumble;
                return true;
            case ComandosAmbiente.GetInputDeviceCapabilities:
                *(ulong*)dados = (1UL << (int)Retro.DispositivoJoypad) | (1UL << (int)Retro.DispositivoAnalogico);
                return true;
            case ComandosAmbiente.GetLanguage:
                *(uint*)dados = Retro.IdiomaPortuguesBrasil;
                return true;
            case ComandosAmbiente.GetAudioVideoEnable:
                *(int*)dados = 3; // vídeo + áudio
                return true;
            case ComandosAmbiente.GetTargetRefreshRate:
                *(float*)dados = (float)_config.HzTela;
                return true;
            case ComandosAmbiente.GetInputMaxUsers:
                *(uint*)dados = 1;
                return true;
            case ComandosAmbiente.GetSavestateContext:
                *(int*)dados = 0; // RETRO_SAVESTATE_CONTEXT_NORMAL
                return true;
            case ComandosAmbiente.GetMessageInterfaceVersion:
                *(uint*)dados = 1;
                return true;
            case ComandosAmbiente.SetMessage:
                Log.Nucleo("MSG", Marshal.PtrToStringUTF8((nint)((RetroMessage*)dados)->Msg) ?? "");
                return true;
            case ComandosAmbiente.SetMessageExt:
                Log.Nucleo("MSG", Marshal.PtrToStringUTF8(*(nint*)dados) ?? "");
                return true;
            case ComandosAmbiente.SetSerializationQuirks:
                QuirksSerializacao = *(ulong*)dados;
                return true;
            case ComandosAmbiente.SetGeometry:
                var av = Av;
                var g = *(RetroGameGeometry*)dados;
                av.Geometry = g with { MaxWidth = av.Geometry.MaxWidth, MaxHeight = av.Geometry.MaxHeight };
                Av = av;
                return true;
            case ComandosAmbiente.SetSystemAvInfo:
                var novoAv = *(RetroSystemAvInfo*)dados;
                if (_videoOpenGl is { } gl)
                {
                    // Preserva a miniatura anterior enquanto o núcleo ainda não entregou a nova resolução.
                    if (_pixelsOpenGlPendentes)
                    {
                        _ = Quadro;
                    }
                    gl.Redimensionar(novoAv.Geometry);
                }
                else if (PedidoOpenGl is null)
                {
                    _quadro = new byte[novoAv.Geometry.MaxWidth * novoAv.Geometry.MaxHeight * 4];
                }
                Av = novoAv;
                return true;
            case ComandosAmbiente.GetDiskControlInterfaceVersion:
                *(uint*)dados = 1; // T-117: a interface estendida (com rótulo e disco inicial)
                return true;
            case ComandosAmbiente.SetDiskControlExtInterface:
                return RegistrarDiscos(ControleDiscosLibretro.DeEstendida((RetroDiskControlExtCallback*)dados));
            case ComandosAmbiente.SetDiskControlInterface:
                // Reserva: núcleo que não conhece a estendida. Se ele mandar as duas, fica a estendida.
                return Discos is ControleDiscosLibretro { Estendida: true } || RegistrarDiscos(ControleDiscosLibretro.DeBasica((RetroDiskControlCallback*)dados));
            case ComandosAmbiente.GetPreferredHwRender when _config.PermitirOpenGl && dados != null:
                *(ContextoHw*)dados = ContextoHw.OpenGlCore;
                return true;
            case ComandosAmbiente.SetHwRender:
                return NegociarOpenGl((RetroHwRender*)dados);
            default:
                return false;
        }
    }

    private bool NegociarOpenGl(RetroHwRender* dados, bool experimental = false)
    {
        if (!_config.PermitirOpenGl || dados == null || _negociacaoOpenGlEncerrada)
        {
            return false;
        }
        // A ABI experimental antiga termina no campo depth.
        var pedido = experimental
            ? new RetroHwRender { Tipo = dados->Tipo, Reset = dados->Reset, Profundidade = dados->Profundidade }
            : *dados;
        if (pedido.Tipo is not (ContextoHw.OpenGl or ContextoHw.OpenGlCore)
            || pedido.Reset == null || (pedido.Tipo == ContextoHw.OpenGlCore
                && (pedido.VersaoMaior < 3 || pedido.VersaoMaior > int.MaxValue || pedido.VersaoMenor > int.MaxValue)))
        {
            Log.Aviso($"Contexto de vídeo do núcleo não suportado: {pedido.Tipo} {pedido.VersaoMaior}.{pedido.VersaoMenor}.");
            return false;
        }

        dados->Framebuffer = &CbFramebuffer;
        dados->Endereco = &CbEnderecoGl;
        PedidoOpenGl = pedido;
        return true;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nuint CbFramebuffer() => Atual?._videoOpenGl?.IdFramebuffer ?? 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint CbEnderecoGl(byte* nome) =>
        nome == null ? 0 : SDL_GL_GetProcAddress(Marshal.PtrToStringUTF8((nint)nome)!);

    private bool RegistrarDiscos(ControleDiscosLibretro? controle)
    {
        if (controle is null)
        {
            Log.Aviso("Interface de discos do núcleo incompleta: sem troca de disco.");
            return false;
        }
        Discos = controle;
        Log.Info($"Interface de discos do núcleo: {(controle.Estendida ? "estendida" : "antiga (reserva)")}.");
        return true;
    }

    // ---------- Callbacks ----------

    private void ReceberQuadro(void* dados, uint largura, uint altura, nuint pitch)
    {
        if (dados == null)
        {
            QuadrosRepetidos++; // GET_CAN_DUPE: repete o anterior
            QuadroNovo = true;
            return;
        }
        if (dados == (void*)(nint)(-1)) // RETRO_HW_FRAME_BUFFER_VALID
        {
            if (_videoOpenGl is not { } gl || !gl.Cabe(largura, altura))
            {
                throw new FalhaMidiaException($"Quadro OpenGL inválido ({largura}x{altura}).");
            }
            gl.ConcluirQuadro();
            LarguraQuadro = (int)largura;
            AlturaQuadro = (int)altura;
            UltimoQuadroOpenGl = true;
            NumeroQuadroOpenGl++;
            _pixelsOpenGlPendentes = true;
            QuadroNovo = true;
            return;
        }
        UltimoQuadroOpenGl = false;
        _pixelsOpenGlPendentes = false;
        var bpp = BytesPorPixel;
        var linha = (int)largura * bpp;
        var total = linha * (int)altura;
        if (_quadro.Length < total)
        {
            _quadro = new byte[total];
        }
        var origem = (byte*)dados;
        fixed (byte* destino = _quadro)
        {
            if ((int)pitch == linha)
            {
                Buffer.MemoryCopy(origem, destino, _quadro.Length, total);
            }
            else
            {
                for (var y = 0; y < altura; y++)
                {
                    Buffer.MemoryCopy(origem + (y * (long)pitch), destino + (y * linha), linha, linha);
                }
            }
        }
        LarguraQuadro = (int)largura;
        AlturaQuadro = (int)altura;
        QuadroNovo = true;
    }

    private void ReceberAudio(short* dados, int amostras)
    {
        var necessario = (AmostrasAudio + amostras) * 2;
        if (_audio.Length < necessario)
        {
            Array.Resize(ref _audio, Math.Max(necessario, _audio.Length * 2));
        }
        new ReadOnlySpan<short>(dados, amostras * 2).CopyTo(_audio.AsSpan(AmostrasAudio * 2));
        AmostrasAudio += amostras;
    }

    private short EstadoEntrada(uint porta, uint dispositivo, uint indice, uint id)
    {
        var e = Entrada;
        if (e is null)
        {
            return 0;
        }
        switch (dispositivo & 0xFF)
        {
            case Retro.DispositivoJoypad:
                var botoes = e.Botoes(porta);
                return id == Retro.Mascara ? (short)botoes : (short)((botoes >> (int)id) & 1);
            case Retro.DispositivoAnalogico:
                return e.Analogico(porta, indice, id);
            default:
                return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte CbAmbiente(uint comando, void* dados)
    {
        try
        {
            return Atual?.TratarAmbiente(comando, dados) == true ? (byte)1 : (byte)0;
        }
        catch (Exception ex)
        {
            Log.Erro($"Ambiente {ComandosAmbiente.Nome(comando)}: {ex.Message}");
            return 0;
        }
    }

    // T-147 (A-12): vídeo, áudio e entrada protegidos como o CbAmbiente: exceção vira linha no log e resposta neutra
    // (FalhasCallback), nunca FailFast do processo.

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void CbVideo(void* dados, uint largura, uint altura, nuint pitch)
    {
        try
        {
            Atual?.ReceberQuadro(dados, largura, altura, pitch);
        }
        catch (Exception ex)
        {
            FalhasCallback.Registrar(CallbackNucleo.Video, ex); // neutro: fica o quadro anterior
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void CbAudioAmostra(short esquerda, short direita)
    {
        try
        {
            short* par = stackalloc short[2] { esquerda, direita };
            Atual?.ReceberAudio(par, 1);
        }
        catch (Exception ex)
        {
            FalhasCallback.Registrar(CallbackNucleo.AudioAmostra, ex);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nuint CbAudioLote(short* dados, nuint amostras)
    {
        try
        {
            Atual?.ReceberAudio(dados, (int)amostras);
        }
        catch (Exception ex)
        {
            FalhasCallback.Registrar(CallbackNucleo.AudioLote, ex); // neutro: o lote some, mas conta como consumido
        }
        return amostras;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void CbEntradaPoll()
    {
        try
        {
            Atual?.Entrada?.Atualizar();
        }
        catch (Exception ex)
        {
            FalhasCallback.Registrar(CallbackNucleo.EntradaPoll, ex);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static short CbEntradaEstado(uint porta, uint dispositivo, uint indice, uint id)
    {
        try
        {
            return Atual?.EstadoEntrada(porta, dispositivo, indice, id) ?? 0;
        }
        catch (Exception ex)
        {
            FalhasCallback.Registrar(CallbackNucleo.EntradaEstado, ex);
            return 0; // neutro: nada apertado
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte CbRumble(uint porta, int efeito, ushort forca) => 1;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void CbLog(uint nivel, byte* formato, nint a0, nint a1, nint a2, nint a3, nint a4, nint a5, nint a6, nint a7, nint a8, nint a9, nint a10, nint a11)
    {
        try
        {
            ReadOnlySpan<nint> args = [a0, a1, a2, a3, a4, a5, a6, a7, a8, a9, a10, a11];
            var texto = FormatoC.Formatar(formato, args[..MaxArgsLog]);
            Log.Nucleo(nivel switch { 0 => "DBG", 1 => "INF", 2 => "AVI", _ => "ERR" }, texto);
        }
        catch
        {
            // log do núcleo nunca derruba o jogo
        }
    }
}

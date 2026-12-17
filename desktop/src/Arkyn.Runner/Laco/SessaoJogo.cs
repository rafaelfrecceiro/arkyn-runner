// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Runner.Audio;
using Arkyn.Runner.Conquistas;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Energia;
using Arkyn.Runner.Entrada;
using Arkyn.Runner.Hud;
using Arkyn.Runner.Libretro;
using Arkyn.Runner.Painel;
using Arkyn.Runner.Pipe;
using Arkyn.Runner.Saves;
using Arkyn.Runner.Video;

namespace Arkyn.Runner.Laco;

/// <summary>
/// (T-147) Uma sessão de jogo montada a partir das <see cref="OpcoesJogo"/> e do <see cref="JogoCarregado"/>: janela,
/// HUD, energia, entrada e atalhos, saves rápidos e capturas, o painel do Shell, áudio com controle de taxa, rewind e
/// aceleração, e o estado do laço. Cada volta é um <see cref="PassoQuadro"/> (a ordem fixa entrada → núcleo → captura
/// → vídeo); em volta dele ficam os eventos da SDL, o pipe do Shell e as pausas (painel, tela apagada).
/// Os modos de medição, vitrine e spike entram como <see cref="IModoLaco"/> (<see cref="ModosLaco"/>), fora do caminho
/// de produção: com o pedido do Shell, a lista é vazia.
/// </summary>
/// <remarks>Partes: montagem e ciclo (aqui), <c>.Volta</c> (eventos, pipe e atalhos), <c>.Passo</c> (as etapas do passo) e <c>.Saida</c>.</remarks>
internal sealed partial class SessaoJogo : IDisposable
{
    /// <summary>Segundos iniciais fora da medição (o núcleo e o dispositivo de áudio se acomodam).</summary>
    public const double AquecimentoS = 2.0;

    private readonly List<IDisposable> _descartaveis = []; // na ordem de criação; o Dispose vai ao contrário
    private readonly OpcoesJogo _o;
    private readonly JogoCarregado _jogo;
    private readonly CanalPipe? _canal;
    private readonly GravadorSaves _gravador;
    private readonly ModosLaco _modos;
    private readonly VideoSdl _video;
    private readonly EnergiaNoJogo _energia;
    private readonly EntradaSdl _entradaSdl;
    private readonly EntradaTecladoJogo? _tecladoJogo;
    private readonly Turbo? _turbo; // v28 (T-224): só com a lista do pedido
    private readonly EntradaComLatch _entrada;
    private readonly MaquinaAtalhos _atalhos;
    private readonly SavesRapidos _rapidos;
    private readonly SessaoPainel? _painel;
    private readonly TratadorComandos? _tratador;
    private readonly Ritmo _ritmo;
    private readonly AudioSdl _audio;
    private readonly ControleTaxa _drc;
    private readonly TransicaoAudio _transicao;
    private readonly double _alvoMs;
    private readonly int _amostrasPorQuadro;
    private readonly NucleoNoRewind _nucleoRewind;
    private readonly SessaoConquistas? _conquistas;
    private readonly AcelerarNoPainel _acelerarNoPainel = new(); // T-163: o acelerar volta como estava ao fechar o painel
    private readonly PassoQuadro _passo;
    private readonly AberturaJogo? _abertura; // v12 (T-194): só com abertura no pedido e o pipe do Shell
    private bool _rodando = true;
    private bool _saiuPeloAtalho;

    public SessaoJogo(OpcoesJogo o, JogoCarregado jogo, CanalPipe? canal, GravadorSaves gravador, ModosLaco modos)
    {
        (_o, _jogo, _canal, _gravador, _modos) = (o, jogo, canal, gravador, modos);
        try
        {
            var (larguraJanela, alturaJanela) = LacoJogo.TamanhoJanela();
            _abertura = o.FusaoAberturaMs is { } fusao && canal is not null ? new AberturaJogo(fusao) : null;
            _video = jogo.Video ?? Guardar(new VideoSdl(o.TelaCheia, larguraJanela, alturaJanela, escondida: _abertura is not null));
            _video.Sistema = o.Sistema;
            if (o.Imagem is { } ajustes)
            {
                _video.DefinirAjustes(ajustes); // v12 (T-197): área e filtro do sistema
            }
            Hud = Guardar(new HudJogo(_video)); // pílulas do alto (T-033), cola (T-104) e o chip do acelerar (T-162)
            _energia = Guardar(EnergiaNoJogo.Ligar(Nucleo, Slots, Sram, gravador, () => PodeGravar)); // tela apagando ou suspensão: auto-save e pausa (T-034)
            _entradaSdl = Guardar(new EntradaSdl());
            if (o.BotoesJogo is { } botoes)
            {
                _tecladoJogo = new EntradaTecladoJogo(botoes, LacoJogo.Scancode, o.Sistema);
            }
            // v28 (§6.4 "Turbo", ADR-029): sem a lista, ou com ela vazia, o filtro nem é montado.
            _turbo = o.BotoesJogo?.Turbo is { Count: > 0 } turbo ? new Turbo(turbo) : null;
            Log.Info(Turbo.Linha(_turbo?.Botoes));
            _entrada = MontarEntrada();
            _atalhos = LacoJogo.CriarAtalhos(o.Controles); // T-032/T-096: combos retidos, botões reservados, teclas e paddles (§6.4)
            _entrada.Atalhos = _atalhos;
            Hud.AnimacoesReduzidas = o.AnimacoesReduzidas; // T-201: as pílulas só esmaecem
            Avisos = new AvisosHud(Hud.Agora); // T-096: pílulas de aviso das funções da central (T-201: no relógio do HUD)
            Hud.Avisos = Avisos;
            // T-104: a cola de atalhos no HUD, com os controles do pedido e o que o sistema tem (RN-01).
            Hud.Cola = new ConfigCola(o.Controles ?? RegrasControles.Padrao,
                new RecursosCola(o.Rewind, o.Velocidades ?? [o.Velocidade], o.Slots?.Quantidade ?? 0, ColaSistema.Itens(o.Sistema)));
            _rapidos = new SavesRapidos(Slots, Avisos, comRewind: o.Rewind); // T-134: com rewind, o carregar ensina a desfazer
            Capturas = new Capturas(o.PastaCapturas, o.NomeJogo, gravador, Avisos);
            FonteQuadro = new FonteEstadoNucleo(Nucleo);
            if (canal is not null)
            {
                Directory.CreateDirectory(o.PastaTmp);
                _painel = new SessaoPainel(canal, _video.Hwnd, o.PastaTmp, _entrada, _video.GravarComoNaTela);
                _entrada.MudouNoNucleo = SessaoPainel.RegistrarNucleo;
                canal.Chegou = LacoJogo.Acordar;
                _tratador = new TratadorComandos(canal.Enviar, Slots, o.Velocidades ?? [o.Velocidade], o.Velocidade, _jogo.Discos);
            }

            var fps = Nucleo.Av.Timing.Fps;
            _ritmo = new Ritmo(fps, _video.HzTela);
            Log.Info(_ritmo.Sincronizado
                ? $"Ritmo: sincronizado ao vsync, 1 quadro a cada {_ritmo.VsyncsPorQuadro} vsync(s); fps efetivo {_video.HzTela / _ritmo.VsyncsPorQuadro:0.####} (núcleo {fps:0.####}); razão base do áudio {_ritmo.RazaoAudioBase:0.00000}"
                : $"Ritmo: relógio (tela {_video.HzTela:0.###} Hz não é múltiplo de {fps:0.####} fps)");
            var taxa = Nucleo.Av.Timing.SampleRate;
            _audio = Guardar(new AudioSdl((int)Math.Round(taxa), o.Volume));
            _alvoMs = 3 * 1000.0 / fps;
            _drc = new ControleTaxa(_ritmo.RazaoAudioBase, _alvoMs);
            _audio.DefinirRazao(_ritmo.RazaoAudioBase);
            Log.Info($"Áudio: alvo da fila {_alvoMs:0.0} ms (3 quadros), desvio máx ±{_drc.DesvioMaximo:P1}");
            _amostrasPorQuadro = (int)Math.Round(taxa / fps);
            _transicao = new TransicaoAudio((int)Math.Round(taxa)); // som ↔ silêncio sem estalo (T-031)

            // O anel é criado e aquecido (primeira chamada do LZ4) antes do primeiro present (§6.4).
            _nucleoRewind = new NucleoNoRewind(Nucleo);
            Rewind = o.Rewind ? CriarRewind(_nucleoRewind, o, fps) : null;
            if (!o.Rewind)
            {
                Log.Info("Rewind desligado: o sistema não tem recursos.rewind (o M1 é ignorado).");
            }
            Aceleracao = new Aceleracao(_ritmo.Sincronizado ? _video.HzTela / _ritmo.VsyncsPorQuadro : fps);
            _conquistas = SessaoConquistas.Iniciar(Nucleo, o.Sistema,
                nome => Avisos.Mostrar($"Conquista · {nome}", IconeAviso.Conquista));
            if (_conquistas is not null) Guardar(_conquistas);
            _passo = MontarPasso();
            _modos.Montou(this);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public Nucleo Nucleo => _jogo.Nucleo;

    public HudJogo Hud { get; }

    public AvisosHud Avisos { get; }

    public Capturas Capturas { get; }

    /// <summary>O quadro do núcleo, sem o HUD (captura e miniatura dos slots).</summary>
    public FonteEstadoNucleo FonteQuadro { get; }

    public SavesRapidos Rapidos => _rapidos;

    public RewindNoLaco? Rewind { get; }

    public Aceleracao Aceleracao { get; }

    /// <summary>O relógio do laço no fim da volta anterior (base do ritmo; as pausas não contam).</summary>
    public double Anterior { get; private set; }

    /// <summary>A velocidade do acelerar escolhida no painel (ou a inicial, sem painel).</summary>
    public int VelocidadePainel => _tratador?.Velocidade ?? _o.Velocidade;

    /// <summary>O estado em memória do F5/F8 (e do <c>--auto-estado</c>).</summary>
    public byte[]? Estado { get; set; }

    private SlotsJogo? Slots => _jogo.Slots;

    private Sram? Sram => _jogo.Sram;

    private System.Diagnostics.Stopwatch Relogio => _jogo.Relogio;

    /// <summary>(v12, T-194) Antes do <c>mostrar</c> da abertura, nada vai para a pasta de saves.</summary>
    private bool PodeGravar => _abertura is not { PodeGravar: false };

    /// <summary>Roda o jogo até sair; depois grava o auto-save e o <c>.srm</c>, avisa o Shell e escreve o resumo.</summary>
    public void Rodar()
    {
        if (_abertura is not null || _video.OpenGl is not null)
        {
            // v12 (T-194): o 1º quadro do jogo, fora da tela (a janela está escondida), já na textura.
            Nucleo.Rodar();
            Nucleo.DescartarAudio();
        }
        // Tudo o que trava (primeiro present do D3D11, ligar o WASAPI) acontece antes de o relógio começar (e, com a
        // abertura, antes do carregado: o mostrar só troca a imagem e apresenta).
        _video.Apresentar(Nucleo);
        _audio.Iniciar(_alvoMs);
        if (_abertura is null)
        {
            _video.Mostrar();
        }
        _periodoMs = _video.HzTela > 0 ? 1000.0 / _video.HzTela : 0;
        if (_abertura is { } abertura && !EsperarMostrar(abertura))
        {
            Encerrar();
            return;
        }
        Relogio.Start();
        Anterior = Relogio.Elapsed.TotalSeconds;
        while (_rodando)
        {
            Volta();
        }
        Encerrar();
    }

    /// <summary>Descarta o que a sessão abriu, ao contrário da criação (áudio, entrada, energia, HUD e janela).</summary>
    public void Dispose()
    {
        for (var i = _descartaveis.Count - 1; i >= 0; i--)
        {
            _descartaveis[i].Dispose();
        }
        _descartaveis.Clear();
    }

    private T Guardar<T>(T descartavel) where T : IDisposable
    {
        _descartaveis.Add(descartavel);
        return descartavel;
    }

    /// <summary>O controle (mais as fontes dos modos de teste) com o latch, ligado ao núcleo.</summary>
    private EntradaComLatch MontarEntrada()
    {
        var fontes = new List<IEntradaRetroPad> { _entradaSdl };
        _modos.FontesDeEntrada(fontes);
        var entrada = new EntradaComLatch(fontes, _o.Latch)
        {
            AnalogicoNoDirecional = _o.AnalogicoNoDirecional,
            TecladoJogo = _tecladoJogo,
            ControleJogo = _o.BotoesJogo is { Controle.Count: > 0 } botoes ? new MapaControleJogo(botoes) : null,
            Turbo = _turbo,
        };
        Nucleo.Entrada = _modos.EntradaDoNucleo(entrada);
        if (_o.AnalogicoNoDirecional)
        {
            Log.Info("Analógico esquerdo como direcional (o sistema não tem analógico).");
        }
        return entrada;
    }

    /// <summary>O passo do quadro com o rewind (troca o núcleo segurado, captura solto) e a medição desta sessão.</summary>
    private PassoQuadro MontarPasso()
    {
        var rewind = Rewind is null ? null : new RewindNoPasso(Rewind, _nucleoRewind, Nucleo);
        return new PassoQuadro(this, this, new NucleoNoPasso(Nucleo, _conquistas is null ? null : _conquistas.Quadro), new AudioNoPasso(_audio, _transicao, _amostrasPorQuadro), this)
        {
            Volta = rewind,
            AntesDeCadaRetroRun = _turbo is null ? [] : [new TurboNoPasso(_turbo)], // v28: a fase anda por retro_run de jogo
            Observadores = rewind is null ? [] : [rewind],
            ObservadoresVolta = [this],
        };
    }

    private static RewindNoLaco? CriarRewind(INucleoRewind nucleo, OpcoesJogo o, double fps)
    {
        var tamanho = nucleo.TamanhoEstado;
        if (tamanho <= 0)
        {
            Log.Aviso("Rewind desligado: o núcleo não serializa (retro_serialize_size = 0).");
            return null;
        }
        var rewind = new RewindNoLaco(tamanho, o.IntervaloRewind, o.CapturasPorChave, o.TetoRewindBytes, o.SegundosRewind, fps);
        rewind.Aquecer(nucleo);
        return rewind;
    }
}

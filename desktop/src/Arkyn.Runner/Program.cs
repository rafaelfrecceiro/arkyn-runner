// SPDX-License-Identifier: GPL-2.0-or-later
using System.Globalization;
using Arkyn.Core.Contrato;
using Arkyn.Core.Contrato.Pipe;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Diagnostico.Entrada;
using Arkyn.Runner.Diagnostico.Hid;
using Arkyn.Runner.Laco;
using Arkyn.Runner.Pipe;

namespace Arkyn.Runner;

/// <summary>
/// Arkyn.Runner, um processo por jogo (ADR-001). Modo de produção (T-019, §7.2):
/// <code>
/// Arkyn.Runner --pedido tmp\pedido-N.json [--pipe arkyn-N] [--janela] [--segundos N] [--log arquivo]
///              [--rewind-aos S --segurar-rewind D [--repetir-rewind P]]   (M1 segurado sozinho, medição da T-030)
///              [--atalhos-roteiro]   (View + Menu e View + RT de mentira, aceite da T-032)
///              [--turbo-roteiro]     (A segurado a 1× e a 2×, apertos vistos pelo núcleo no log, aceite da T-224)
///              [--vitrine-avisos]   (todas as pílulas de aviso, uma por segundo; com ARKYN_FOTO_HUD, a foto de cada, T-102)
///              [--vitrine-movimento]   (T-201: a entrada, a saída, a troca, o pulso e a miniatura das pílulas, com a foto
///                                    de cada momento no ARKYN_FOTO_HUD) [--animacoes-reduzidas] (as pílulas só esmaecem)
///              [--vitrine-cola]   (a cola de atalhos com o controle e com o teclado; com ARKYN_FOTO_HUD, hud-cola-*.png, T-104)
///              [--falhar-entrada]   (a entrada do núcleo lança exceção: o callback loga e o jogo segue, T-147)
/// Arkyn.Runner --teste-pipe --pedido tmp\pedido-N.json --pipe arkyn-N [--congelar S] [--painel-aos S] [--sair-aos S]   (sem núcleo nem janela, T-021)
/// Arkyn.Runner --conferir-filtros [--log arquivo]   (a librashader e os presets de filtros\, com uma cadeia D3D11 por filtro; T-199)
/// </code>
/// Sem <c>--log</c>, o log vai para <c>%LOCALAPPDATA%\Arkyn\logs\runner-AAAAMMDD.log</c> (7 dias).
/// Códigos de saída em <see cref="CodigoSaidaRunner"/>; <c>2</c> = argumentos ou pedido inválidos; <c>1</c> = falha
/// inesperada (o Shell trata os dois como <c>EMULADOR_FALHOU</c>).
/// Modos dos spikes, que ficam até a P-1, a P-3 e a P-6 fecharem (§15.4):
/// <code>
/// Arkyn.Runner --nucleo X_libretro.dll --rom jogo [--segundos N] [--janela] [--volume 0..100] [--auto-estado] [--sistema-dir pasta] [--saves-dir pasta] [--opcoes a=1;b=2] [--log arquivo]
///              [--velocidade 12] [--acelerar-sempre] [--alternar-aceleracao S] [--sem-rewind] [--intervalo 1] [--chave 60] [--teto-mb 512]
///              [--rewind-aos S --segurar-rewind D [--repetir-rewind P]]
/// Arkyn.Runner --teste-estado --nucleo X_libretro.dll --rom jogo [--quadros 300] [--log arquivo]
/// Arkyn.Runner --medir-rewind --nucleo X_libretro.dll --rom jogo [--segundos 30] [--intervalo 1] [--chave 60]
///              [--teto-mb 512] [--velocidade 12] [--aquecimento 600] [--ticks 600] [--inicio 200] [--quadro-final x.bmp]
///              [--opcoes "chave=valor;chave=valor"]   (opções do núcleo, como o nucleo.opcoes do catálogo; v21, T-174)
/// Arkyn.Runner --diagnostico [--janela] [--segundos N] [--log arquivo]
/// Arkyn.Runner --diagnostico --hid [--janela] [--segundos N] [--vid 0B05] [--arquivo saida.txt]   (T-091, só leitura)
/// Arkyn.Runner --nucleo X --rom Y --pipe arkyn-N [--tmp pasta] [--teclado-retropad] [--sem-latch]   (spike T-009)
/// </code>
/// Com <c>--pipe</c>, F1 (ou Guide) abre o painel do Shell.
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        ConsoleDoPai.Anexar();
        var a = Argumentos.Ler(args);
        try
        {
            Log.Abrir(a.Texto("log"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("Log indisponível: " + ex.Message); // o jogo abre mesmo sem log
        }
        Log.Info($"Arkyn.Runner {typeof(Program).Assembly.GetName().Version} (pid {Environment.ProcessId}) · {string.Join(' ', args)}");
        try
        {
            if (a.Tem("conferir-filtros"))
            {
                return Video.ConferenciaFiltros.Rodar(); // T-199: a DLL e os presets do pacote (teste de fumaça)
            }
            if (a.Tem("amostras-filtros"))
            {
#if BANCADA_VIDEO
                return Spike.Video.AmostrasFiltros.Rodar(a); // T-199: amostras dos filtros para a T-208 (só Debug e Bancada)
#else
                Log.Erro("--amostras-filtros não existe neste Runner (só no Debug e no pacote da bancada).");
                return CodigoUso;
#endif
            }
            if (a.Tem("bancada-video"))
            {
#if BANCADA_VIDEO
                return Spike.Video.BancadaVideo.Rodar(a); // T-193: bancada do pipeline de vídeo v2 (só Debug e Bancada)
#else
                Log.Erro("--bancada-video não existe neste Runner (só no Debug e no pacote da bancada).");
                return CodigoUso;
#endif
            }
            if (a.Tem("diagnostico") && a.Tem("hid"))
            {
                Log.Info($"Arkyn.Runner --diagnostico --hid · log em {Log.Caminho}");
                var vid = ushort.TryParse(a.Texto("vid"), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v) ? v : TextoEntrada.VidAsus;
                return DiagnosticoHid.Rodar(new OpcoesDiagnosticoHid(TelaCheia: !a.Tem("janela"), Segundos: a.Inteiro("segundos") ?? 0, vid, a.Texto("arquivo")));
            }
            if (a.Tem("diagnostico"))
            {
                Log.Info($"Arkyn.Runner --diagnostico · log em {Log.Caminho}");
                return DiagnosticoEntrada.Rodar(telaCheia: !a.Tem("janela"), segundos: a.Inteiro("segundos") ?? 0);
            }
            if (a.Texto("pedido") is { } pedido)
            {
                return RodarPedido(pedido, a);
            }
            var dll = a.Texto("nucleo");
            var rom = a.Texto("rom");
            if (dll is null || rom is null)
            {
                Log.Erro("Uso: --pedido <arquivo.json> [--pipe nome] [--janela] [--segundos N] [--log arquivo] · ou --nucleo <dll> --rom <arquivo> [--teste-estado | --medir-rewind] [--segundos N] [--janela] [--volume 0..100] [--auto-estado] [--sistema-dir pasta] [--saves-dir pasta] [--opcoes a=1;b=2] [--log arquivo] · ou --diagnostico [--janela] [--segundos N]");
                return CodigoUso;
            }
            if (!File.Exists(dll))
            {
                Log.Erro($"Núcleo não encontrado: {dll}");
                return (int)CodigoSaidaRunner.NucleoAusente;
            }
            if (!File.Exists(rom))
            {
                Log.Erro($"ROM não encontrada: {rom}");
                return (int)CodigoSaidaRunner.RomIlegivel;
            }

            var tmp = Path.Combine(Path.GetTempPath(), "Arkyn", "spike");
            var pastaSistema = Directory.CreateDirectory(a.Texto("sistema-dir") ?? Path.Combine(tmp, "sistema")).FullName;
            var pastaSaves = Directory.CreateDirectory(a.Texto("saves-dir") ?? Path.Combine(tmp, "saves")).FullName;
            Log.Info($"Arkyn.Runner (spike) · log em {Log.Caminho}");

            if (a.Tem("teste-estado"))
            {
                return TesteEstado.Rodar(dll, rom, a.Inteiro("quadros") ?? 300, pastaSistema, pastaSaves);
            }
            if (a.Tem("medir-rewind"))
            {
                return MedicaoRewind.Rodar(new OpcoesMedicao(dll, rom, pastaSistema, pastaSaves,
                    Segundos: a.Inteiro("segundos") ?? 30,
                    Intervalo: Math.Max(1, a.Inteiro("intervalo") ?? 1),
                    CapturasPorChave: Math.Max(1, a.Inteiro("chave") ?? 60),
                    TetoBytes: (a.Inteiro("teto-mb") ?? 512) * 1024L * 1024,
                    Velocidade: Math.Clamp(a.Inteiro("velocidade") ?? 12, 1, 32),
                    Aquecimento: a.Inteiro("aquecimento") ?? 600,
                    TicksVelocidade: a.Inteiro("ticks") ?? 600,
                    InicioJogo: a.Inteiro("inicio") ?? 200,
                    QuadroFinal: a.Texto("quadro-final"),
                    OpcoesNucleo: a.Opcoes("opcoes")));
            }
            return LacoJogo.Rodar(new OpcoesJogo(
                dll,
                rom,
                a.Inteiro("segundos") ?? 0,
                TelaCheia: !a.Tem("janela"),
                Volume: Math.Clamp(a.Inteiro("volume") ?? 100, 0, 100) / 100f,
                AutoEstado: a.Tem("auto-estado"),
                pastaSistema,
                pastaSaves)
            {
                Velocidade = Math.Clamp(a.Inteiro("velocidade") ?? 12, 2, 32),
                AcelerarSempre = a.Tem("acelerar-sempre"),
                AlternarAceleracaoS = Math.Max(0, a.Inteiro("alternar-aceleracao") ?? 0),
                RoteiroRewind = Roteiro(a),
                RoteiroAtalhos = a.Tem("atalhos-roteiro"),
                RoteiroTurbo = a.Tem("turbo-roteiro"), // T-224: medir a rajada com o turbo do pedido
                VitrineAvisos = a.Tem("vitrine-avisos"),
                VitrineCola = a.Tem("vitrine-cola"),
                VitrineMovimento = a.Tem("vitrine-movimento"),
                AnimacoesReduzidas = a.Tem("animacoes-reduzidas"),
                FalharEntrada = a.Tem("falhar-entrada"),
                Rewind = !a.Tem("sem-rewind"),
                OpcoesNucleo = a.Opcoes("opcoes"),
                OpenGl43 = a.Tem("opengl-43"),
                IntervaloRewind = Math.Max(1, a.Inteiro("intervalo") ?? 1),
                CapturasPorChave = Math.Max(1, a.Inteiro("chave") ?? 60),
                TetoRewindBytes = (a.Inteiro("teto-mb") ?? 512) * 1024L * 1024,
                Pipe = a.Texto("pipe"),
                PastaTmp = a.Texto("tmp") ?? Path.Combine(tmp, "tmp"),
                TecladoRetroPad = a.Tem("teclado-retropad"),
                Latch = !a.Tem("sem-latch"),
            });
        }
        catch (Exception ex)
        {
            Log.Erro("Falha: " + ex);
            return 1;
        }
        finally
        {
            Log.Fechar();
        }
    }

    /// <summary>Medição da T-030: <c>--rewind-aos S --segurar-rewind D [--repetir-rewind P]</c> (nulo sem <c>--rewind-aos</c>).</summary>
    private static RoteiroRewind? Roteiro(Argumentos a) =>
        a.Inteiro("rewind-aos") is { } inicio
            ? new RoteiroRewind(inicio, a.Inteiro("segurar-rewind") ?? 10, a.Inteiro("repetir-rewind") ?? 0)
            : null;

    /// <summary>Argumentos ou pedido inválidos (fora da tabela do §7.2: o Shell trata como <c>EMULADOR_FALHOU</c>).</summary>
    internal const int CodigoUso = 2;

    internal static bool ReduzirAnimacoes(PedidoJogo pedido, Argumentos argumentos) =>
        pedido.Animacoes == Animacoes.Reduzidas || argumentos.Tem("animacoes-reduzidas");

    /// <summary>
    /// (v21) O número da sessão no nome do pedido (<c>pedido-&lt;sessao&gt;.json</c>); num pedido de outro nome, o do processo.
    /// </summary>
    internal static string SufixoSessao(string arquivoPedido)
    {
        var nome = Path.GetFileNameWithoutExtension(arquivoPedido);
        var sufixo = nome.StartsWith("pedido-", StringComparison.OrdinalIgnoreCase) ? nome["pedido-".Length..] : "";
        return sufixo.Length is > 0 and <= 40 && sufixo.All(char.IsAsciiLetterOrDigit) ? sufixo : $"p{Environment.ProcessId}";
    }

    /// <summary>Modo de produção: o pedido do Shell (§7.2) vira as opções do laço.</summary>
    private static int RodarPedido(string arquivo, Argumentos a)
    {
        PedidoJogo p;
        try
        {
            p = LeitorPedido.Ler(arquivo);
        }
        catch (PedidoInvalidoException ex)
        {
            Log.Erro(ex.Message);
            return CodigoUso;
        }
        if (a.Tem("teste-pipe"))
        {
            if (a.Texto("pipe") is not { } pipe)
            {
                Log.Erro("--teste-pipe precisa de --pipe.");
                return CodigoUso;
            }
            return ModoTestePipe.Rodar(p, pipe, congelarS: a.Inteiro("congelar") ?? 0, painelAosS: a.Inteiro("painel-aos") ?? 0,
                sairAosS: a.Inteiro("sair-aos") ?? 0);
        }
        Log.Info($"Pedido: jogo {p.Jogo.Id} ({p.Jogo.Sistema}, {p.Jogo.Chave}) · núcleo {Path.GetFileName(p.Nucleo.Dll)} {p.Nucleo.Versao} · carregarAuto {p.CarregarAuto} · {p.Recursos.Slots} slots · log em {Log.Caminho}");
        foreach (var pasta in new[] { p.Pastas.Saves, p.Pastas.Tmp, p.Pastas.Sistema })
        {
            Directory.CreateDirectory(pasta);
        }
        return LacoJogo.Rodar(new OpcoesJogo(
            p.Nucleo.Dll,
            p.Jogo.Caminho,
            a.Inteiro("segundos") ?? 0,
            TelaCheia: !a.Tem("janela"),
            Volume: p.Volume / 100f,
            AutoEstado: false,
            p.Pastas.Sistema,
            p.Pastas.Saves)
        {
            Velocidade = OpcoesJogo.VelocidadeInicial(p.Recursos.Velocidades), // T-126: 2× (antes a maior, 12×)
            Velocidades = p.Recursos.Velocidades,
            Rewind = p.Recursos.Rewind,
            IntervaloRewind = p.Rewind.IntervaloQuadros,
            SegundosRewind = p.Rewind.Segundos,
            TetoRewindBytes = p.Rewind.OrcamentoMb * 1024L * 1024,
            RoteiroRewind = Roteiro(a),
            RoteiroAtalhos = a.Tem("atalhos-roteiro"),
            RoteiroTurbo = a.Tem("turbo-roteiro"), // T-224: medir a rajada com o turbo do pedido
            VitrineAvisos = a.Tem("vitrine-avisos"),
            VitrineCola = a.Tem("vitrine-cola"),
            VitrineMovimento = a.Tem("vitrine-movimento"),
            FalharEntrada = a.Tem("falhar-entrada"),
            Pipe = a.Texto("pipe"),
            PastaTmp = p.Pastas.Tmp,
            OpcoesNucleo = p.Nucleo.Opcoes,
            SalvosNucleo = p.Nucleo.Salvos, // v21 (T-176): o bram.brm do Sega CD
            Sistema = p.Jogo.Sistema, // v21 (T-177): os botões do núcleo na cola
            PastaSessaoSalvos = Path.Combine(p.Pastas.Tmp, "sessao-" + SufixoSessao(arquivo), "saves"),
            AnalogicoNoDirecional = p.Entrada.AnalogicoNoDirecional, // v10 (T-159)
            Dispositivo = p.Entrada.Dispositivo,
            ArquivoSrm = Path.Combine(p.Pastas.Saves, p.Jogo.Chave + ".srm"),
            Slots = new SlotsPedido(p.Pastas.Saves, p.Recursos.Slots, p.Jogo.Sistema, p.Jogo.Chave, p.CarregarAuto, p.Jogo.TempoS),
            Controles = p.Controles,
            BotoesJogo = p.Entrada.BotoesJogo ?? MapaBotoesJogo.Padrao,
            PastaCapturas = p.Pastas.Capturas, // v7: a captura de tela (pasta criada na 1ª)
            NomeJogo = p.Jogo.Nome,
            FusaoAberturaMs = p.Abertura?.FusaoMs, // v12 (T-194)
            AnimacoesReduzidas = ReduzirAnimacoes(p, a),
            Imagem = p.Imagem, // v12 (T-197)
        });
    }
}

/// <summary><c>--chave valor</c> e <c>--flag</c>.</summary>
internal sealed class Argumentos
{
    private readonly Dictionary<string, string?> _v = new(StringComparer.OrdinalIgnoreCase);

    public static Argumentos Ler(string[] args)
    {
        var r = new Argumentos();
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }
            var chave = args[i][2..];
            string? valor = null;
            if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                valor = args[++i];
            }
            r._v[chave] = valor;
        }
        return r;
    }

    public bool Tem(string chave) => _v.ContainsKey(chave);

    public string? Texto(string chave) => _v.TryGetValue(chave, out var v) ? v : null;

    public int? Inteiro(string chave) =>
        int.TryParse(Texto(chave), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;

    /// <summary><c>--opcoes "a=1;b=2"</c> nos modos de bancada: as opções do núcleo, como no <c>nucleo.opcoes</c>.</summary>
    public Dictionary<string, string>? Opcoes(string chave) =>
        Texto(chave) is not { } texto || string.IsNullOrWhiteSpace(texto)
            ? null
            : texto.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(par => par.Split('=', 2, StringSplitOptions.TrimEntries))
                .Where(par => par.Length == 2 && par[0].Length > 0)
                .ToDictionary(par => par[0], par => par[1], StringComparer.Ordinal);
}

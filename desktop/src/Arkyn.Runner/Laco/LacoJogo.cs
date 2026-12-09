// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using Arkyn.Core.Contrato;
using Arkyn.Core.Contrato.Pipe;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Core.Rewind;
using Arkyn.Core.Slots;
using Arkyn.Runner.Audio;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Energia;
using Arkyn.Runner.Entrada;
using Arkyn.Runner.Hud;
using Arkyn.Runner.Libretro;
using Arkyn.Runner.Painel;
using Arkyn.Runner.Pipe;
using Arkyn.Runner.Saves;
using Arkyn.Runner.Video;
using SDL;
using static SDL.SDL3;

namespace Arkyn.Runner.Laco;

internal sealed record OpcoesJogo(
    string Nucleo,
    string Rom,
    double Segundos,
    bool TelaCheia,
    float Volume,
    bool AutoEstado,
    string PastaSistema,
    string PastaSaves)
{
    /// <summary>
    /// (T-126) Velocidade padrão do acelerar no jogo: 2×, se o sistema a oferece (antes era a maior, 12×). O painel continua
    /// oferecendo todas as de <c>recursos.velocidades</c>; a escolha vale para a sessão (não é gravada).
    /// </summary>
    public const int VelocidadePadrao = 2;

    /// <summary>Velocidade inicial do M2 (§6.4: N <c>retro_run</c> por quadro, só o último aparece); o painel muda.
    /// Nas medições da linha de comando o padrão segue 12× (o pior caso); no jogo vem de <see cref="VelocidadeInicial"/>.</summary>
    public int Velocidade { get; init; } = 12;

    /// <summary>(T-126) A velocidade com que o acelerar começa: <see cref="VelocidadePadrao"/> se está na lista; senão a
    /// menor acima de 1×; senão a maior.</summary>
    public static int VelocidadeInicial(IReadOnlyList<int> velocidades) =>
        velocidades.Contains(VelocidadePadrao) ? VelocidadePadrao
        : velocidades.Where(v => v > 1).DefaultIfEmpty(velocidades.Max()).Min();

    /// <summary><c>recursos.velocidades</c>: as que o comando <c>velocidade</c> do pipe aceita (nulo = só a inicial).</summary>
    public IReadOnlyList<int>? Velocidades { get; init; }

    /// <summary>Roda a sessão inteira em <see cref="Velocidade"/> (medição do N× com vsync, T-006 e T-031).</summary>
    public bool AcelerarSempre { get; init; }

    /// <summary>Medição da T-031: acelera e solta sozinho a cada tantos segundos (0 = desligado).</summary>
    public double AlternarAceleracaoS { get; init; }

    public bool Rewind { get; init; } = true;
    public int IntervaloRewind { get; init; } = 1;
    public int CapturasPorChave { get; init; } = 60;
    public long TetoRewindBytes { get; init; } = PoliticaRewind.TetoPadraoBytes;
    public double SegundosRewind { get; init; } = PoliticaRewind.SegundosPadrao;

    /// <summary>Medição da T-030: segura e solta o M1 sozinho (<c>--rewind-aos</c>); nulo = desligado.</summary>
    public RoteiroRewind? RoteiroRewind { get; init; }

    /// <summary>Spike T-009: nome do pipe do Shell (§7.2, sem o <c>--pedido</c>, que entra na T-019).</summary>
    public string? Pipe { get; init; }

    /// <summary>Onde o quadro do painel é gravado (o Shell serve em <c>tmp.arkyn</c>).</summary>
    public string PastaTmp { get; init; } = Path.Combine(Path.GetTempPath(), "Arkyn", "spike", "tmp");

    /// <summary>Spike T-009: teclado como RetroPad (<see cref="EntradaTecladoSpike"/>), só para provar o latch sem controle.</summary>
    public bool TecladoRetroPad { get; init; }

    /// <summary>Aceite da T-032 sem controle no PC: View + Menu e View + RT de mentira (<see cref="EntradaRoteiroAtalhos"/>).</summary>
    public bool RoteiroAtalhos { get; init; }

    /// <summary>Conferência da T-102: todas as pílulas de aviso, uma por segundo (<see cref="Hud.VitrineAvisos"/>).</summary>
    public bool VitrineAvisos { get; init; }

    /// <summary>Conferência da T-104: a cola de atalhos com o controle, depois com o teclado, e uma captura com ela na tela (<see cref="Hud.VitrineCola"/>).</summary>
    public bool VitrineCola { get; init; }

    /// <summary>Desligado só no controle negativo do spike (<c>--sem-latch</c>).</summary>
    public bool Latch { get; init; } = true;

    /// <summary>(v10, T-159) <c>entrada.analogicoNoDirecional</c>: o analógico esquerdo vira direcional (sistemas sem analógico).</summary>
    public bool AnalogicoNoDirecional { get; init; }

    /// <summary>(v10, T-159) <c>entrada.dispositivo</c>: o tipo de controle pedido ao núcleo na porta 1 (nulo = o padrão).</summary>
    public string? Dispositivo { get; init; }

    /// <summary>Opções do núcleo (<c>nucleo.opcoes</c> do pedido, §6.3).</summary>
    public IReadOnlyDictionary<string, string>? OpcoesNucleo { get; init; }

    /// <summary>(v21, T-177) O sistema do pedido: os botões do núcleo na cola (<see cref="Hud.ColaSistema"/>). Nulo nos spikes.</summary>
    public SistemaId? Sistema { get; init; }

    /// <summary>(v21, T-176) <c>nucleo.salvos</c> do pedido: com ele, o núcleo recebe <see cref="PastaSessaoSalvos"/>.</summary>
    public IReadOnlyList<Arkyn.Core.Catalogo.SalvoNucleo>? SalvosNucleo { get; init; }

    /// <summary>(v21, T-176) O diretório de save da sessão (<c>tmp\sessao-&lt;n&gt;\saves</c>); só vale com <see cref="SalvosNucleo"/>.</summary>
    public string? PastaSessaoSalvos { get; init; }

    /// <summary><c>&lt;saves&gt;\&lt;chave&gt;.srm</c>; nulo = sem <c>.srm</c>.</summary>
    public string? ArquivoSrm { get; init; }

    /// <summary>Slots e auto-save do pedido (T-020); nulo nos modos dos spikes.</summary>
    public SlotsPedido? Slots { get; init; }

    /// <summary><c>controles</c> do pedido (v7: as 10 listas da central). Nulo = o padrão de fábrica (spikes).</summary>
    public Controles? Controles { get; init; }

    /// <summary>(v7) <c>pastas.capturas</c> do pedido: onde a captura de tela grava o PNG. Nulo = sem captura (spikes).</summary>
    public string? PastaCapturas { get; init; }

    /// <summary>(v7) <c>jogo.nome</c> do pedido: o começo do nome do arquivo da captura.</summary>
    public string NomeJogo { get; init; } = "Captura";
}

/// <summary>
/// O que o laço precisa do pedido para os slots (§4.4): pasta, <c>recursos.slots</c>, <c>carregarAuto</c> e o
/// <c>jogo.tempoS</c> (v3, tempo de jogo antes desta sessão, base do <c>tempoS</c> de cada slot gravado).
/// </summary>
internal sealed record SlotsPedido(string Pasta, int Quantidade, SistemaId Sistema, string Chave, bool CarregarAuto, long TempoS = 0);

/// <summary>
/// Laço do jogo (§6.4), dos spikes ao Runner v1 da T-019: uma thread faz eventos, retro_run, captura do rewind,
/// áudio e apresentação; outra grava o <c>.srm</c> (<see cref="GravadorSaves"/>).
/// F5 grava o estado em memória e F8 carrega; o M1 segurado volta no tempo (<see cref="RewindNoLaco"/>: 1× para trás,
/// mudo e com o quadro dessaturado; T-030); o M2 segurado acelera na velocidade do painel (<see cref="Aceleracao"/>,
/// N×, mudo; T-031); Esc sai. Com <c>--auto-estado</c>, grava aos 60 s e carrega aos 120 s.
/// Atalhos pelo contrato v7 (T-032/T-096, <see cref="MaquinaAtalhos"/>): com <c>--pipe</c>, o painel abre com View + Menu ou
/// F1 (padrão) e o jogo pausa até o <c>retomar</c> (T-023); View + LT ou Backspace segurados voltam no tempo e View + RT
/// ou Tab aceleram; (v7) as funções da central: salvar e carregar o slot atual, slot anterior e próximo
/// (<see cref="SavesRapidos"/>), captura (<see cref="Capturas"/>), reiniciar e sair do jogo, com as pílulas de aviso
/// (<see cref="AvisosHud"/>). O Guide é do sistema e nunca conta.
/// </summary>
internal static unsafe class LacoJogo
{
    /// <summary>Segundos iniciais fora da medição (o núcleo e o dispositivo de áudio se acomodam).</summary>
    private const double AquecimentoS = 2.0;

    public static int Rodar(OpcoesJogo o)
    {
        CanalPipe? canal = null;
        if (o.Pipe is not null)
        {
            try
            {
                canal = CanalPipe.Conectar(o.Pipe, TimeSpan.FromSeconds(5));
                Log.Info($"Pipe {o.Pipe} conectado (Shell pid {canal.PidShell}).");
            }
            catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
            {
                Log.Erro($"Pipe {o.Pipe}: {ex.Message}");
                return 1;
            }
        }

        // Troca de janelas (T-009): a janela do jogo não minimiza quando o Shell vem para a frente, e o gamepad
        // continua sendo lido em segundo plano, para o latch saber o que está apertado na volta.
        SDL_SetHint(SDL_HINT_VIDEO_MINIMIZE_ON_FOCUS_LOSS, "0");
        SDL_SetHint(SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS, "1");
        if (o.Latch)
        {
            GanchoTeclado.Instalar();
        }
        if (!SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO | SDL_InitFlags.SDL_INIT_AUDIO | SDL_InitFlags.SDL_INIT_GAMEPAD))
        {
            Log.Erro("SDL_Init: " + SDL_GetError());
            canal?.Dispose();
            return (int)CodigoSaidaRunner.FalhaVideoAudio;
        }
        using var gravador = new GravadorSaves();
        try
        {
            // Núcleo e jogo antes da janela (T-019): núcleo ausente ou ROM ruim sai com o código certo sem piscar a
            // tela cheia. A frequência vem da tela principal, onde a janela abre.
            // v21 (T-176): declarado antes do núcleo, é descartado depois do retro_unload_game (devolve o bram.brm).
            using var salvos = SalvosSessao.Criar(o.SalvosNucleo, o.PastaSaves, o.PastaSessaoSalvos);
            using var nucleo = Nucleo.Carregar(o.Nucleo, new ConfigNucleo(o.PastaSistema, salvos?.Pasta ?? o.PastaSaves, o.OpcoesNucleo, HzTela: HzTelaPrincipal(), o.Dispositivo));
            nucleo.AntesDoLoad = salvos is null ? null : salvos.AntesDoLoad;
            if (!nucleo.CarregarJogo(o.Rom, o.PastaTmp))
            {
                Log.Erro("O núcleo recusou o jogo (retro_load_game falso).");
                return (int)CodigoSaidaRunner.JogoRecusado;
            }
            // T-117: os discos do .m3u (nulo num jogo de um disco só), antes dos slots, que gravam e restauram o disco.
            var discos = DiscosJogo.Criar(nucleo.Discos, nucleo.CaminhoJogo);
            Sram? sram = null;
            if (o.ArquivoSrm is not null)
            {
                sram = new Sram(o.ArquivoSrm, gravador);
                sram.Carregar(nucleo.MemoriaGravavel(Retro.MemoriaSaveRam));
            }
            SlotsJogo? slots = null;
            var relogio = new Stopwatch(); // começa com o laço; é o jogadoS do batimento e do tempoS dos slots (v3)
            if (o.Slots is { } sp)
            {
                var identidade = new IdentidadeNucleo(nucleo.NomeNucleo, nucleo.VersaoNucleo, sp.Sistema);
                slots = new SlotsJogo(new RepositorioSlots(sp.Pasta, sp.Quantidade, identidade), gravador, new FonteEstadoNucleo(nucleo),
                    () => sp.TempoS + (long)relogio.Elapsed.TotalSeconds, discos);
                // Continuar (§7.2 carregarAuto): ainda antes da janela, para o código 15 sair sem piscar a tela.
                if (sp.CarregarAuto && !CarregarAuto(slots))
                {
                    return (int)CodigoSaidaRunner.SaveIncompativel;
                }
            }
            ConferirInicio(nucleo, o.Slots);
            var (larguraJanela, alturaJanela) = TamanhoJanela();
            using var video = new VideoSdl(o.TelaCheia, larguraJanela, alturaJanela);
            using var hud = new HudJogo(video); // pílulas do alto (T-033), cola (T-104) e o chip do acelerar (T-162)
            using var energia = EnergiaNoJogo.Ligar(nucleo, slots, sram, gravador); // tela apagando ou suspensão: auto-save e pausa (T-034)
            using var entradaSdl = new EntradaSdl();
            var fontes = new List<IEntradaRetroPad> { entradaSdl };
            if (o.TecladoRetroPad)
            {
                fontes.Add(new EntradaTecladoSpike());
                Log.Aviso("SPIKE: teclado chegando ao núcleo como RetroPad (--teclado-retropad).");
            }
            if (!o.Latch)
            {
                Log.Aviso("SPIKE: latch desligado (--sem-latch), controle negativo da T-009.");
            }
            if (o.RoteiroAtalhos)
            {
                fontes.Add(new EntradaRoteiroAtalhos());
                Log.Aviso("TESTE: controle de mentira com View + Menu e View + RT (--atalhos-roteiro).");
            }
            var entrada = new EntradaComLatch(fontes, o.Latch) { AnalogicoNoDirecional = o.AnalogicoNoDirecional };
            nucleo.Entrada = entrada;
            if (o.AnalogicoNoDirecional)
            {
                Log.Info("Analógico esquerdo como direcional (o sistema não tem analógico).");
            }
            var atalhos = CriarAtalhos(o.Controles); // T-032/T-096: combos retidos, botões reservados, teclas e paddles (§6.4)
            entrada.Atalhos = atalhos;
            var avisos = new AvisosHud(); // T-096: pílulas de aviso das funções da central
            hud.Avisos = avisos;
            // T-104: a cola de atalhos no HUD, com os controles do pedido e o que o sistema tem (RN-01).
            hud.Cola = new ConfigCola(o.Controles ?? RegrasControles.Padrao,
                new RecursosCola(o.Rewind, o.Velocidades ?? [o.Velocidade], o.Slots?.Quantidade ?? 0, ColaSistema.Itens(o.Sistema)));
            var vitrineCola = o.VitrineCola ? new VitrineCola(hud.Origem) : null;
            vitrineCola?.Comecar();
            var colaDesde = -1.0; // relógio do laço na entrada no jogo (a vitrine conta daí)
            if (o.VitrineAvisos)
            {
                _ = VitrineAvisos.Rodar(avisos, hud.Origem);
            }
            var rapidos = new SavesRapidos(slots, avisos, comRewind: o.Rewind); // T-134: com rewind, o carregar ensina a desfazer
            var capturas = new Capturas(o.PastaCapturas, o.NomeJogo, gravador, avisos);
            var fonteQuadro = new FonteEstadoNucleo(nucleo);

            SessaoPainel? painel = null;
            TratadorComandos? tratador = null;
            if (canal is not null)
            {
                Directory.CreateDirectory(o.PastaTmp);
                painel = new SessaoPainel(canal, video.Hwnd, o.PastaTmp, entrada);
                entrada.MudouNoNucleo = SessaoPainel.RegistrarNucleo;
                canal.Chegou = Acordar;
                tratador = new TratadorComandos(canal.Enviar, slots, o.Velocidades ?? [o.Velocidade], o.Velocidade, discos);
            }
            var prontoEnviado = false;
            var proximoBatimento = 2.0;

            var fps = nucleo.Av.Timing.Fps;
            var ritmo = new Ritmo(fps, video.HzTela);
            Log.Info(ritmo.Sincronizado
                ? $"Ritmo: sincronizado ao vsync, 1 quadro a cada {ritmo.VsyncsPorQuadro} vsync(s); fps efetivo {video.HzTela / ritmo.VsyncsPorQuadro:0.####} (núcleo {fps:0.####}); razão base do áudio {ritmo.RazaoAudioBase:0.00000}"
                : $"Ritmo: relógio (tela {video.HzTela:0.###} Hz não é múltiplo de {fps:0.####} fps)");

            var taxa = nucleo.Av.Timing.SampleRate;
            using var audio = new AudioSdl((int)Math.Round(taxa), o.Volume);
            var alvoMs = 3 * 1000.0 / fps;
            var drc = new ControleTaxa(ritmo.RazaoAudioBase, alvoMs);
            audio.DefinirRazao(ritmo.RazaoAudioBase);
            Log.Info($"Áudio: alvo da fila {alvoMs:0.0} ms (3 quadros), desvio máx ±{drc.DesvioMaximo:P1}");
            var amostrasPorQuadro = (int)Math.Round(taxa / fps);
            var transicao = new TransicaoAudio((int)Math.Round(taxa)); // som ↔ silêncio sem estalo (T-031)

            // O anel é criado e aquecido (primeira chamada do LZ4) antes do primeiro present (§6.4).
            var nucleoRewind = new NucleoNoRewind(nucleo);
            var rewind = o.Rewind ? CriarRewind(nucleoRewind, o, fps) : null;
            if (!o.Rewind)
            {
                Log.Info("Rewind desligado: o sistema não tem recursos.rewind (o M1 é ignorado).");
            }
            var aceleracao = new Aceleracao(ritmo.Sincronizado ? video.HzTela / ritmo.VsyncsPorQuadro : fps);
            if (o.AcelerarSempre)
            {
                Log.Info($"Sessão inteira a {o.Velocidade}x (medição do N× com vsync; medida depois do aquecimento).");
            }
            if (o.AlternarAceleracaoS > 0)
            {
                Log.Info($"Medição: acelera e solta sozinho a cada {o.AlternarAceleracaoS:0.##} s.");
            }
            var proximaAlternancia = AquecimentoS;
            var acelerarNoPainel = new AcelerarNoPainel(); // T-163: o acelerar volta como estava ao fechar o painel

            // Tudo o que trava (primeiro present do D3D11, ligar o WASAPI) acontece antes de o relógio começar.
            video.Apresentar(nucleo);
            audio.Iniciar(alvoMs);

            var stats = new Estatisticas();
            var trabalho = new Amostras(20_000);
            var periodoMs = video.HzTela > 0 ? 1000.0 / video.HzTela : 0;
            relogio.Start();
            var anterior = relogio.Elapsed.TotalSeconds;
            var proximoLog = 1.0;
            var medindo = false;
            byte[]? estado = null;
            bool gravouAuto = false, carregouAuto = false;
            var avisouSemRewind = false;
            var segurandoRoteiro = false;
            var rodando = true;

            // Carregar, reiniciar e sair encerram antes o rewind e a aceleração, como o painel (§6.4).
            void EncerrarRewindEAceleracao()
            {
                rewind?.Terminar(anterior);
                TerminarAceleracao(aceleracao, anterior, audio);
            }

            // T-134: logo antes de carregar um slot (atalho ou painel), o anel guarda o quadro de agora, para o rebobinar
            // desfazer o carregar voltando exatamente a ele.
            void GuardarAntesDeCarregar()
            {
                if (rewind is null)
                {
                    return;
                }
                if (ConferenciaQuadro.Ligada)
                {
                    Log.Info($"[quadro] antes-de-carregar proximo={ConferenciaQuadro.ProximoQuadro(nucleo)}");
                }
                rewind.GuardarAntesDeCarregar(nucleoRewind);
            }

            // Ações da máquina de atalhos (T-032/T-096); verdadeiro se o painel abriu ou o jogo vai sair.
            bool TratarAtalhos()
            {
                var abriu = false;
                foreach (var acao in atalhos.TomarAcoes())
                {
                    if (AcelerarNoPainel.AtalhoDesliga(acao))
                    {
                        EncerrarRewindEAceleracao(); // carregar, reiniciar e sair voltam a 1× antes de agir (T-163)
                    }
                    switch (acao)
                    {
                        case AcaoAtalho.AbrirPainel when painel is { Aberto: false }:
                            acelerarNoPainel.PainelAbriu(aceleracao.Ativa); // T-163: guarda; o painel pausa e desliga
                            AbrirPainel(painel, nucleo, rewind, sram, slots, o.Slots, tratador?.Velocidade ?? o.Velocidade, Stopwatch.GetTimestamp(), aceleracao, anterior, audio, discos);
                            atalhos.PainelAbriu();
                            hud.EsconderCola(); // o painel abriu: a cola some na hora (T-104)
                            abriu = true;
                            break;
                        case AcaoAtalho.ComecarRewind:
                            ComecarRewind(rewind, anterior, ref avisouSemRewind); // segurar: volta no tempo a 1× (§6.4)
                            avisos.DispensarDesfazer(); // T-134: o "Segure … para desfazer" já foi atendido
                            break;
                        case AcaoAtalho.TerminarRewind:
                            rewind?.Terminar(anterior); // soltar retoma a 1× dali
                            break;
                        case AcaoAtalho.AlternarAceleracao when aceleracao.Ativa:
                            TerminarAceleracao(aceleracao, anterior, audio); // 2º toque: volta a 1x (T-126)
                            break;
                        case AcaoAtalho.AlternarAceleracao:
                            ComecarAceleracao(aceleracao, tratador?.Velocidade ?? o.Velocidade, anterior, audio); // liga na velocidade do painel
                            break;
                        case AcaoAtalho.SalvarRapido:
                            _ = rapidos.Salvar(); // sem perguntar, mesmo ocupado; vale durante rewind e aceleração
                            break;
                        case AcaoAtalho.CarregarRapido:
                            GuardarAntesDeCarregar();
                            if (rapidos.Carregar()) // o anel fica: rebobinar desfaz o carregar (T-134)
                            {
                                rewind?.MarcarCarregou();
                                if (ConferenciaQuadro.Ligada)
                                {
                                    Log.Info($"[quadro] carregar-rapido slot={rapidos.Atual} proximo={ConferenciaQuadro.ProximoQuadro(nucleo)}");
                                }
                            }
                            break;
                        case AcaoAtalho.SlotAnterior:
                            rapidos.Anterior();
                            break;
                        case AcaoAtalho.SlotProximo:
                            rapidos.Proximo();
                            break;
                        case AcaoAtalho.Captura:
                            _ = capturas.Capturar(fonteQuadro); // o quadro do núcleo, sem o HUD
                            break;
                        case AcaoAtalho.Reiniciar:
                            Reiniciar(nucleo);
                            avisos.Mostrar("Jogo reiniciado", IconeAviso.Reiniciado);
                            break;
                        case AcaoAtalho.SairDoJogo:
                            Log.Info("Sair do jogo pelo atalho: auto-save e fim.");
                            rodando = false; // a saída grava o auto, dá a vez ao Shell e emite fim saiu
                            abriu = true;
                            break;
                    }
                }
                return abriu;
            }

            while (rodando)
            {
                SDL_Event ev;
                while (SDL_PollEvent(&ev))
                {
                    if (OrigemDoEvento(ev) is { } origem)
                    {
                        hud.Origem.Recebeu(origem); // a cola mostra os glifos da última entrada (T-104)
                    }
                    switch ((SDL_EventType)ev.type)
                    {
                        case SDL_EventType.SDL_EVENT_QUIT:
                            rodando = false;
                            break;
                        case SDL_EventType.SDL_EVENT_GAMEPAD_ADDED:
                            entradaSdl.Conectado(ev.gdevice.which);
                            break;
                        case SDL_EventType.SDL_EVENT_GAMEPAD_REMOVED:
                            entradaSdl.Desconectado(ev.gdevice.which);
                            break;
                        case SDL_EventType.SDL_EVENT_KEY_DOWN when !ev.key.repeat && painel is { Aberto: true }:
                            break; // painel aberto: o Runner não age (as teclas são da UI)
                        case SDL_EventType.SDL_EVENT_KEY_DOWN when !ev.key.repeat && atalhos.Tecla((int)ev.key.scancode, true, AgoraS()):
                            break; // tecla de atalho (F1, Backspace, Tab no padrão): só do Arkyn, a máquina decide (§6.4)
                        case SDL_EventType.SDL_EVENT_KEY_DOWN when !ev.key.repeat:
                            switch (ev.key.scancode)
                            {
                                case SDL_Scancode.SDL_SCANCODE_ESCAPE:
                                    rodando = false;
                                    break;
                                case SDL_Scancode.SDL_SCANCODE_F5:
                                    estado = Gravar(nucleo);
                                    break;
                                case SDL_Scancode.SDL_SCANCODE_F8 when estado is not null:
                                    Carregar(nucleo, estado);
                                    break;
                            }
                            break;
                        case SDL_EventType.SDL_EVENT_KEY_UP:
                            atalhos.Tecla((int)ev.key.scancode, false, AgoraS());
                            break;
                    }
                }

                if (canal is not null && painel is not null && tratador is not null)
                {
                    while (canal.TentarLer(out var comando))
                    {
                        if (comando is ShellCarregar)
                        {
                            GuardarAntesDeCarregar(); // T-134
                        }
                        var acao = tratador.Tratar(comando);
                        acao = acao == AcaoLaco.Reiniciar ? Reiniciar(nucleo) : acao; // retro_reset (v7: o anel fica); retoma (§7.2 v3)
                        switch (comando)
                        {
                            case ShellSalvar s:
                                rapidos.Usou(s.Slot); // salvar ou carregar pelo painel muda o slot atual (§6.4)
                                break;
                            case ShellCarregar c when acao == AcaoLaco.Retomar:
                                rapidos.Carregou(c.Slot); // vira o atual; com rewind, "Segure … para desfazer" (T-134)
                                rewind?.MarcarCarregou();
                                break;
                        }
                        if (ConferenciaQuadro.Ligada && comando is ShellSalvar or ShellCarregar or ShellReiniciar)
                        {
                            ConferirQuadro(nucleo, comando, acao);
                        }
                        switch (acao)
                        {
                            case AcaoLaco.Retomar when painel.Aberto:
                                painel.Retomar(relogio.Elapsed.TotalSeconds);
                                anterior = relogio.Elapsed.TotalSeconds; // a pausa não conta no ritmo
                                if (acelerarNoPainel.Voltou(comando, tratador.Velocidade) is { } religar)
                                {
                                    // T-163: fechar o painel ou trocar o disco religa na velocidade do painel; carregar e reiniciar, não
                                    ComecarAceleracao(aceleracao, religar, anterior, audio, " (volta do painel)");
                                }
                                hud.VoltouDoPainel(); // a cola entra de novo por 5 s (T-104), com o chip se o acelerar religou (T-162)
                                break;
                            case AcaoLaco.Sair:
                                rodando = false;
                                break;
                        }
                    }
                    if (canal.Fechado)
                    {
                        Log.Aviso("O Shell fechou o pipe: saindo.");
                        rodando = false;
                    }
                    if (relogio.Elapsed.TotalSeconds >= proximoBatimento)
                    {
                        canal.Enviar(new RunnerBatimento((long)relogio.Elapsed.TotalSeconds));
                        proximoBatimento += 2.0;
                    }
                    if (painel.Aberto)
                    {
                        // Pausado por trás do Shell: sem retro_run nem present (coberta, a janela não espera o
                        // vsync e o laço giraria solto). A fila de áudio recebe silêncio; um comando do pipe acorda.
                        while (audio.FilaMs < alvoMs)
                        {
                            audio.Enviar(transicao.Silencio(amostrasPorQuadro));
                        }
                        SDL_WaitEventTimeout(null, 10);
                        anterior = relogio.Elapsed.TotalSeconds;
                        continue;
                    }
                    painel.Vigiar(relogio.Elapsed.TotalSeconds); // B-012: de volta e ainda fora da frente, tenta de novo
                }
                if (energia.Parado()) // tela apagada ou suspenso (T-034): parado como no painel, com o batimento acima
                {
                    anterior = EsperarPausado(audio, transicao, amostrasPorQuadro, alvoMs, relogio);
                    continue;
                }

                // Atalhos a cada volta: no rewind o núcleo não chama o input_poll, e soltar o atalho precisa ser visto.
                entrada.Atualizar();
                if (TratarAtalhos())
                {
                    continue;
                }

                if (o.AlternarAceleracaoS > 0 && anterior >= proximaAlternancia)
                {
                    // Medição da T-031: o mesmo caminho do M2 segurado e solto.
                    if (!ComecarAceleracao(aceleracao, tratador?.Velocidade ?? o.Velocidade, anterior, audio))
                    {
                        TerminarAceleracao(aceleracao, anterior, audio);
                    }
                    proximaAlternancia += o.AlternarAceleracaoS;
                }
                if (o.RoteiroRewind is { } roteiro && roteiro.Segurando(anterior) != segurandoRoteiro)
                {
                    // Medição da T-030: o mesmo caminho do M1 segurado e solto.
                    segurandoRoteiro = !segurandoRoteiro;
                    if (segurandoRoteiro)
                    {
                        ComecarRewind(rewind, anterior, ref avisouSemRewind);
                        avisos.DispensarDesfazer();
                    }
                    else
                    {
                        rewind?.Terminar(anterior);
                    }
                }

                var agora = relogio.Elapsed.TotalSeconds;
                var dt = agora - anterior;
                anterior = agora;

                // n = quadros de relógio desta volta (o ritmo de 1×); a velocidade multiplica os retro_run.
                var n = ritmo.Avancar(dt);
                var velocidade = aceleracao.Ativa ? aceleracao.Velocidade : o.AcelerarSempre ? o.Velocidade : 1;
                var quadrosJogo = 0;
                for (var i = 0; i < n; i++)
                {
                    if (rewind is { Voltando: true })
                    {
                        rewind.Voltar(nucleoRewind);
                        if (rewind.TomarChegadaNaMarca() && ConferenciaQuadro.Ligada)
                        {
                            Log.Info($"[quadro] marca-de-antes quadro={ConferenciaQuadro.QuadroAtual(nucleo)}"); // T-134
                        }
                        audio.Enviar(transicao.Silencio(amostrasPorQuadro)); // §6.4: rewind mudo
                        continue;
                    }
                    for (var v = 0; v < velocidade; v++)
                    {
                        nucleo.Rodar();
                        if (velocidade == 1)
                        {
                            audio.Enviar(transicao.Som(nucleo.Audio));
                        }
                        nucleo.DescartarAudio();
                    }
                    quadrosJogo += velocidade;
                    if (velocidade > 1)
                    {
                        audio.Enviar(transicao.Silencio(amostrasPorQuadro)); // §6.4: o áudio acelerado é descartado
                    }
                    rewind?.QuadroDeRelogio(nucleoRewind, velocidade);
                }
                aceleracao.Contar(quadrosJogo, agora);
                if (TratarAtalhos())
                {
                    continue; // atalho do painel visto no input_poll: o painel abre aqui, fora do retro_run
                }

                var fila = audio.FilaMs;
                audio.DefinirRazao(drc.Atualizar(fila));

                if (!medindo && agora >= AquecimentoS)
                {
                    var faltasAquecimento = audio.ComecarContagem();
                    stats = new Estatisticas();
                    trabalho = new Amostras(20_000);
                    medindo = true;
                    if (o.AcelerarSempre)
                    {
                        aceleracao.Comecar(o.Velocidade, agora);
                    }
                    Log.Info($"Fim do aquecimento ({AquecimentoS:0} s, faltas de áudio nele: {faltasAquecimento}). Medição começa agora.");
                }
                if (medindo)
                {
                    stats.Audio(fila, drc.Razao);
                    stats.Volta(dt * 1000, n, periodoMs, contarDt: true);
                    trabalho.Add((relogio.Elapsed.TotalSeconds - agora) * 1000);
                }

                if (agora >= proximoLog)
                {
                    Log.Info(stats.FecharJanela(agora, drc.Razao, audio.Faltas) + (rewind is null ? "" : " " + rewind.Linha()) + " " + MemoriaProcesso.Ler().Linha());
                    proximoLog += 1.0;
                }
                if (o.AutoEstado && !gravouAuto && agora >= 60)
                {
                    estado = Gravar(nucleo);
                    gravouAuto = true;
                }
                if (o.AutoEstado && !carregouAuto && agora >= 120 && estado is not null)
                {
                    Carregar(nucleo, estado);
                    carregouAuto = true;
                }
                if (o.Segundos > 0 && agora >= o.Segundos)
                {
                    rodando = false;
                }
                sram?.Talvez(nucleo.Memoria(Retro.MemoriaSaveRam), agora);

                video.Dessaturado = rewind is { Voltando: true }; // design: Voltando = jogo um pouco dessaturado
                if (colaDesde < 0)
                {
                    hud.MostrarCola(); // 1º quadro do jogo: a cola entra por 5 s (T-104)
                    colaDesde = agora;
                }
                vitrineCola?.Passo(agora - colaDesde, () =>
                {
                    _ = capturas.Capturar(fonteQuadro); // o quadro do núcleo, sem a cola
                    _ = rapidos.Salvar(); // a miniatura do slot também
                });
                hud.Atualizar(rewind, aceleracao, tratador?.Velocidade ?? o.Velocidade, entradaSdl.TemControle);
                video.Apresentar(nucleo);
                if (painel is not null && !prontoEnviado)
                {
                    painel.Pronto($"{nucleo.NomeNucleo} {nucleo.VersaoNucleo}");
                    prontoEnviado = true;
                }
            }

            // Saída: auto-save (RN-02) e .srm vão para o disco antes do fim (o Shell só conta a sessão como encerrada
            // depois deles).
            if (slots is { Repositorio.Quantidade: > 0 })
            {
                _ = slots.SalvarAuto();
            }
            sram?.Gravar(nucleo.Memoria(Retro.MemoriaSaveRam));
            if (!gravador.Esvaziar(TimeSpan.FromSeconds(5)))
            {
                Log.Erro("O auto-save e o .srm não terminaram de gravar em 5 s.");
            }
            if (canal is not null)
            {
                // Quem está na frente dá a vez (§7.2 v2): o Shell volta para a frente quando o jogo fecha (T-022).
                Foco.PermitirPrimeiroPlano(canal.PidShell);
                canal.Enviar(new RunnerFim((long)relogio.Elapsed.TotalSeconds, MotivoEncerramento.Saiu));
            }
            TerminarAceleracao(aceleracao, anterior, audio); // sessão toda acelerada, ou o M2 ainda segurado
            rewind?.Terminar(anterior); // o M1 ainda segurado
            Log.Info("---- Resumo ----");
            Log.Info($"Núcleo {nucleo.NomeNucleo} {nucleo.VersaoNucleo} · tela {video.HzTela:0.###} Hz · ritmo {(ritmo.Sincronizado ? $"sincronizado (N={ritmo.VsyncsPorQuadro})" : "relógio")} · velocidade {(o.AcelerarSempre ? $"{o.Velocidade}x a sessão toda" : $"1x (M2 = {tratador?.Velocidade ?? o.Velocidade}x)")} · quadros repetidos (dupe) {nucleo.QuadrosRepetidos}");
            foreach (var linha in stats.Resumo(relogio.Elapsed.TotalSeconds - AquecimentoS, audio.Faltas, audio.MsFaltando))
            {
                Log.Info(linha);
            }
            Log.Info($"Trabalho por volta, sem a espera do vsync (ms): {trabalho.Resumo("0.00")} · p99 {trabalho.P(99):0.00} · voltas acima do período: {trabalho.AcimaDe(periodoMs)}");
            rewind?.Resumo();
            Log.Info(MemoriaProcesso.Ler().Resumo());
            Relatorio.Ambiente(nucleo);
            return (int)CodigoSaidaRunner.Ok;
        }
        catch (NucleoInvalidoException ex)
        {
            Log.Erro(ex.Message);
            return (int)CodigoSaidaRunner.NucleoAusente;
        }
        catch (RomIlegivelException ex)
        {
            Log.Erro(ex.Message);
            return (int)CodigoSaidaRunner.RomIlegivel;
        }
        catch (FalhaMidiaException ex)
        {
            Log.Erro("Falha de vídeo/áudio: " + ex.Message);
            return (int)CodigoSaidaRunner.FalhaVideoAudio;
        }
        finally
        {
            SDL_Quit();
            canal?.Dispose();
        }
    }

    /// <summary>
    /// (T-104) A origem da cola de atalhos que um evento indica: tecla apertada = teclado; botão do controle (fora o
    /// Guide, que é do sistema) ou gatilho e analógico além da metade = controle. Nulo = o evento não diz nada.
    /// </summary>
    internal static OrigemEntrada? OrigemDoEvento(in SDL_Event ev) => (SDL_EventType)ev.type switch
    {
        SDL_EventType.SDL_EVENT_KEY_DOWN when !ev.key.repeat => OrigemEntrada.Teclado,
        SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_DOWN when ev.gbutton.button != (byte)SDL_GamepadButton.SDL_GAMEPAD_BUTTON_GUIDE => OrigemEntrada.Controle,
        SDL_EventType.SDL_EVENT_GAMEPAD_AXIS_MOTION when Math.Abs((int)ev.gaxis.value) > short.MaxValue / 2 => OrigemEntrada.Controle,
        _ => null,
    };

    /// <summary>
    /// Tamanho da janela fora da tela cheia: 1280×720, ou <c>ARKYN_TAMANHO_JANELA=LxA</c> (a conferência da T-104 compara
    /// as fotos do <c>ARKYN_FOTO_HUD</c> com as montagens de 1920×1080 da T-103).
    /// </summary>
    internal static (int Largura, int Altura) TamanhoJanela()
    {
        var partes = Environment.GetEnvironmentVariable("ARKYN_TAMANHO_JANELA")?.Split('x', 'X');
        return partes is [var l, var a] && int.TryParse(l, out var w) && int.TryParse(a, out var h) && w is >= 320 and <= 7680 && h is >= 240 and <= 4320
            ? (w, h)
            : (1280, 720);
    }

    private static void AbrirPainel(SessaoPainel painel, Nucleo nucleo, RewindNoLaco? rewind, Sram? sram, SlotsJogo? slots, SlotsPedido? sp,
        int velocidade, long qpcEvento, Aceleracao aceleracao, double agora, AudioSdl audio, DiscosJogo? discos)
    {
        sram?.Gravar(nucleo.Memoria(Retro.MemoriaSaveRam)); // §6.4: o .srm vai para o disco ao abrir o painel
        // O painel encerra o rewind e pausa a aceleração (§6.4; T-163: o laço religa na volta, se estava ligada).
        rewind?.Terminar(agora);
        TerminarAceleracao(aceleracao, agora, audio);
        var lista = slots is not null && sp is not null
            ? slots.Repositorio.ParaContrato(RepositorioSlots.UrlBase(sp.Sistema, sp.Chave))
            : [];
        painel.Abrir(nucleo, qpcEvento, lista, velocidade, discos?.ParaContrato());
    }

    /// <summary>
    /// <c>reiniciar</c> do painel (§7.2 v3) e do atalho Reiniciar o jogo (v7): <c>retro_reset</c>. (v7, ADR-019) O anel do
    /// rewind <b>fica</b>: voltar no tempo desfaz um reinício por engano. Devolve <see cref="AcaoLaco.Retomar"/>: pelo
    /// painel, o jogo volta na ordem do <c>retomar</c>.
    /// </summary>
    private static AcaoLaco Reiniciar(Nucleo nucleo)
    {
        nucleo.Reiniciar();
        Log.Info("Jogo reiniciado (retro_reset); o anel do rewind fica (voltar no tempo desfaz).");
        return AcaoLaco.Retomar;
    }

    /// <summary>Aceite da T-080 (<see cref="ConferenciaQuadro"/>): o quadro do começo, para comparar com o do reset.</summary>
    private static void ConferirInicio(Nucleo nucleo, SlotsPedido? sp)
    {
        if (ConferenciaQuadro.Ligada && sp is not { CarregarAuto: true })
        {
            // O quadro 1 vai junto só para mostrar que a imagem mudou até o quadro comparado (prova não trivial).
            Log.Info($"[quadro] inicio quadro1={ConferenciaQuadro.ProximoQuadro(nucleo)} quadro{ConferenciaQuadro.QuadrosReinicio}={ConferenciaQuadro.ProximoQuadro(nucleo, ConferenciaQuadro.QuadrosReinicio)}");
        }
    }

    /// <summary>
    /// Aceites da T-023 e da T-080 (<see cref="ConferenciaQuadro"/>): o mesmo slot salvo e carregado dá o mesmo próximo
    /// quadro, e o reset dá o mesmo quadro do começo.
    /// </summary>
    private static void ConferirQuadro(Nucleo nucleo, ComandoShell comando, AcaoLaco acao)
    {
        if (comando is ShellReiniciar)
        {
            Log.Info($"[quadro] reiniciar quadro{ConferenciaQuadro.QuadrosReinicio}={ConferenciaQuadro.ProximoQuadro(nucleo, ConferenciaQuadro.QuadrosReinicio)}");
            return;
        }
        var (verbo, slot) = comando switch
        {
            ShellSalvar s => ("salvar", s.Slot),
            ShellCarregar c => ("carregar", c.Slot),
            _ => ("", NumeroSlot.Auto),
        };
        var falhou = comando is ShellCarregar && acao != AcaoLaco.Retomar;
        Log.Info($"[quadro] {verbo} slot={slot} {(falhou ? "falhou" : "proximo=" + ConferenciaQuadro.ProximoQuadro(nucleo))}");
    }

    /// <summary>
    /// A máquina de atalhos do pedido (T-032): sem <c>controles</c> (spikes e medições), o padrão de fábrica. Teclas pelo
    /// nome da SDL (<c>F1</c>, <c>Backspace</c>); atalho que a máquina não entende fica de fora, com aviso no log.
    /// </summary>
    internal static MaquinaAtalhos CriarAtalhos(Controles? controles)
    {
        var maquina = new MaquinaAtalhos(controles ?? RegrasControles.Padrao, nome =>
            SDL_GetScancodeFromName(nome) is var t && t != SDL_Scancode.SDL_SCANCODE_UNKNOWN ? (int)t : null);
        foreach (var atalho in maquina.Ignorados)
        {
            Log.Aviso($"Atalho sem suporte nesta versão: {RegrasControles.Rotulo(atalho)}.");
        }
        return maquina;
    }

    /// <summary>O relógio da máquina de atalhos (o mesmo do <see cref="EntradaComLatch"/>).</summary>
    private static double AgoraS() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    /// <summary>Aperto do M1. Sistema sem rewind: ignora (avisa uma vez no log).</summary>
    private static void ComecarRewind(RewindNoLaco? rewind, double agora, ref bool avisouSemRewind)
    {
        if (rewind is not null)
        {
            rewind.Comecar(agora);
            return;
        }
        if (!avisouSemRewind)
        {
            avisouSemRewind = true;
            Log.Info("M1 ignorado: este jogo não tem rewind.");
        }
    }

    /// <summary>Aperto do M2 (ou a volta do painel, T-163, com o <paramref name="motivo"/> no log). Falso se já estava acelerando.</summary>
    private static bool ComecarAceleracao(Aceleracao aceleracao, int velocidade, double agora, AudioSdl audio, string motivo = "")
    {
        if (!aceleracao.Comecar(velocidade, agora))
        {
            return false;
        }
        _faltasNoAperto = audio.Faltas;
        Log.Info($"Acelerando a {velocidade}x{motivo}.");
        return true;
    }

    /// <summary>Soltar o M2 (ou o painel abriu): volta a 1× e registra a velocidade medida.</summary>
    private static AceleracaoMedida? TerminarAceleracao(Aceleracao aceleracao, double agora, AudioSdl audio)
    {
        if (aceleracao.Terminar(agora) is not { } m)
        {
            return null;
        }
        Log.Info($"Velocidade normal (1x). Aceleração: {m}; faltas de áudio nela: {audio.Faltas - _faltasNoAperto}.");
        return m;
    }

    private static long _faltasNoAperto;

    /// <summary>
    /// <c>carregarAuto</c> do pedido: sem auto-save, o jogo começa do início (aviso no log); auto-save que não abre
    /// neste núcleo = falso (código 15). O auto incompatível fica intacto: o Runner sai antes do laço, sem auto-save.
    /// </summary>
    private static bool CarregarAuto(SlotsJogo slots)
    {
        if (slots.Repositorio.Quantidade == 0 || slots.Repositorio.Ler(NumeroSlot.Auto) is null)
        {
            Log.Aviso("carregarAuto pedido, mas o jogo não tem auto-save: começa do início.");
            return true;
        }
        if (slots.Carregar(NumeroSlot.Auto) is { } erro)
        {
            Log.Erro($"Auto-save incompatível ({erro.Codigo}): {erro.Message}");
            return false;
        }
        return true;
    }

    /// <summary>Frequência da tela principal (0 se a SDL não souber; o <see cref="Ritmo"/> cai no relógio).</summary>
    private static double HzTelaPrincipal()
    {
        var modo = SDL_GetCurrentDisplayMode(SDL_GetPrimaryDisplay());
        return modo != null ? modo->refresh_rate : 0;
    }

    /// <summary>Converte o carimbo do evento (ns da SDL) para o relógio QPC, comum a todos os processos.</summary>
    private static long QpcDoEvento(ulong timestampSdl)
    {
        var agoraQpc = Stopwatch.GetTimestamp();
        var atrasoNs = (double)(SDL_GetTicksNS() - timestampSdl);
        return agoraQpc - (long)(atrasoNs * Stopwatch.Frequency / 1e9);
    }

    /// <summary>
    /// Pausa sem o painel (tela apagada ou suspensão, T-034): sem <c>retro_run</c> nem present, a fila de áudio recebe
    /// silêncio e a fila do Windows segue sendo lida (é por ela que a tela volta). Devolve o novo "anterior" do ritmo.
    /// </summary>
    private static double EsperarPausado(AudioSdl audio, TransicaoAudio transicao, int amostrasPorQuadro, double alvoMs, Stopwatch relogio)
    {
        while (audio.FilaMs < alvoMs)
        {
            audio.Enviar(transicao.Silencio(amostrasPorQuadro));
        }
        SDL_WaitEventTimeout(null, 10);
        return relogio.Elapsed.TotalSeconds; // a pausa não conta no ritmo
    }

    /// <summary>Chamado na thread do pipe: um evento de usuário tira o laço do <c>SDL_WaitEventTimeout</c>.</summary>
    private static void Acordar()
    {
        var ev = new SDL_Event { type = (uint)SDL_EventType.SDL_EVENT_USER };
        SDL_PushEvent(&ev);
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

    private static byte[] Gravar(Nucleo nucleo)
    {
        var sw = Stopwatch.StartNew();
        var estado = nucleo.Serializar();
        Log.Info($"Estado gravado em memória: {estado.Length:N0} bytes em {sw.Elapsed.TotalMilliseconds:0.00} ms");
        return estado;
    }

    private static void Carregar(Nucleo nucleo, byte[] estado)
    {
        var sw = Stopwatch.StartNew();
        var ok = nucleo.Desserializar(estado);
        Log.Info($"Estado carregado da memória: {(ok ? "ok" : "FALHOU")} em {sw.Elapsed.TotalMilliseconds:0.00} ms");
    }
}

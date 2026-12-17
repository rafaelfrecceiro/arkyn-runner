// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Contrato;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Core.Rewind;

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

    /// <summary>Aceite da T-224 sem controle no PC: o A segurado a 1× e a 2× e os apertos contados (<see cref="EntradaRoteiroTurbo"/>).</summary>
    public bool RoteiroTurbo { get; init; }

    /// <summary>Conferência da T-102: todas as pílulas de aviso, uma por segundo (<see cref="Hud.VitrineAvisos"/>).</summary>
    public bool VitrineAvisos { get; init; }

    /// <summary>Conferência da T-104: a cola de atalhos com o controle, depois com o teclado, e uma captura com ela na tela (<see cref="Hud.VitrineCola"/>).</summary>
    public bool VitrineCola { get; init; }

    /// <summary>Aceite da T-147 (A-12): a entrada do núcleo lança exceção a cada chamada (<see cref="ModoFalharEntrada"/>).</summary>
    public bool FalharEntrada { get; init; }

    /// <summary>Desligado só no controle negativo do spike (<c>--sem-latch</c>).</summary>
    public bool Latch { get; init; } = true;

    /// <summary>(v10, T-159) <c>entrada.analogicoNoDirecional</c>: o analógico esquerdo vira direcional (sistemas sem analógico).</summary>
    public bool AnalogicoNoDirecional { get; init; }

    /// <summary>(v10, T-159) <c>entrada.dispositivo</c>: o tipo de controle pedido ao núcleo na porta 1 (nulo = o padrão).</summary>
    public string? Dispositivo { get; init; }

    /// <summary>Na bancada, pede OpenGL core 4.3 para núcleos que negociaram um contexto core anterior.</summary>
    public bool OpenGl43 { get; init; }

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

    public MapaBotoesJogo? BotoesJogo { get; init; }

    /// <summary>(v7) <c>pastas.capturas</c> do pedido: onde a captura de tela grava o PNG. Nulo = sem captura (spikes).</summary>
    public string? PastaCapturas { get; init; }

    /// <summary>
    /// (v12, T-194) <c>abertura.fusaoMs</c> do pedido: com ele (e o pipe), a janela nasce escondida, o Runner manda
    /// <c>carregado</c> e espera o <c>mostrar</c>. Nulo = como na v11 (a janela aparece ao carregar).
    /// </summary>
    public int? FusaoAberturaMs { get; init; }

    /// <summary>
    /// (T-201) Animações reduzidas no Shell: as pílulas do HUD entram e saem só por opacidade, sem pulso. O contrato v12
    /// não manda a preferência ao Runner; ela vem da fusão da abertura (o Shell manda 200 ms com animações reduzidas e
    /// 250 com as completas, §7.2) ou, na linha de comando, de <c>--animacoes-reduzidas</c>.
    /// </summary>
    public bool AnimacoesReduzidas { get; init; }

    /// <summary>(T-201) Conferência do movimento das pílulas: as fotos de cada momento (<see cref="Hud.VitrineMovimento"/>).</summary>
    public bool VitrineMovimento { get; init; }

    /// <summary>(v12, T-197) <c>imagem</c> do pedido: proporção, escala inteira e filtro do sistema. Nulo = o padrão (a 0.4.3).</summary>
    public AjustesImagem? Imagem { get; init; }

    /// <summary>(v7) <c>jogo.nome</c> do pedido: o começo do nome do arquivo da captura.</summary>
    public string NomeJogo { get; init; } = "Captura";
}

/// <summary>
/// O que o laço precisa do pedido para os slots (§4.4): pasta, <c>recursos.slots</c>, <c>carregarAuto</c> e o
/// <c>jogo.tempoS</c> (v3, tempo de jogo antes desta sessão, base do <c>tempoS</c> de cada slot gravado).
/// </summary>
internal sealed record SlotsPedido(string Pasta, int Quantidade, SistemaId Sistema, string Chave, bool CarregarAuto, long TempoS = 0);

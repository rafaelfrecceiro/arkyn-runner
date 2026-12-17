// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Runner.Entrada;
using Arkyn.Runner.Laco;
using EntradaPonte = Arkyn.Core.Contrato.Ponte.Entrada;

namespace Arkyn.Runner.Tests;

/// <summary>
/// T-224 (v28, F21, §6.4 "Turbo", ADR-029): o turbo pelo caminho real (<see cref="EntradaComLatch"/> +
/// <see cref="PassoQuadro"/>), com um núcleo falso que lê o <c>Botoes(0)</c> a cada <c>retro_run</c>, com ou sem
/// <c>input_poll</c>, e sem SDL.
/// </summary>
public sealed class TurboTests
{
    private static readonly ushort A = MaquinaAtalhos.Bit(BotaoPad.A);
    private static readonly ushort Rb = MaquinaAtalhos.Bit(BotaoPad.RightShoulder);
    private static readonly ushort View = MaquinaAtalhos.Bit(BotaoPad.Back);

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // núcleo que não chama o input_poll: a fase vem do gancho do passo, não do Atualizar
    public void Segurar_60_quadros_a_1x_da_15_apertos_e_soltar_para_no_quadro_seguinte(bool chamaPoll)
    {
        var b = new Bancada(chamaPoll: chamaPoll);

        b.Pad.Bits = A;
        b.Voltas(60);
        b.Pad.Bits = 0;
        b.Voltas(1);

        Assert.Equal("1100110011", b.Visto(A)[..10]);
        Assert.Equal(15, Apertos(b.Visto(A)[..60]));
        Assert.Equal('0', b.Visto(A)[60]); // soltou: solto já no quadro seguinte
    }

    [Fact]
    public void Ritmo_e_15_por_segundo_com_as_constantes_do_padrao()
    {
        Assert.Equal((2, 2, 0), (Turbo.QuadrosApertado, Turbo.QuadrosSolto, Turbo.AtrasoQuadros));
        Assert.Equal("1100110011001100", string.Concat(Enumerable.Range(0, 16).Select(k => Turbo.Apertado(k) ? '1' : '0')));
    }

    [Fact]
    public void Toque_de_1_quadro_e_1_aperto()
    {
        var b = new Bancada();

        b.Pad.Bits = A;
        b.Voltas(1);
        b.Pad.Bits = 0;
        b.Voltas(5);

        Assert.Equal("100000", b.Visto(A));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_4x_o_nucleo_ve_o_mesmo_padrao_por_retro_run(bool chamaPoll)
    {
        var umX = new Bancada(chamaPoll: chamaPoll);
        var quatroX = new Bancada(velocidade: 4, chamaPoll: chamaPoll);

        umX.Pad.Bits = quatroX.Pad.Bits = A;
        umX.Voltas(60);
        quatroX.Voltas(15); // 15 voltas × 4 retro_run = 60 quadros de jogo, 60 apertos por segundo de relógio

        Assert.Equal(umX.Visto(A), quatroX.Visto(A));
        Assert.Equal(15, Apertos(quatroX.Visto(A)));
    }

    [Fact]
    public void Rewind_segurado_nao_avanca_o_contador_e_a_rajada_segue_de_onde_estava()
    {
        var b = new Bancada();
        b.Pad.Bits = A;

        b.Voltas(3); // k = 0, 1, 2
        b.Voltando = true;
        b.Voltas(7); // o quadro mudo do rewind lê a entrada, mas a fase não anda
        b.Voltando = false;
        b.Voltas(3); // k = 3, 4, 5

        Assert.Equal("110" + "0000000" + "011", b.VistoEmJogo(A));
    }

    [Fact]
    public void Volta_do_painel_com_o_botao_segurado_nada_chega_ate_soltar_e_o_aperto_seguinte_comeca_do_quadro_0()
    {
        var b = new Bancada();
        b.Pad.Bits = A;
        b.Voltas(3); // k = 0, 1, 2 (o painel abre aqui; pausado, nada roda)

        b.Entrada.Armar(); // retomar com o tiro segurado
        b.Voltas(6);
        b.Pad.Bits = 0;
        b.Voltas(1);
        b.Pad.Bits = A;
        b.Voltas(5);

        Assert.Equal("110" + "000000" + "0" + "11001", b.Visto(A));
    }

    [Fact]
    public void Pela_tecla_do_teclado_do_jogo_a_rajada_e_a_mesma()
    {
        const int Z = 29;
        var teclado = new EntradaTecladoJogo(MapaBotoesJogo.Padrao, t => t == "Z" ? Z : null);
        var b = new Bancada(teclado: teclado);

        teclado.Apertar(Z);
        b.Voltas(8);
        teclado.Soltar(Z);
        b.Voltas(1);

        Assert.Equal("11001100" + "0", b.Visto(A));
    }

    [Fact]
    public void Botao_remapeado_o_turbo_segue_o_botao_do_jogo()
    {
        // o A do jogo no RB do controle (e o RB do jogo no A físico); turbo só no A do jogo
        var mapa = MapaBotoesJogo.Padrao with
        {
            Controle = new Dictionary<BotaoPad, BotaoPad> { [BotaoPad.A] = BotaoPad.RightShoulder, [BotaoPad.RightShoulder] = BotaoPad.A },
        };
        var b = new Bancada(controleJogo: new MapaControleJogo(mapa));

        b.Pad.Bits = Rb; // segurar o RB físico repete o A do jogo
        b.Voltas(8);
        b.Pad.Bits = A; // segurar o A físico = RB do jogo, sem turbo
        b.Voltas(4);

        Assert.Equal("11001100" + "0000", b.Visto(A));
        Assert.Equal("00000000" + "1111", b.Visto(Rb));
    }

    [Fact]
    public void Combo_de_atalho_com_um_botao_turbo_abre_o_painel_e_nao_repete()
    {
        var controles = RegrasControles.Padrao.Com(FuncaoControle.Painel, [[B(BotaoPad.Back), B(BotaoPad.A)]]);
        var atalhos = new MaquinaAtalhos(controles, _ => null);
        var b = new Bancada(atalhos: atalhos);

        b.Pad.Bits = View;
        b.Voltas(2);
        b.Pad.Bits = (ushort)(View | A); // View + A: painel, com o A turbo retido
        b.Voltas(12);

        Assert.Equal(AcaoAtalho.AbrirPainel, Assert.Single(atalhos.TomarAcoes(), a => a == AcaoAtalho.AbrirPainel));
        Assert.DoesNotContain('1', b.Visto(A));
        Assert.DoesNotContain('1', b.Visto(View)); // o modificador retido também não chega ao jogo
    }

    [Fact]
    public void Sem_turbo_a_entrada_e_a_de_sempre_e_o_aviso_ve_o_que_o_nucleo_le()
    {
        var b = new Bancada(comTurbo: false);
        b.Pad.Bits = A;
        b.Voltas(6);
        Assert.Equal("111111", b.Visto(A));

        var avisos = new List<ushort>();
        var c = new Bancada();
        c.Entrada.MudouNoNucleo = avisos.Add;
        c.Pad.Bits = A;
        c.Voltas(6);
        c.Pad.Bits = 0;
        c.Voltas(1);
        Assert.Equal([A, 0, A, 0], avisos); // quadros 0–1 apertado, 2–3 solto, 4–5 apertado, soltou
    }

    [Fact]
    public void Linha_do_log_lista_os_botoes_com_os_nomes_do_contrato()
    {
        Assert.Equal("turbo: A, RIGHTTRIGGER", Turbo.Linha([BotaoPad.A, BotaoPad.RightTrigger]));
        Assert.Equal("turbo: nenhum", Turbo.Linha(null));
        Assert.Equal("turbo: nenhum", Turbo.Linha([]));
    }

    private static int Apertos(string visto) => visto.Select((c, i) => c == '1' && (i == 0 || visto[i - 1] == '0')).Count(x => x);

    private static EntradaPonte B(BotaoPad b) => EntradaPonte.DeBotao(b, b.ToString());

    private sealed class Controle : IEntradaRetroPad
    {
        public ushort Bits { get; set; }

        public void Atualizar() { }

        public ushort Botoes(uint porta) => porta == 0 ? Bits : (ushort)0;

        public short Analogico(uint porta, uint indice, uint id) => 0;
    }

    /// <summary>
    /// O laço de mentira: a cada volta, o <c>Atualizar</c> do laço, 1 quadro de relógio com N <c>retro_run</c> (cada
    /// um chamando o <c>input_poll</c> se <c>chamaPoll</c> e lendo o <c>Botoes(0)</c>), ou o quadro mudo do rewind.
    /// </summary>
    private sealed class Bancada : IEtapaEntrada, IRitmoPasso, INucleoPasso, ISaidaAudioPasso, IEtapaVideo, IVoltaNoTempo
    {
        private readonly int _velocidade;
        private readonly bool _chamaPoll;
        private readonly PassoQuadro _passo;
        private readonly List<(ushort Botoes, bool EmJogo)> _lido = [];

        public Bancada(
            int velocidade = 1, bool chamaPoll = true, BotaoPad[]? turbo = null, EntradaTecladoJogo? teclado = null,
            MapaControleJogo? controleJogo = null, MaquinaAtalhos? atalhos = null, bool comTurbo = true)
            : this(velocidade, chamaPoll, comTurbo ? new Turbo(turbo ?? [BotaoPad.A]) : null, teclado, controleJogo, atalhos)
        {
        }

        private Bancada(int velocidade, bool chamaPoll, Turbo? turbo, EntradaTecladoJogo? teclado, MapaControleJogo? controleJogo, MaquinaAtalhos? atalhos)
        {
            (_velocidade, _chamaPoll) = (velocidade, chamaPoll);
            Entrada = new EntradaComLatch([Pad]) { Turbo = turbo, TecladoJogo = teclado, ControleJogo = controleJogo, Atalhos = atalhos };
            _passo = new PassoQuadro(this, this, this, this, this)
            {
                Volta = this,
                AntesDeCadaRetroRun = turbo is null ? [] : [new TurboNoPasso(turbo)],
            };
        }

        public Controle Pad { get; } = new();

        public EntradaComLatch Entrada { get; }

        public bool Voltando { get; set; }

        public void Voltas(int n)
        {
            for (var i = 0; i < n; i++)
            {
                Assert.True(_passo.Executar());
            }
        }

        /// <summary>O bit lido pelo núcleo em cada <c>retro_run</c> (de jogo e do rewind), como '1'/'0'.</summary>
        public string Visto(ushort bit) => string.Concat(_lido.Select(l => (l.Botoes & bit) != 0 ? '1' : '0'));

        public string VistoEmJogo(ushort bit) => string.Concat(_lido.Select(l => !l.EmJogo ? '0' : (l.Botoes & bit) != 0 ? '1' : '0'));

        public bool AntesDoNucleo()
        {
            Entrada.Atualizar(); // a volta do laço
            return false;
        }

        public bool DepoisDoNucleo() => false;

        public VoltaPasso Medir() => new(0, 1 / 60.0, 1, _velocidade);

        public void Contar(in VoltaPasso volta) { }

        public void Rodar() => Ler(emJogo: true);

        public ReadOnlySpan<short> Audio => [];

        public void DescartarAudio() { }

        public void Som(ReadOnlySpan<short> amostras) { }

        public void Silencio() { }

        public void Apresentar(in VoltaPasso volta) { }

        /// <summary>O quadro mudo do rewind também roda o núcleo (e ele lê a entrada), sem passar pelo gancho.</summary>
        public void Voltar() => Ler(emJogo: false);

        private void Ler(bool emJogo)
        {
            if (_chamaPoll)
            {
                Entrada.Atualizar(); // input_poll
            }
            var botoes = Entrada.Botoes(0);
            Assert.Equal(botoes, Entrada.Botoes(0)); // várias leituras no mesmo quadro veem o mesmo
            _lido.Add((botoes, emJogo));
        }
    }
}

// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Runner.Entrada;

namespace Arkyn.Runner.Tests;

public sealed class EntradaTecladoJogoTests
{
    [Fact]
    public void Teclado_padrao_entrega_direcional_acoes_Start_e_Select_sem_controle()
    {
        var teclas = new Dictionary<string, int> { ["Up"] = 1, ["Z"] = 2, ["Return"] = 3, ["Right Shift"] = 4 };
        var teclado = new EntradaTecladoJogo(MapaBotoesJogo.Padrao, t => teclas.TryGetValue(t, out var i) ? i : null);
        var entrada = new EntradaComLatch([]) { TecladoJogo = teclado, Atalhos = new MaquinaAtalhos(RegrasControles.Padrao, _ => null) };
        foreach (var codigo in teclas.Values)
        {
            teclado.Apertar(codigo);
        }
        entrada.Atualizar();
        Assert.Equal((ushort)(Bit(BotaoPad.DpUp) | Bit(BotaoPad.A) | Bit(BotaoPad.Start) | Bit(BotaoPad.Back)), entrada.Botoes(0));
        Assert.Equal(0, entrada.Botoes(1));

        teclado.Soltar(3);
        entrada.Atualizar();
        Assert.Equal(0, entrada.Botoes(0) & Bit(BotaoPad.Start));
        teclado.Limpar();
        entrada.Atualizar();
        Assert.Equal(0, entrada.Botoes(0));
    }

    [Fact]
    public void Start_e_Select_remapeados_e_combo_fisico_do_painel_coexistem()
    {
        var mapa = new MapaBotoesJogo(new Dictionary<BotaoPad, string>
        {
            [BotaoPad.Start] = "P",
            [BotaoPad.Back] = "O",
        }, new Dictionary<BotaoPad, BotaoPad>
        {
            [BotaoPad.Start] = BotaoPad.Back,
            [BotaoPad.Back] = BotaoPad.Start,
        });
        var teclado = new EntradaTecladoJogo(mapa, t => t switch { "P" => 1, "O" => 2, _ => null });
        var pad = new Controle();
        var atalhos = new MaquinaAtalhos(RegrasControles.Padrao, _ => null);
        var entrada = new EntradaComLatch([pad]) { Atalhos = atalhos, TecladoJogo = teclado, ControleJogo = new MapaControleJogo(mapa) };

        teclado.Apertar(1);
        teclado.Apertar(2);
        entrada.Atualizar();
        Assert.Equal((ushort)(Bit(BotaoPad.Start) | Bit(BotaoPad.Back)), entrada.Botoes(0));
        Assert.Empty(atalhos.TomarAcoes());

        teclado.Limpar();
        pad.Bits = Bit(BotaoPad.Start);
        entrada.Atualizar();
        Assert.Equal(Bit(BotaoPad.Back), entrada.Botoes(0));
        pad.Bits = 0;
        entrada.Atualizar();
        pad.Bits = (ushort)(Bit(BotaoPad.Back) | Bit(BotaoPad.Start));
        entrada.Atualizar();
        Assert.Equal(AcaoAtalho.AbrirPainel, Assert.Single(atalhos.TomarAcoes()));
        Assert.Equal(0, entrada.Botoes(0));
    }

    [Theory]
    [InlineData(SistemaId.N64, true)]
    [InlineData(SistemaId.Psp, false)]
    public void Teclado_separa_o_stick_do_direcional_e_respeita_remapeamentos(SistemaId sistema, bool temC)
    {
        var teclas = new Dictionary<string, int> { ["Up"] = 1, ["F"] = 2, ["I"] = 3, ["H"] = 4 };
        var mapa = MapaBotoesJogo.Padrao with { Teclado = new Dictionary<BotaoPad, string> { [BotaoPad.A] = "H" } };
        var teclado = new EntradaTecladoJogo(mapa, t => teclas.TryGetValue(t, out var id) ? id : null, sistema);
        var entrada = new EntradaComLatch([]) { TecladoJogo = teclado };
        foreach (var tecla in teclas.Values)
        {
            teclado.Apertar(tecla);
        }
        entrada.Atualizar();
        Assert.Equal((ushort)(Bit(BotaoPad.DpUp) | Bit(BotaoPad.A)), entrada.Botoes(0));
        Assert.Equal(-short.MaxValue, entrada.Analogico(0, 0, 0));
        Assert.Equal(temC ? -short.MaxValue : 0, entrada.Analogico(0, 1, 1));
        teclado.Limpar();
        Assert.Equal(0, entrada.Analogico(0, 0, 0));
    }

    private static ushort Bit(BotaoPad b) => MaquinaAtalhos.Bit(b);

    private sealed class Controle : IEntradaRetroPad
    {
        public ushort Bits { get; set; }
        public void Atualizar() { }
        public ushort Botoes(uint porta) => porta == 0 ? Bits : (ushort)0;
        public short Analogico(uint porta, uint indice, uint id) => 0;
    }
}

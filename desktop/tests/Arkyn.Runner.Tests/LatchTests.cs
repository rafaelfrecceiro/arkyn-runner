// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Entrada;

namespace Arkyn.Runner.Tests;

public class LatchTests
{
    private const ushort B = 1 << 0, A = 1 << 8, Direita = 1 << 7;

    [Fact]
    public void Botao_apertado_na_volta_nao_chega_ao_jogo_ate_ser_solto()
    {
        var latch = new Latch();
        latch.Armar(B);

        Assert.Equal(0, latch.Filtrar(B));            // ainda segurando o B que fechou o painel
        Assert.Equal(0, latch.Filtrar(B));
        Assert.Equal(0, latch.Filtrar(0));            // soltou
        Assert.Equal(B, latch.Filtrar(B));            // toque novo chega
    }

    [Fact]
    public void Outros_botoes_passam_enquanto_um_esta_preso()
    {
        var latch = new Latch();
        latch.Armar(B);

        Assert.Equal(Direita, latch.Filtrar(B | Direita));
        Assert.Equal(B, latch.Presos);
    }

    [Fact]
    public void Cada_botao_se_solta_sozinho()
    {
        var latch = new Latch();
        latch.Armar(B | A);

        Assert.Equal(0, latch.Filtrar(A));            // soltou o B, o A continua preso
        Assert.Equal(B, latch.Filtrar(A | B));        // B novo passa; A ainda preso
        Assert.Equal(A, latch.Presos);
    }

    [Fact]
    public void Entrada_com_latch_le_o_estado_fisico_ao_armar_e_avisa_o_que_chega_ao_nucleo()
    {
        var fonte = new FonteFixa { Mascara = B };
        var mudancas = new List<ushort>();
        var entrada = new EntradaComLatch([fonte]) { MudouNoNucleo = mudancas.Add };

        Assert.Equal(B, entrada.Armar());
        entrada.Atualizar();
        Assert.Equal(0, entrada.Botoes(0));
        fonte.Mascara = 0;
        entrada.Atualizar();
        fonte.Mascara = B;
        entrada.Atualizar();

        Assert.Equal(B, entrada.Botoes(0));
        Assert.Equal([B], mudancas);
    }

    [Fact]
    public void Sem_latch_o_botao_segurado_vaza_controle_negativo()
    {
        var entrada = new EntradaComLatch([new FonteFixa { Mascara = B }], latchLigado: false);
        entrada.Armar();
        entrada.Atualizar();
        Assert.Equal(B, entrada.Botoes(0));
    }

    private sealed class FonteFixa : IEntradaRetroPad
    {
        public ushort Mascara { get; set; }

        public void Atualizar()
        {
        }

        public ushort Botoes(uint porta) => Mascara;

        public short Analogico(uint porta, uint indice, uint id) => 0;
    }
}

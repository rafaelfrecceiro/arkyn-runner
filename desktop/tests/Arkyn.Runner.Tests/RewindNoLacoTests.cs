// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Core.Rewind;
using Arkyn.Runner.Laco;
using Arkyn.Runner.Libretro;
using Arkyn.Runner.Video;
using SDL;

namespace Arkyn.Runner.Tests;

/// <summary>Núcleo falso: o estado guarda o quadro de jogo em que está (e um pouco de "RAM" que muda com ele).</summary>
internal sealed class NucleoRewindFalso : INucleoRewind
{
    private readonly byte[] _estado = new byte[4096];

    public long Quadro { get; private set; }
    public int TamanhoEstado => _estado.Length;

    public bool SerializarEm(Span<byte> destino)
    {
        BitConverter.TryWriteBytes(_estado, Quadro);
        _estado[100 + (int)(Quadro % 512)] = (byte)Quadro;
        _estado.CopyTo(destino);
        return true;
    }

    public bool Desserializar(ReadOnlySpan<byte> dados)
    {
        dados.CopyTo(_estado);
        Quadro = BitConverter.ToInt64(_estado);
        return true;
    }

    public void RodarMudo() => Quadro++;

    /// <summary>Um quadro de relógio jogando a <paramref name="velocidade"/>× (o que o laço faz).</summary>
    public void Jogar(RewindNoLaco rewind, int velocidade = 1)
    {
        Quadro += velocidade;
        rewind.QuadroDeRelogio(this, velocidade);
    }
}

public class RewindNoLacoTests
{
    private const double Fps = 60;

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Segurar_10s_volta_10s_de_jogo_e_soltar_retoma_a_1x(int intervalo)
    {
        var n = new NucleoRewindFalso();
        var r = new RewindNoLaco(n.TamanhoEstado, intervalo, 60, PoliticaRewind.TetoPadraoBytes, 30, Fps);
        for (var i = 0; i < 20 * 60; i++)
        {
            n.Jogar(r);
        }
        Assert.Equal(1200, n.Quadro);

        Assert.True(r.Comecar(20.0));
        Assert.False(r.Comecar(20.1)); // repetição do aperto não reinicia
        for (var i = 0; i < 10 * 60; i++)
        {
            r.Voltar(n);
        }
        Assert.Equal(10, r.SegundosVoltados, 0.5);
        var m = r.Terminar(30.0)!.Value;

        Assert.Equal(10, m.SegurouS, 3);
        Assert.Equal(10, m.VoltouS, 0.5);   // aceite: ±0,5 s
        Assert.Equal(n.Quadro, r.Posicao);  // a posição é a do estado carregado
        Assert.False(r.Voltando);
        Assert.Null(r.Terminar(30.1));

        // Soltou: segue a 1× dali, e a história nova entra no anel por cima da que sobrou.
        var depois = n.Quadro;
        for (var i = 0; i < 60; i++)
        {
            n.Jogar(r);
        }
        Assert.Equal(depois + 60, n.Quadro);
        r.Comecar(31.0);
        for (var i = 0; i < 2 * 60; i++)
        {
            r.Voltar(n);
        }
        Assert.Equal(2, r.Terminar(33.0)!.Value.VoltouS, 0.5); // atravessa da história nova para a antiga
    }

    [Fact]
    public void Em_10_min_o_anel_guarda_30s_e_voltar_para_no_mais_antigo()
    {
        var n = new NucleoRewindFalso();
        var r = new RewindNoLaco(n.TamanhoEstado, 1, 60, PoliticaRewind.TetoPadraoBytes, 30, Fps);
        for (var i = 0; i < 10 * 60 * 60; i++)
        {
            n.Jogar(r);
        }
        Assert.InRange(r.SegundosNoAnel, 30, 31);
        Assert.True(r.PicoBytes <= r.TetoBytes);

        r.Comecar(600);
        for (var i = 0; i < 40 * 60; i++) // segura 40 s: para no começo do anel
        {
            r.Voltar(n);
        }
        var m = r.Terminar(640)!.Value;
        Assert.InRange(m.VoltouS, 30 - 0.5, 31);
        Assert.Equal(0, r.Quantidade);
    }

    [Fact]
    public void A_12x_cada_captura_cobre_12_quadros_de_jogo()
    {
        var n = new NucleoRewindFalso();
        var r = new RewindNoLaco(n.TamanhoEstado, 1, 60, PoliticaRewind.TetoPadraoBytes, 30, Fps);
        for (var i = 0; i < 5 * 60; i++)
        {
            n.Jogar(r, velocidade: 12);
        }
        r.Comecar(5);
        for (var i = 0; i < 60; i++)
        {
            r.Voltar(n);
        }
        // 1 s de relógio para trás = 12 s do jogo jogado a 12×.
        Assert.Equal(12, r.Terminar(6)!.Value.VoltouS, 0.5);
    }

    [Fact]
    public void Aquecer_deixa_o_anel_vazio()
    {
        var n = new NucleoRewindFalso();
        var r = new RewindNoLaco(n.TamanhoEstado, 1, 60, PoliticaRewind.TetoPadraoBytes, 30, Fps);
        r.Aquecer(n);
        Assert.Equal(0, r.Quantidade);
        Assert.Equal(0, n.Quadro);
    }

    /// <summary>
    /// T-134: o anel guarda o momento exato de antes do carregar (fora do intervalo de captura) e rebobinar volta a ele:
    /// o quadro na tela é o que viria logo depois do de antes (o que o <c>[quadro] antes-de-carregar</c> anota), a marca
    /// some ao chegar e o "pode soltar" vale por 2 s de jogo.
    /// </summary>
    [Theory]
    [InlineData(4, 120)] // intervalo 4: a última captura regular é de 1 quadro antes; rebobina 2 s depois
    [InlineData(1, 0)]   // rebobina logo depois do carregar: a captura de antes não é pulada
    public void Rebobinar_depois_de_carregar_volta_ao_quadro_de_antes(int intervalo, int quadrosDepois)
    {
        var n = new NucleoRewindFalso();
        var r = new RewindNoLaco(n.TamanhoEstado, intervalo, 60, PoliticaRewind.TetoPadraoBytes, 30, Fps);
        for (var i = 0; i < 301; i++)
        {
            n.Jogar(r);
        }
        Assert.Null(r.SegundosAteMarca);

        Assert.True(r.GuardarAntesDeCarregar(n)); // estado no quadro 301
        var slot = new byte[n.TamanhoEstado];
        BitConverter.TryWriteBytes(slot, 5000L);
        n.Desserializar(slot); // o carregar
        r.MarcarCarregou();
        for (var i = 0; i < quadrosDepois; i++)
        {
            n.Jogar(r);
        }
        Assert.Equal(5000 + quadrosDepois, n.Quadro);

        r.Comecar(10);
        Assert.NotNull(r.SegundosAteMarca);
        var chegou = false;
        for (var i = 0; i < 4 * 60 && !chegou; i++)
        {
            r.Voltar(n);
            chegou = r.TomarChegadaNaMarca();
        }
        Assert.True(chegou);
        Assert.Equal(302, n.Quadro); // o estado de antes (301) mais o quadro rodado para ter imagem
        Assert.Null(r.SegundosAteMarca);
        Assert.True(r.PassouDaMarca());
        Assert.False(r.TomarChegadaNaMarca()); // avisa uma vez só

        for (var i = 0; i < 3 * 60; i++)
        {
            r.Voltar(n);
        }
        Assert.False(r.PassouDaMarca()); // passou mais de 2 s: volta a ser só "Rebobinando"
        Assert.True(n.Quadro < 302);
        r.Terminar(20);
        Assert.False(r.PassouDaMarca());
    }

    [Fact]
    public void Sem_carregar_ou_com_a_captura_de_antes_fora_do_anel_nao_ha_marca()
    {
        var n = new NucleoRewindFalso();
        var r = new RewindNoLaco(n.TamanhoEstado, 1, 60, PoliticaRewind.TetoPadraoBytes, 30, Fps);
        n.Jogar(r);
        r.GuardarAntesDeCarregar(n); // o carregar falhou: sem MarcarCarregou
        Assert.Null(r.SegundosAteMarca);

        r.GuardarAntesDeCarregar(n);
        r.MarcarCarregou();
        Assert.NotNull(r.SegundosAteMarca);
        for (var i = 0; i < 40 * 60; i++) // jogou mais que a janela de 30 s
        {
            n.Jogar(r);
        }
        Assert.Null(r.SegundosAteMarca);
        r.Comecar(40);
        for (var i = 0; i < 40 * 60; i++)
        {
            r.Voltar(n);
            Assert.False(r.TomarChegadaNaMarca());
        }
    }

    [Fact]
    public void Roteiro_segura_do_inicio_pela_duracao_e_repete_no_periodo()
    {
        var uma = new RoteiroRewind(12, 10);
        Assert.False(uma.Segurando(11.9));
        Assert.True(uma.Segurando(12));
        Assert.True(uma.Segurando(21.9));
        Assert.False(uma.Segurando(22));
        Assert.False(uma.Segurando(60));

        var repete = new RoteiroRewind(40, 10, 45);
        Assert.True(repete.Segurando(45));
        Assert.False(repete.Segurando(70));
        Assert.True(repete.Segurando(86));
    }
}

public class DessaturacaoTests
{
    [Fact]
    public void Xrgb8888_leva_a_cor_ao_meio_do_caminho_da_luminancia_e_mantem_o_cinza()
    {
        byte[] quadro = [0, 0, 255, 0xAB, 90, 90, 90, 0]; // vermelho puro (B, G, R, X) e um cinza
        var d = new byte[quadro.Length];
        Dessaturacao.Aplicar(quadro, d, FormatoPixel.Xrgb8888);

        var y = Dessaturacao.Luma(255, 0, 0); // 76
        Assert.Equal((byte)(y + ((255 - y) / 2)), d[2]);
        Assert.Equal((byte)(y - (y / 2)), d[1]);
        Assert.Equal(0xAB, d[3]);
        Assert.Equal(new byte[] { 90, 90, 90, 0 }, d[4..]);
    }

    [Theory]
    [InlineData(2)] // FormatoPixel.Rgb565 (o enum é internal)
    [InlineData(0)] // FormatoPixel.Rgb1555
    public void Formatos_de_16_bits_mantem_branco_preto_e_o_bit_alto(int f)
    {
        var formato = (FormatoPixel)f;
        ushort[] px = [0xFFFF, 0x0000, formato == FormatoPixel.Rgb565 ? (ushort)0xF800 : (ushort)0x7C00];
        var quadro = new byte[px.Length * 2];
        Buffer.BlockCopy(px, 0, quadro, 0, quadro.Length);
        var d = new byte[quadro.Length];
        Dessaturacao.Aplicar(quadro, d, formato);

        Assert.Equal(quadro[..4], d[..4]); // branco (com o bit alto do 1555) e preto não mudam
        var vermelho = d[4] | (d[5] << 8);
        var (r, g) = formato == FormatoPixel.Rgb565 ? ((vermelho >> 11) & 0x1F, (vermelho >> 6) & 0x1F) : ((vermelho >> 10) & 0x1F, (vermelho >> 5) & 0x1F);
        Assert.InRange(r, 15, 30); // o vermelho perde força
        Assert.InRange(g, 1, 10);  // e ganha um pouco dos outros canais
    }
}

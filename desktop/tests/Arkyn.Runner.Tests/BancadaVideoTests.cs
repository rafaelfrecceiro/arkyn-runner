// SPDX-License-Identifier: GPL-2.0-or-later
#if BANCADA_VIDEO
using Arkyn.Runner.Libretro;
using Arkyn.Runner.Spike.Video;
using Arkyn.Runner.Video;

namespace Arkyn.Runner.Tests;

/// <summary>T-193: as peças puras da bancada de vídeo (só no Debug e no Bancada, como a própria bancada).</summary>
public sealed class BancadaVideoTests
{
    [Fact]
    public void Quadro_cru_sai_em_BGRA_com_alfa_255_nos_tres_formatos_do_nucleo()
    {
        var destino = new byte[8];

        // XRGB8888 (little-endian: B, G, R, X): o X vira 255.
        QuadroCru.Converter([10, 20, 30, 0, 40, 50, 60, 7], 2, 1, FormatoPixel.Xrgb8888, destino);
        Assert.Equal(new byte[] { 10, 20, 30, 255, 40, 50, 60, 255 }, destino);

        // RGB565: vermelho cheio e verde cheio, expandidos para 255 (5 e 6 bits repetem os bits altos).
        QuadroCru.Converter([0x00, 0xF8, 0xE0, 0x07], 2, 1, FormatoPixel.Rgb565, destino);
        Assert.Equal(new byte[] { 0, 0, 255, 255, 0, 255, 0, 255 }, destino);

        // 0RGB1555: azul cheio e um cinza de meio (16 → 132).
        QuadroCru.Converter([0x1F, 0x00, 0x10, 0x42], 2, 1, FormatoPixel.Rgb1555, destino);
        Assert.Equal(new byte[] { 255, 0, 0, 255, 132, 132, 132, 255 }, destino);
    }

    [Theory]
    [InlineData(27u, 28u)] // R8G8B8A8_TYPELESS → UNORM
    [InlineData(90u, 87u)] // B8G8R8A8_TYPELESS → UNORM
    [InlineData(92u, 88u)] // B8G8R8X8_TYPELESS → UNORM
    [InlineData(85u, 85u)] // B5G6R5_UNORM fica
    public void View_das_texturas_da_SDL_usa_o_formato_UNORM(uint textura, uint view) => Assert.Equal(view, D3D11.FormatoDaView(textura));

    [Fact]
    public void Candidatos_tres_por_filtro_do_catalogo()
    {
        Assert.Equal(12, Candidatos.Escolher("todos").Count);
        Assert.All(new[] { "crt", "crt-curvo", "lcd", "suave" }, f => Assert.Equal(3, Candidatos.Escolher(f).Count));
        Assert.Equal(["lcd3x", "catmull-rom"], Candidatos.Escolher("catmull-rom, lcd3x").Select(c => c.Id));
        Assert.All(Candidatos.Todos, c => Assert.EndsWith(".slangp", c.Preset, StringComparison.Ordinal));
        Assert.Null(Candidatos.Achar("crt-royale"));
    }

    [Fact]
    public void Leitura_do_GL_inverte_as_linhas_e_a_comparacao_mede_a_diferenca()
    {
        byte[] img = [1, 1, 1, 255, 2, 2, 2, 255, 3, 3, 3, 255, 4, 4, 4, 255]; // 2x2
        var invertida = BancadaGl.Inverter(img, 2, 2);

        Assert.Equal(new byte[] { 3, 3, 3, 255, 4, 4, 4, 255, 1, 1, 1, 255, 2, 2, 2, 255 }, invertida);
        Assert.Equal((0.0, 0.0), BancadaGl.Comparar(img, img));
        var (media, acima16) = BancadaGl.Comparar(img, [1, 1, 1, 255, 2, 2, 2, 255, 3, 3, 3, 255, 40, 4, 4, 255]);
        Assert.Equal((36 / 12.0, 0.25), (media, acima16));
    }
}
#endif

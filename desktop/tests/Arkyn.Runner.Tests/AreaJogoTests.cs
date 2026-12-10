// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Runner.Video;
using SkiaSharp;

namespace Arkyn.Runner.Tests;

/// <summary>
/// T-197 (ADR-020): o estágio de área nas geometrias dos 11 sistemas (as que os núcleos fixados dão em <c>retro_get_system_av_info</c>)
/// e o quadro "como na tela" em BMP 32 bits.
/// </summary>
public class AreaJogoTests
{
    /// <summary>Sistema, largura e altura do quadro, aspect_ratio do núcleo.</summary>
    public static TheoryData<string, int, int, float> Sistemas => new()
    {
        { "nes", 256, 240, 4f / 3 },
        { "snes", 256, 224, 4f / 3 },
        { "md", 320, 224, 4f / 3 },
        { "sms", 256, 192, 4f / 3 },
        { "gb", 160, 144, 10f / 9 },
        { "gba", 240, 160, 3f / 2 },
        { "ps1", 320, 240, 4f / 3 },
        { "gg", 160, 144, 10f / 9 },
        { "segacd", 320, 224, 4f / 3 },
        { "a2600", 160, 210, 4f / 3 },
        { "a5200", 336, 240, 4f / 3 },
    };

    private static AjustesImagem Ajustes(Proporcao p, bool inteira = false) => new(p, inteira, FiltroId.Nitido);

    [Theory]
    [MemberData(nameof(Sistemas))]
    public void Padrao_e_o_destino_da_0_4_3(string sistema, int w, int h, float aspecto)
    {
        foreach (var (ws, hs) in new[] { (1920, 1080), (1280, 800), (2560, 1440), (1000, 1080) })
        {
            // o cálculo da 0.4.3 (VideoSdl.Encaixar até a T-197), copiado aqui de propósito
            float dh = hs, dw = hs * aspecto;
            if (dw > ws)
            {
                dw = ws;
                dh = ws / aspecto;
            }
            var antes = new RetanguloF((ws - dw) / 2, (hs - dh) / 2, dw, dh);

            Assert.True(antes == AreaJogo.Calcular(ws, hs, w, h, aspecto, AjustesImagem.Padrao), $"{sistema} em {ws}x{hs}");
        }
    }

    [Theory]
    [MemberData(nameof(Sistemas))]
    public void Esticar_e_a_janela_inteira_com_ou_sem_escala_inteira(string sistema, int w, int h, float aspecto)
    {
        Assert.Equal(new RetanguloF(0, 0, 1920, 1080), AreaJogo.Calcular(1920, 1080, w, h, aspecto, Ajustes(Proporcao.Esticar)));
        Assert.Equal(new RetanguloF(0, 0, 1280, 800), AreaJogo.Calcular(1280, 800, w, h, aspecto, Ajustes(Proporcao.Esticar, inteira: true)));
        Assert.NotNull(sistema);
    }

    [Theory]
    [MemberData(nameof(Sistemas))]
    public void Escala_inteira_a_1080p_e_o_maior_multiplo_da_altura_que_cabe(string sistema, int w, int h, float aspecto)
    {
        foreach (var p in new[] { Proporcao.Nucleo, Proporcao.QuatroPorTres, Proporcao.Pixel })
        {
            var r = AreaJogo.Calcular(1920, 1080, w, h, aspecto, Ajustes(p, inteira: true));
            var k = 1080 / h;

            Assert.Equal(h * k, r.Altura);
            Assert.True(r.Largura <= 1920, $"{sistema} {p}");
            Assert.Equal(MathF.Floor(r.X), r.X); // px inteiros: o pixel não cai entre dois da tela
            Assert.Equal(MathF.Floor(r.Y), r.Y);
            Assert.Equal((1080 - r.Altura) / 2, r.Y, 0.5f);
        }
    }

    [Fact]
    public void Snes_em_pixel_quadrado_e_8_por_7_e_a_escala_inteira_e_4x()
    {
        var pixel = AreaJogo.Calcular(1920, 1080, 256, 224, 4f / 3, Ajustes(Proporcao.Pixel));
        Assert.Equal(8f / 7, pixel.Largura / pixel.Altura, 4);
        Assert.Equal(1080, pixel.Altura);

        var inteira = AreaJogo.Calcular(1920, 1080, 256, 224, 4f / 3, Ajustes(Proporcao.Pixel, inteira: true));
        Assert.Equal(new RetanguloF(448, 92, 1024, 896), inteira); // 4x: 1024x896, centrado

        var quatroTercos = AreaJogo.Calcular(1920, 1080, 256, 224, 4f / 3, Ajustes(Proporcao.QuatroPorTres, inteira: true));
        Assert.Equal(896, quatroTercos.Altura);
        Assert.Equal(1195, quatroTercos.Largura); // 896 × 4/3, arredondado
    }

    [Fact]
    public void Gb_pixel_inteiro_a_1080p_e_7x()
    {
        var r = AreaJogo.Calcular(1920, 1080, 160, 144, 10f / 9, Ajustes(Proporcao.Pixel, inteira: true));

        Assert.Equal(new RetanguloF(400, 36, 1120, 1008), r);
        Assert.Equal(7, FiltroNitido.Fator(1080, 144, r, escalaInteira: true));
    }

    [Fact]
    public void Escala_inteira_diminui_o_fator_quando_a_largura_nao_cabe()
    {
        // janela estreita: 7x do GB daria 1120 de largura; cabe 4x (640x576)
        var r = AreaJogo.Calcular(700, 1080, 160, 144, 10f / 9, Ajustes(Proporcao.Pixel, inteira: true));

        Assert.Equal(new RetanguloF(30, 252, 640, 576), r);
    }

    [Fact]
    public void Janela_menor_que_o_quadro_encaixa_como_sem_escala_inteira()
    {
        var r = AreaJogo.Calcular(200, 100, 256, 224, 4f / 3, Ajustes(Proporcao.Nucleo, inteira: true));

        Assert.Equal(AreaJogo.Encaixar(200, 100, 4f / 3), r);
    }

    [Fact]
    public void Nucleo_sem_aspect_ratio_usa_a_do_quadro_e_quadro_ausente_nao_quebra()
    {
        Assert.Equal(AreaJogo.Encaixar(1920, 1080, 320f / 224), AreaJogo.Calcular(1920, 1080, 320, 224, 0, AjustesImagem.Padrao));
        Assert.Equal(AreaJogo.Encaixar(1920, 1080, 4f / 3), AreaJogo.Calcular(1920, 1080, 0, 0, 0, AjustesImagem.Padrao));
    }

    [Fact]
    public void Area_arredonda_para_px_inteiros_com_minimo_de_1()
    {
        Assert.Equal(new Area(240, 0, 1440, 1080), AreaJogo.ParaArea(AreaJogo.Encaixar(1920, 1080, 4f / 3)));
        Assert.Equal(new Area(0, 0, 1, 1), AreaJogo.ParaArea(new RetanguloF(0, 0, 0.2f, 0.1f)));
    }

    [Fact]
    public void Fator_do_nitido_sem_escala_inteira_e_o_da_0_4_3()
    {
        var r = AreaJogo.Encaixar(1920, 1080, 4f / 3);

        Assert.Equal(4, FiltroNitido.Fator(1080, 224, r, escalaInteira: false));
        Assert.Equal(7, FiltroNitido.Fator(1080, 144, r, escalaInteira: false));
        Assert.Equal(1, FiltroNitido.Fator(720, 1000, r, escalaInteira: false));
    }

    [Fact]
    public unsafe void Bmp_32_bits_de_cima_para_baixo_abre_com_as_cores_certas()
    {
        var arquivo = Path.Combine(Path.GetTempPath(), $"arkyn-bmp-{Guid.NewGuid():N}.bmp");
        try
        {
            // 3x2 com passo de 16 bytes (sobra de 4 no fim de cada linha, como uma superfície da SDL)
            var bgra = new byte[16 * 2];
            byte[][] cores = [[255, 0, 0, 255], [0, 255, 0, 255], [0, 0, 255, 255], [10, 20, 30, 255], [40, 50, 60, 255], [70, 80, 90, 255]];
            for (var i = 0; i < 6; i++)
            {
                cores[i].CopyTo(bgra, (i / 3 * 16) + (i % 3 * 4));
            }
            fixed (byte* p = bgra)
            {
                QuadroBmp.Gravar(arquivo, p, 3, 2, 16);
            }

            Assert.Equal(QuadroBmp.Cabecalho + (3 * 4 * 2), new FileInfo(arquivo).Length);
            Assert.False(File.Exists(arquivo + ".parcial"));
            using var lido = SKBitmap.Decode(arquivo);
            Assert.Equal(3, lido.Width);
            Assert.Equal(2, lido.Height);
            Assert.Equal(new SKColor(0, 0, 255), lido.GetPixel(0, 0)); // BGRA 255,0,0 = azul, na linha de cima
            Assert.Equal(new SKColor(30, 20, 10), lido.GetPixel(0, 1));
            Assert.Equal(new SKColor(90, 80, 70), lido.GetPixel(2, 1));
        }
        finally
        {
            File.Delete(arquivo);
        }
    }
}

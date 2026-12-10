// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Laco;
using Arkyn.Runner.Libretro;

namespace Arkyn.Runner.Spike.Video;

/// <summary>
/// (T-193, item 6) O quadro cru da ADR-020: o buffer do núcleo convertido para BGRA 8 bits (o <c>ARGB8888</c> da SDL e
/// o <c>Bgra8888</c> do SkiaSharp, com o alfa 255), na resolução nativa, sem filtro, moldura nem HUD. Linhas contíguas
/// (passo = largura × 4).
/// </summary>
internal static class QuadroCru
{
    /// <summary>Converte o quadro do núcleo (XRGB8888, RGB565 ou 0RGB1555) para BGRA em <paramref name="destino"/>.</summary>
    public static void Converter(ReadOnlySpan<byte> origem, int largura, int altura, FormatoPixel formato, Span<byte> destino)
    {
        var n = largura * altura;
        if (formato == FormatoPixel.Xrgb8888)
        {
            origem[..(n * 4)].CopyTo(destino);
            for (var i = 3; i < n * 4; i += 4)
            {
                destino[i] = 255;
            }
            return;
        }
        for (var i = 0; i < n; i++)
        {
            var p = (ushort)(origem[i * 2] | (origem[(i * 2) + 1] << 8));
            int r, g, b;
            if (formato == FormatoPixel.Rgb565)
            {
                r = (p >> 11) & 0x1F;
                g = (p >> 5) & 0x3F;
                b = p & 0x1F;
                g = (g << 2) | (g >> 4);
            }
            else
            {
                r = (p >> 10) & 0x1F;
                g = (p >> 5) & 0x1F;
                b = p & 0x1F;
                g = (g << 3) | (g >> 2);
            }
            var d = i * 4;
            destino[d] = (byte)((b << 3) | (b >> 2));
            destino[d + 1] = (byte)g;
            destino[d + 2] = (byte)((r << 3) | (r >> 2));
            destino[d + 3] = 255;
        }
    }
}

/// <summary>
/// (T-193, item 6) Um observador de quadro da T-147 (<see cref="IObservadorQuadro"/>) que recebe o quadro cru: prova
/// que ele chega a cada quadro de relógio, antes do estágio de vídeo (logo, sem filtro), e mede o custo da conversão.
/// É o lugar da miniatura, do auto, da captura F8, do clipe (0.6) e das conquistas (0.7).
/// </summary>
internal sealed class ObservadorQuadroCru(Nucleo nucleo) : IObservadorQuadro
{
    private byte[] _bgra = [];

    public long Quadros { get; private set; }

    /// <summary>Falso = não mede o custo da conversão (aquecimento).</summary>
    public bool Gravando { get; set; } = true;

    public Amostras ConversaoMs { get; } = new(40_000);

    public FormatoPixel Formato => nucleo.Formato;

    public (int Largura, int Altura) Tamanho => (nucleo.LarguraQuadro, nucleo.AlturaQuadro);

    /// <summary>O último quadro cru convertido (BGRA, <see cref="Tamanho"/>).</summary>
    public ReadOnlySpan<byte> Ultimo => _bgra;

    public void DepoisDoQuadro(int quadrosJogo)
    {
        var (w, h) = Tamanho;
        if (w == 0)
        {
            return;
        }
        var t0 = Stopwatch.GetTimestamp();
        if (_bgra.Length != w * h * 4)
        {
            _bgra = new byte[w * h * 4];
        }
        QuadroCru.Converter(nucleo.Quadro, w, h, nucleo.Formato, _bgra);
        if (Gravando)
        {
            ConversaoMs.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
        }
        Quadros++;
    }
}

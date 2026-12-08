// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Libretro;

namespace Arkyn.Runner.Video;

/// <summary>
/// O quadro "um pouco dessaturado" do rewind (design: Voltando). Sem shader (ADR-003): cada pixel vai para o meio do
/// caminho entre a cor e a luminância dela, na CPU, antes de subir para a textura. Custa ~1 ms num quadro de PS1 e só
/// roda enquanto o M1 está segurado (quando o laço não roda o núcleo a 1× nem o áudio).
/// </summary>
internal static class Dessaturacao
{
    /// <summary>Quanto da cor fica, em 1/256 (128 = metade da saturação).</summary>
    public const int SaturacaoPadrao = 128;

    /// <summary>Escreve em <paramref name="destino"/> o <paramref name="quadro"/> dessaturado, no mesmo formato.</summary>
    public static void Aplicar(ReadOnlySpan<byte> quadro, Span<byte> destino, FormatoPixel formato, int saturacao = SaturacaoPadrao)
    {
        if (formato == FormatoPixel.Xrgb8888)
        {
            for (var i = 0; i + 3 < quadro.Length; i += 4)
            {
                // Pixel em memória: B, G, R, X (little endian).
                int b = quadro[i], g = quadro[i + 1], r = quadro[i + 2];
                var y = Luma(r, g, b);
                destino[i] = Misturar(b, y, saturacao);
                destino[i + 1] = Misturar(g, y, saturacao);
                destino[i + 2] = Misturar(r, y, saturacao);
                destino[i + 3] = quadro[i + 3];
            }
            return;
        }
        var rgb565 = formato == FormatoPixel.Rgb565;
        for (var i = 0; i + 1 < quadro.Length; i += 2)
        {
            var p = quadro[i] | (quadro[i + 1] << 8);
            int r, g, b;
            if (rgb565)
            {
                r = Expandir5((p >> 11) & 0x1F);
                g = Expandir6((p >> 5) & 0x3F);
            }
            else
            {
                r = Expandir5((p >> 10) & 0x1F);
                g = Expandir5((p >> 5) & 0x1F);
            }
            b = Expandir5(p & 0x1F);
            var y = Luma(r, g, b);
            r = Misturar(r, y, saturacao);
            g = Misturar(g, y, saturacao);
            b = Misturar(b, y, saturacao);
            var q = rgb565
                ? ((r >> 3) << 11) | ((g >> 2) << 5) | (b >> 3)
                : (p & 0x8000) | ((r >> 3) << 10) | ((g >> 3) << 5) | (b >> 3);
            destino[i] = (byte)q;
            destino[i + 1] = (byte)(q >> 8);
        }
    }

    /// <summary>Luminância BT.601 em inteiros (0..255).</summary>
    internal static int Luma(int r, int g, int b) => ((77 * r) + (150 * g) + (29 * b)) >> 8;

    private static byte Misturar(int c, int y, int saturacao) => (byte)(y + (((c - y) * saturacao) >> 8));

    private static int Expandir5(int v) => (v << 3) | (v >> 2);

    private static int Expandir6(int v) => (v << 2) | (v >> 4);
}

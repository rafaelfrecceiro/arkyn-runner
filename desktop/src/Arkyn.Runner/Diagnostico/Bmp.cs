// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Libretro;

namespace Arkyn.Runner.Diagnostico;

/// <summary>Grava o quadro do núcleo como BMP de 24 bits (conferência visual dos spikes, sem dependência).</summary>
internal static class Bmp
{
    public static void Gravar(string caminho, ReadOnlySpan<byte> quadro, int largura, int altura, FormatoPixel formato)
    {
        var linha = ((largura * 3) + 3) & ~3;
        var dados = new byte[54 + (linha * altura)];
        var s = dados.AsSpan();
        s[0] = (byte)'B';
        s[1] = (byte)'M';
        BitConverter.TryWriteBytes(s[2..], dados.Length);
        BitConverter.TryWriteBytes(s[10..], 54);
        BitConverter.TryWriteBytes(s[14..], 40);
        BitConverter.TryWriteBytes(s[18..], largura);
        BitConverter.TryWriteBytes(s[22..], -altura); // de cima para baixo
        BitConverter.TryWriteBytes(s[26..], (short)1);
        BitConverter.TryWriteBytes(s[28..], (short)24);
        var bpp = formato == FormatoPixel.Xrgb8888 ? 4 : 2;
        for (var y = 0; y < altura; y++)
        {
            for (var x = 0; x < largura; x++)
            {
                var o = ((y * largura) + x) * bpp;
                byte r, g, b;
                if (bpp == 4)
                {
                    b = quadro[o];
                    g = quadro[o + 1];
                    r = quadro[o + 2];
                }
                else
                {
                    var p = (ushort)(quadro[o] | (quadro[o + 1] << 8));
                    (r, g, b) = formato == FormatoPixel.Rgb565
                        ? ((byte)((p >> 11) << 3), (byte)(((p >> 5) & 0x3F) << 2), (byte)((p & 0x1F) << 3))
                        : ((byte)(((p >> 10) & 0x1F) << 3), (byte)(((p >> 5) & 0x1F) << 3), (byte)((p & 0x1F) << 3));
                }
                var d = 54 + (y * linha) + (x * 3);
                dados[d] = b;
                dados[d + 1] = g;
                dados[d + 2] = r;
            }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(caminho))!);
        File.WriteAllBytes(caminho, dados);
    }
}

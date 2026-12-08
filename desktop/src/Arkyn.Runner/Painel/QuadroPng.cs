// SPDX-License-Identifier: GPL-2.0-or-later
using System.Buffers.Binary;
using System.IO.Compression;
using Arkyn.Runner.Libretro;

namespace Arkyn.Runner.Painel;

/// <summary>
/// Grava o quadro do núcleo como PNG RGB de 8 bits (§6.4: <c>tmp\quadro-&lt;n&gt;.png</c> ao abrir o painel), sem
/// dependência: filtro 0 por linha e zlib rápido. Um quadro de 256×224 sai em ~1 ms.
/// </summary>
internal static class QuadroPng
{
    private static readonly uint[] TabelaCrc = CriarTabelaCrc();

    public static byte[] Codificar(ReadOnlySpan<byte> quadro, int largura, int altura, FormatoPixel formato)
    {
        var bpp = formato == FormatoPixel.Xrgb8888 ? 4 : 2;
        var linha = 1 + (largura * 3);
        var cru = new byte[linha * altura];
        for (var y = 0; y < altura; y++)
        {
            var d = y * linha;
            cru[d++] = 0; // filtro "None"
            for (var x = 0; x < largura; x++)
            {
                var o = ((y * largura) + x) * bpp;
                if (bpp == 4)
                {
                    cru[d++] = quadro[o + 2];
                    cru[d++] = quadro[o + 1];
                    cru[d++] = quadro[o];
                    continue;
                }
                var p = (ushort)(quadro[o] | (quadro[o + 1] << 8));
                if (formato == FormatoPixel.Rgb565)
                {
                    cru[d++] = (byte)((p >> 11) << 3);
                    cru[d++] = (byte)(((p >> 5) & 0x3F) << 2);
                }
                else
                {
                    cru[d++] = (byte)(((p >> 10) & 0x1F) << 3);
                    cru[d++] = (byte)(((p >> 5) & 0x1F) << 3);
                }
                cru[d++] = (byte)((p & 0x1F) << 3);
            }
        }

        using var zlib = new MemoryStream();
        using (var z = new ZLibStream(zlib, CompressionLevel.Fastest, leaveOpen: true))
        {
            z.Write(cru);
        }

        using var png = new MemoryStream();
        png.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, largura);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..], altura);
        ihdr[8] = 8; // bits por canal
        ihdr[9] = 2; // RGB
        Bloco(png, "IHDR", ihdr);
        Bloco(png, "IDAT", zlib.GetBuffer().AsSpan(0, (int)zlib.Length));
        Bloco(png, "IEND", []);
        return png.ToArray();
    }

    /// <summary>Grava de forma atômica (temporário + troca): a UI nunca lê um PNG pela metade.</summary>
    public static void Gravar(string caminho, ReadOnlySpan<byte> quadro, int largura, int altura, FormatoPixel formato)
    {
        var bytes = Codificar(quadro, largura, altura, formato);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(caminho))!);
        var temporario = caminho + ".parcial";
        File.WriteAllBytes(temporario, bytes);
        File.Move(temporario, caminho, overwrite: true);
    }

    private static void Bloco(Stream s, string tipo, ReadOnlySpan<byte> dados)
    {
        Span<byte> cabecalho = stackalloc byte[8];
        BinaryPrimitives.WriteInt32BigEndian(cabecalho, dados.Length);
        for (var i = 0; i < 4; i++)
        {
            cabecalho[4 + i] = (byte)tipo[i];
        }
        s.Write(cabecalho);
        s.Write(dados);
        var crc = Crc(Crc(0xFFFFFFFFu, cabecalho[4..]), dados) ^ 0xFFFFFFFFu;
        Span<byte> fim = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(fim, crc);
        s.Write(fim);
    }

    private static uint Crc(uint crc, ReadOnlySpan<byte> dados)
    {
        foreach (var b in dados)
        {
            crc = TabelaCrc[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }
        return crc;
    }

    private static uint[] CriarTabelaCrc()
    {
        var t = new uint[256];
        for (var n = 0u; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }
            t[n] = c;
        }
        return t;
    }
}

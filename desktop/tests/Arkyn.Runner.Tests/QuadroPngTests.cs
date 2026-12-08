// SPDX-License-Identifier: GPL-2.0-or-later
using System.Buffers.Binary;
using System.IO.Compression;
using Arkyn.Runner.Libretro;
using Arkyn.Runner.Painel;

namespace Arkyn.Runner.Tests;

public class QuadroPngTests
{
    [Fact]
    public void Xrgb8888_vira_png_rgb_com_os_mesmos_pixels()
    {
        // 2×1: vermelho e azul em XRGB8888 (bytes B, G, R, X)
        byte[] quadro = [0, 0, 255, 0, 255, 0, 0, 0];
        var png = QuadroPng.Codificar(quadro, 2, 1, FormatoPixel.Xrgb8888);

        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A], png[..8]);
        var (largura, altura, cru) = Abrir(png);
        Assert.Equal((2, 1), (largura, altura));
        Assert.Equal([0, 255, 0, 0, 0, 0, 255], cru); // filtro 0 + RGB, RGB
    }

    [Fact]
    public void Rgb565_expande_os_canais()
    {
        // branco em RGB565 = 0xFFFF
        var (_, _, cru) = Abrir(QuadroPng.Codificar([0xFF, 0xFF], 1, 1, FormatoPixel.Rgb565));
        Assert.Equal([0, 0xF8, 0xFC, 0xF8], cru);
    }

    [Fact]
    public void Crc_dos_blocos_confere()
    {
        var png = QuadroPng.Codificar(new byte[256 * 224 * 2], 256, 224, FormatoPixel.Rgb1555);
        var o = 8;
        while (o < png.Length)
        {
            var tamanho = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(o));
            var esperado = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(o + 8 + tamanho));
            Assert.Equal(esperado, CrcBitABit(png.AsSpan(o + 4, 4 + tamanho)));
            o += 12 + tamanho;
        }
        Assert.Equal(png.Length, o);
    }

    /// <summary>CRC-32 do PNG bit a bit (independente da tabela do código testado).</summary>
    private static uint CrcBitABit(ReadOnlySpan<byte> dados)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in dados)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
            {
                crc = (crc >> 1) ^ (0xEDB88320u & (uint)-(int)(crc & 1));
            }
        }
        return ~crc;
    }

    private static (int Largura, int Altura, byte[] Cru) Abrir(byte[] png)
    {
        var ihdr = png.AsSpan(16, 13);
        var largura = BinaryPrimitives.ReadInt32BigEndian(ihdr);
        var altura = BinaryPrimitives.ReadInt32BigEndian(ihdr[4..]);
        var tamanhoIdat = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(33));
        using var z = new ZLibStream(new MemoryStream(png, 41, tamanhoIdat), CompressionMode.Decompress);
        using var saida = new MemoryStream();
        z.CopyTo(saida);
        return (largura, altura, saida.ToArray());
    }
}

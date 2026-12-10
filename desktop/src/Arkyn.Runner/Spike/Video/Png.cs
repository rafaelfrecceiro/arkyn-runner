// SPDX-License-Identifier: GPL-2.0-or-later
using SkiaSharp;

namespace Arkyn.Runner.Spike.Video;

/// <summary>(T-193) BGRA (linhas contíguas) → PNG ou JPEG pelo SkiaSharp, e PNG → BGRA para comparar capturas.</summary>
internal static class Png
{
    public static void Gravar(string arquivo, byte[] bgra, int largura, int altura) => Codificar(arquivo, bgra, largura, altura, SKEncodedImageFormat.Png, 100);

    public static void GravarJpeg(string arquivo, byte[] bgra, int largura, int altura, int qualidade) =>
        Codificar(arquivo, bgra, largura, altura, SKEncodedImageFormat.Jpeg, qualidade);

    /// <summary>
    /// BMP de 32 bits (BI_RGB, de cima para baixo): o BGRA vai inteiro, sem converter pixel a pixel; o 4º byte é
    /// ignorado por quem lê (o Chromium da WebView2 abre).
    /// </summary>
    public static void GravarBmp32(string arquivo, byte[] bgra, int largura, int altura)
    {
        Span<byte> cab = stackalloc byte[54];
        cab.Clear();
        cab[0] = (byte)'B';
        cab[1] = (byte)'M';
        BitConverter.TryWriteBytes(cab[2..], 54 + bgra.Length);
        BitConverter.TryWriteBytes(cab[10..], 54);
        BitConverter.TryWriteBytes(cab[14..], 40);
        BitConverter.TryWriteBytes(cab[18..], largura);
        BitConverter.TryWriteBytes(cab[22..], -altura);
        BitConverter.TryWriteBytes(cab[26..], (short)1);
        BitConverter.TryWriteBytes(cab[28..], (short)32);
        using var f = new FileStream(arquivo, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
        f.Write(cab);
        f.Write(bgra);
    }

    /// <summary>Lê um PNG como BGRA (para a comparação OpenGL × D3D11).</summary>
    public static (byte[] Bgra, int Largura, int Altura) Ler(string arquivo)
    {
        using var origem = SKBitmap.Decode(arquivo) ?? throw new InvalidOperationException("PNG ilegível: " + arquivo);
        using var bgra = origem.Copy(SKColorType.Bgra8888) ?? throw new InvalidOperationException("PNG sem conversão para BGRA: " + arquivo);
        return (bgra.Bytes, origem.Width, origem.Height);
    }

    private static unsafe void Codificar(string arquivo, byte[] bgra, int largura, int altura, SKEncodedImageFormat formato, int qualidade)
    {
        var info = new SKImageInfo(largura, altura, SKColorType.Bgra8888, SKAlphaType.Opaque);
        fixed (byte* p = bgra)
        {
            using var pixmap = new SKPixmap(info, (nint)p, largura * 4);
            using var imagem = SKImage.FromPixels(pixmap);
            using var dados = imagem.Encode(formato, qualidade);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(arquivo))!);
            using var f = File.Create(arquivo);
            dados.SaveTo(f);
        }
    }
}

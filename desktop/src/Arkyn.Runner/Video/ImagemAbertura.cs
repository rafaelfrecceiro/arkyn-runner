// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using Arkyn.Runner.Diagnostico;
using SkiaSharp;

namespace Arkyn.Runner.Video;

/// <summary>
/// (v12, T-194, ADR-027) A captura da WebView que o <c>mostrar</c> entrega: um PNG ou JPEG no <c>tmp</c>, decodificado
/// pelo SkiaSharp em BGRA pré-multiplicado (o <c>ARGB8888</c> da SDL, como o HUD). Só o nome do arquivo vale (nada de
/// caminho): qualquer coisa fora disso, arquivo ausente ou imagem ilegível = nulo, e a fusão parte do preto, com aviso no
/// log. O jogo nunca deixa de aparecer por causa da imagem.
/// </summary>
internal sealed class ImagemAbertura
{
    private static readonly string[] Extensoes = [".png", ".jpg", ".jpeg"];

    private ImagemAbertura(byte[] pixels, int largura, int altura) => (Pixels, Largura, Altura) = (pixels, largura, altura);

    /// <summary>BGRA pré-multiplicado, linha após linha, sem folga (passo = largura × 4).</summary>
    public byte[] Pixels { get; }

    public int Largura { get; }

    public int Altura { get; }

    /// <summary>O nome que o <c>mostrar</c> pode trazer: só o arquivo, PNG ou JPEG.</summary>
    public static bool NomeValido(string nome) =>
        nome.Length is > 0 and <= 200
        && nome == Path.GetFileName(nome)
        && nome.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && !nome.StartsWith('.')
        && Extensoes.Contains(Path.GetExtension(nome), StringComparer.OrdinalIgnoreCase);

    /// <summary>A imagem <paramref name="nome"/> do <paramref name="pastaTmp"/>, ou nulo (fusão do preto).</summary>
    public static ImagemAbertura? Ler(string pastaTmp, string? nome)
    {
        if (nome is null)
        {
            return null;
        }
        if (!NomeValido(nome))
        {
            Log.Aviso($"Abertura: imagem recusada ({nome}): só o nome de um PNG ou JPEG no tmp; a fusão parte do preto.");
            return null;
        }
        var caminho = Path.Combine(pastaTmp, nome);
        var sw = Stopwatch.StartNew();
        try
        {
            using var origem = SKBitmap.Decode(caminho);
            if (origem is null || origem.Width <= 0 || origem.Height <= 0)
            {
                Log.Aviso($"Abertura: {nome} não é uma imagem legível; a fusão parte do preto.");
                return null;
            }
            var info = new SKImageInfo(origem.Width, origem.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            var pixels = new byte[info.BytesSize];
            unsafe
            {
                fixed (byte* p = pixels)
                {
                    using var fonte = origem.PeekPixels();
                    if (fonte is null || !fonte.ReadPixels(info, (nint)p, info.RowBytes, 0, 0))
                    {
                        Log.Aviso($"Abertura: {nome} não converteu para BGRA; a fusão parte do preto.");
                        return null;
                    }
                }
            }
            Log.Info($"Abertura: {nome} {origem.Width}x{origem.Height} lida em {sw.Elapsed.TotalMilliseconds:0.0} ms.");
            return new ImagemAbertura(pixels, origem.Width, origem.Height);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Log.Aviso($"Abertura: {nome} não abriu ({ex.Message}); a fusão parte do preto.");
            return null;
        }
    }
}

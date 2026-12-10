// SPDX-License-Identifier: GPL-2.0-or-later
namespace Arkyn.Runner.Video;

/// <summary>
/// (v25, T-197, ADR-020) O quadro "como na tela" em BMP 32 bits: cabeçalho de 54 bytes (<c>BITMAPINFOHEADER</c>, altura
/// negativa = de cima para baixo) e o BGRA cru. Sem codificar nada, é o único formato abaixo dos 20 ms p95 a 1440×1080
/// (T-193). Atômico: grava ao lado e troca o nome, para a UI nunca ler um arquivo pela metade.
/// </summary>
internal static class QuadroBmp
{
    public const int Cabecalho = 54;

    /// <param name="bgra">Linhas de cima para baixo, <paramref name="passo"/> bytes cada (≥ largura × 4).</param>
    public static unsafe void Gravar(string arquivo, byte* bgra, int largura, int altura, int passo)
    {
        var linha = largura * 4;
        Span<byte> cab = stackalloc byte[Cabecalho];
        cab.Clear();
        cab[0] = (byte)'B';
        cab[1] = (byte)'M';
        BitConverter.TryWriteBytes(cab[2..], Cabecalho + linha * altura);
        BitConverter.TryWriteBytes(cab[10..], Cabecalho);
        BitConverter.TryWriteBytes(cab[14..], 40);
        BitConverter.TryWriteBytes(cab[18..], largura);
        BitConverter.TryWriteBytes(cab[22..], -altura);
        BitConverter.TryWriteBytes(cab[26..], (short)1);
        BitConverter.TryWriteBytes(cab[28..], (short)32);
        BitConverter.TryWriteBytes(cab[34..], linha * altura);
        var parcial = arquivo + ".parcial";
        using (var f = new FileStream(parcial, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
        {
            f.Write(cab);
            if (passo == linha)
            {
                f.Write(new ReadOnlySpan<byte>(bgra, linha * altura));
            }
            else
            {
                for (var y = 0; y < altura; y++)
                {
                    f.Write(new ReadOnlySpan<byte>(bgra + (long)y * passo, linha));
                }
            }
        }
        File.Move(parcial, arquivo, overwrite: true);
    }
}

// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Arkyn.Core.Identificacao;

/// <summary>
/// Chave estável do jogo (tecnico.md §4.2), formato <c>[a-z0-9-]{1,80}</c>. Liga o jogo aos saves e às artes
/// sem depender do id do banco nem do caminho: renomear ou mover a ROM mantém a chave.
/// </summary>
public static partial class ChaveJogo
{
    public const int TamanhoMaximo = 80;

    private const long Mebibyte = 1024 * 1024;

    /// <summary>Cartucho: <c>c-&lt;crc32 do conteúdo sem cabeçalho&gt;</c> (<c>c-1a2b3c4d</c>).</summary>
    public static string Cartucho(uint crc32) => "c-" + crc32.ToString("x8", CultureInfo.InvariantCulture);

    /// <summary>Arcade: nome do set do DAT. O sistema já separa as duas pastas de save.</summary>
    public static string SetArcade(string nome) => "a-" + Slug(nome);

    /// <summary>Disco com serial lido: <c>s-slus-00594</c>; <c>-d2</c> no fim para o disco 2 que nenhum <c>.m3u</c> agrupou.</summary>
    /// <param name="chaveSerial">Serial normalizado (<see cref="Normalizacao.ChaveSerial"/>), ex.: <c>SLUS00594</c>.</param>
    public static string Disco(string chaveSerial, int? disco = null)
    {
        var chave = "s-" + SerialComHifen(chaveSerial).ToLowerInvariant();
        return disco is > 1 ? $"{chave}-d{disco.Value.ToString(CultureInfo.InvariantCulture)}" : chave;
    }

    /// <summary>Disco sem serial: <c>n-&lt;slug do nome do arquivo&gt;-&lt;tamanho em MB&gt;</c>.</summary>
    public static string SemSerial(string nomeArquivo, long tamanho)
    {
        var mb = (tamanho / Mebibyte).ToString(CultureInfo.InvariantCulture);
        var slug = Slug(Path.GetFileNameWithoutExtension(nomeArquivo));
        var cabe = TamanhoMaximo - "n-".Length - 1 - mb.Length;
        slug = slug.Length > cabe ? slug[..cabe].TrimEnd('-') : slug;
        return $"n-{(slug.Length == 0 ? "disco" : slug)}-{mb}";
    }

    public static bool Valida(string chave) => FormatoChave().IsMatch(chave);

    /// <summary><c>SLUS00594</c> → <c>SLUS-00594</c> (forma de exibição, igual à do DAT).</summary>
    public static string SerialComHifen(string chaveSerial)
    {
        var letras = 0;
        while (letras < chaveSerial.Length && char.IsAsciiLetter(chaveSerial[letras]))
        {
            letras++;
        }
        return letras == 0 || letras == chaveSerial.Length ? chaveSerial : $"{chaveSerial[..letras]}-{chaveSerial[letras..]}";
    }

    /// <summary>Número do disco escrito no nome (<c>(Disc 2)</c>, <c>(Disco 2)</c>, <c>(CD2)</c>), ou null.</summary>
    public static int? NumeroDoDisco(string nomeArquivo)
    {
        var achado = NumeroDisco().Match(nomeArquivo);
        return achado.Success ? int.Parse(achado.Groups[1].ValueSpan, CultureInfo.InvariantCulture) : null;
    }

    /// <summary>Minúsculas sem acento, com hífen no lugar de tudo que não for letra ou dígito.</summary>
    public static string Slug(string texto)
    {
        var saida = new StringBuilder(texto.Length);
        foreach (var c in texto.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }
            var m = char.ToLowerInvariant(c);
            if (char.IsAsciiLetterOrDigit(m))
            {
                saida.Append(m);
            }
            else if (saida.Length > 0 && saida[^1] != '-')
            {
                saida.Append('-');
            }
        }
        return saida.ToString().TrimEnd('-');
    }

    [GeneratedRegex("^[a-z0-9-]{1,80}$")]
    private static partial Regex FormatoChave();

    [GeneratedRegex(@"[\(\[]\s*(?:disc|disco|disk|cd)\s*(\d{1,2})", RegexOptions.IgnoreCase)]
    private static partial Regex NumeroDisco();
}

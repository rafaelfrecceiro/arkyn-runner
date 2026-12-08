// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;

namespace Arkyn.Core.Identificacao;

/// <summary>
/// Normalizações usadas dos dois lados do índice: pela ferramenta <c>Arkyn.Dats</c> ao gerar o
/// <c>identificacao.db</c> e pela varredura ao consultar. Mudar uma regra aqui exige regenerar o índice.
/// </summary>
public static class Normalizacao
{
    /// <summary>
    /// Chave de serial: prefixo em letras + dígitos, sem separadores e em maiúsculas.
    /// <c>SLUS-00594</c>, <c>SLUS_005.94;1</c> (do <c>SYSTEM.CNF</c>) e <c>SLUS-00594-0</c> (variante do DAT)
    /// dão <c>SLUS00594</c>. Devolve null se o texto não tiver a forma de um serial.
    /// </summary>
    public static string? ChaveSerial(string? serial)
    {
        if (string.IsNullOrWhiteSpace(serial))
        {
            return null;
        }
        var s = serial.Trim().ToUpperInvariant();
        var i = 0;
        var chave = new StringBuilder(16);
        while (i < s.Length && s[i] is >= 'A' and <= 'Z')
        {
            chave.Append(s[i++]);
        }
        var letras = chave.Length;
        while (i < s.Length && s[i] is '-' or '_' or ' ')
        {
            i++;
        }
        // Dígitos com os pontos do SYSTEM.CNF (SLUS_005.94) no meio; para no primeiro outro caractere.
        while (i < s.Length && (char.IsAsciiDigit(s[i]) || (s[i] == '.' && i + 1 < s.Length && char.IsAsciiDigit(s[i + 1]))))
        {
            if (s[i] != '.')
            {
                chave.Append(s[i]);
            }
            i++;
        }
        var digitos = chave.Length - letras;
        return letras is >= 2 and <= 5 && digitos >= 3 ? chave.ToString() : null;
    }

    /// <summary>Nome para exibir: o nome do DAT sem os grupos entre parênteses e colchetes.
    /// <c>Super Mario World (USA) (Rev 1)</c> → <c>Super Mario World</c>.</summary>
    public static string NomeExibicao(string nomeDat)
    {
        var saida = new StringBuilder(nomeDat.Length);
        var profundidade = 0;
        foreach (var c in nomeDat)
        {
            if (c is '(' or '[')
            {
                profundidade++;
            }
            else if (c is ')' or ']')
            {
                profundidade = Math.Max(0, profundidade - 1);
            }
            else if (profundidade == 0)
            {
                saida.Append(c);
            }
        }
        var nome = string.Join(' ', saida.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return nome.Length == 0 ? nomeDat.Trim() : nome;
    }

    /// <summary>Chave de comparação por nome: sem acentos, minúscula e só letras e dígitos.
    /// <c>Pokémon - Red Version (USA, Europe)</c> → <c>pokemonredversionusaeurope</c>.</summary>
    public static string ChaveNome(string nome)
    {
        var decomposto = nome.Normalize(NormalizationForm.FormD);
        var saida = new StringBuilder(decomposto.Length);
        foreach (var c in decomposto)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }
            var minuscula = char.ToLowerInvariant(c);
            if (char.IsAsciiLetterOrDigit(minuscula))
            {
                saida.Append(minuscula);
            }
        }
        return saida.ToString();
    }

    /// <summary>
    /// Os nomes No-Intro que um nome de arquivo pode ter, do mais provável ao menos (B-017), para a busca tolerante por
    /// nome e para a capa do que não foi identificado. Tira os códigos GoodTools e No-Intro (<c>(U)</c>, <c>(JUE)</c>,
    /// <c>[!]</c>, <c>[b1]</c>, <c>(REV01)</c>, ...), troca <c>_</c> por espaço, tenta o artigo nas duas pontas
    /// ("Addams Family, The" e "The Addams Family") e "&amp;" ↔ "and"; com uma região no nome, monta também o nome
    /// completo com a região No-Intro correspondente (<c>(U)</c> → <c>(USA)</c>, <c>(USA, Europe)</c>, <c>(World)</c>, ...).
    /// </summary>
    /// <returns>Títulos (sem região) e nomes completos com região, sem repetição, na ordem de preferência.</returns>
    public static (IReadOnlyList<string> Titulos, IReadOnlyList<string> Completos) NomesCandidatos(string nomeArquivo)
    {
        var semSublinhado = nomeArquivo.Replace('_', ' ');
        var titulos = new List<string>();
        void Somar(string t)
        {
            t = string.Join(' ', t.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            if (t.Length > 0 && !titulos.Contains(t, StringComparer.OrdinalIgnoreCase))
            {
                titulos.Add(t);
            }
        }
        Somar(NomeExibicao(semSublinhado));
        foreach (var t in titulos.ToList())
        {
            Somar(TrocarArtigo(t));
        }
        foreach (var t in titulos.ToList())
        {
            if (t.Contains(" & ", StringComparison.Ordinal))
            {
                Somar(t.Replace(" & ", " and ", StringComparison.Ordinal));
            }
            else if (t.Contains(" and ", StringComparison.OrdinalIgnoreCase))
            {
                Somar(t.Replace(" and ", " & ", StringComparison.OrdinalIgnoreCase));
            }
        }
        var completos = new List<string>();
        foreach (var regiao in RegioesNoIntro(semSublinhado))
        {
            foreach (var t in titulos)
            {
                var completo = $"{t} ({regiao})";
                if (!completos.Contains(completo, StringComparer.OrdinalIgnoreCase))
                {
                    completos.Add(completo);
                }
            }
        }
        return (titulos, completos);
    }

    /// <summary>"The Addams Family" ↔ "Addams Family, The" (também A e An), no trecho antes do " - " do subtítulo.</summary>
    public static string TrocarArtigo(string titulo)
    {
        var corte = titulo.IndexOf(" - ", StringComparison.Ordinal);
        var cabeca = corte >= 0 ? titulo[..corte] : titulo;
        var resto = corte >= 0 ? titulo[corte..] : "";
        foreach (var artigo in Artigos)
        {
            if (cabeca.StartsWith(artigo + " ", StringComparison.OrdinalIgnoreCase) && cabeca.Length > artigo.Length + 1)
            {
                return $"{cabeca[(artigo.Length + 1)..]}, {cabeca[..artigo.Length]}{resto}";
            }
            if (cabeca.EndsWith(", " + artigo, StringComparison.OrdinalIgnoreCase) && cabeca.Length > artigo.Length + 2)
            {
                return $"{cabeca[^artigo.Length..]} {cabeca[..^(artigo.Length + 2)]}{resto}";
            }
        }
        return titulo;
    }

    /// <summary>
    /// As regiões No-Intro que os códigos de região do nome indicam, na ordem de preferência. Entende os códigos
    /// GoodTools (<c>(U)</c>, <c>(E)</c>, <c>(J)</c>, <c>(UE)</c>, <c>(JU)</c>, <c>(JUE)</c>, <c>(W)</c>, <c>(B)</c>,
    /// <c>(K)</c>, ...) e as regiões No-Intro já escritas (<c>(USA)</c>, <c>(USA, Europe)</c>). Sem código, nada.
    /// </summary>
    public static IReadOnlyList<string> RegioesNoIntro(string nomeArquivo)
    {
        var regioes = new List<string>();
        foreach (var grupo in GruposEntreParenteses(nomeArquivo))
        {
            var codigo = grupo.Trim();
            if (CodigosGoodTools.TryGetValue(codigo, out var lista))
            {
                regioes.AddRange(lista.Where(r => !regioes.Contains(r)));
            }
            else if (codigo.Split(',', StringSplitOptions.TrimEntries).All(RegioesConhecidas.Contains) && !regioes.Contains(codigo))
            {
                regioes.Add(codigo);
            }
        }
        return regioes;
    }

    private static readonly string[] Artigos = ["The", "An", "A"];

    private static readonly HashSet<string> RegioesConhecidas = new(StringComparer.OrdinalIgnoreCase)
    {
        "USA", "Europe", "Japan", "World", "Brazil", "Korea", "Asia", "Australia", "France", "Germany", "Spain", "Italy",
        "Sweden", "Netherlands", "China", "Taiwan", "Hong Kong", "Canada", "UK",
    };

    /// <summary>Código GoodTools → regiões No-Intro, da mais provável à menos (o DAT junta regiões num nome só).</summary>
    private static readonly Dictionary<string, string[]> CodigosGoodTools = new(StringComparer.Ordinal)
    {
        ["U"] = ["USA", "USA, Europe", "World", "Japan, USA", "USA, Korea", "USA, Brazil"],
        ["E"] = ["Europe", "USA, Europe", "World", "Europe, Brazil", "Japan, Europe"],
        ["J"] = ["Japan", "Japan, USA", "Japan, Korea", "Japan, Europe", "World", "Asia"],
        ["UE"] = ["USA, Europe", "World", "USA", "Europe"],
        ["EU"] = ["USA, Europe", "World", "USA", "Europe"],
        ["JU"] = ["Japan, USA", "World", "USA", "Japan"],
        ["UJ"] = ["Japan, USA", "World", "USA", "Japan"],
        ["JE"] = ["Japan, Europe", "World", "Europe", "Japan"],
        ["JUE"] = ["World", "Japan, USA", "USA, Europe", "Japan, Europe"],
        ["UEJ"] = ["World", "Japan, USA", "USA, Europe", "Japan, Europe"],
        ["W"] = ["World", "Japan, USA", "USA, Europe"],
        ["B"] = ["Brazil", "Europe, Brazil", "USA, Brazil"],
        ["K"] = ["Korea", "Japan, Korea", "USA, Korea"],
        ["A"] = ["Australia", "Europe"],
        ["F"] = ["France", "Europe"],
        ["G"] = ["Germany", "Europe"],
        ["S"] = ["Spain", "Europe"],
        ["I"] = ["Italy", "Europe"],
        ["Sw"] = ["Sweden", "Europe"],
        ["Ch"] = ["China"],
        ["As"] = ["Asia"],
    };

    private static IEnumerable<string> GruposEntreParenteses(string nome)
    {
        var inicio = -1;
        for (var i = 0; i < nome.Length; i++)
        {
            if (nome[i] == '(')
            {
                inicio = i + 1;
            }
            else if (nome[i] == ')' && inicio >= 0)
            {
                yield return nome[inicio..i];
                inicio = -1;
            }
        }
    }
}

// SPDX-License-Identifier: MIT
using System.Globalization;

namespace Arkyn.Core.Identificacao;

/// <summary>Faixa de dados de um <c>.cue</c>: arquivo, formato do setor e onde ela começa dentro do arquivo.</summary>
/// <param name="Arquivo">Caminho absoluto (resolvido a partir da pasta do <c>.cue</c>).</param>
/// <param name="Modo">Como o <c>.cue</c> escreve: <c>MODE2/2352</c>, <c>MODE1/2048</c>...</param>
/// <param name="InicioSetor">Setor do <c>INDEX 01</c> dentro do arquivo (0 nos dumps comuns).</param>
public sealed record FaixaDados(string Arquivo, string Modo, long InicioSetor);

/// <summary>O que interessa de um <c>.cue</c>: os arquivos citados (que deixam de ser jogos) e a primeira faixa de dados.</summary>
public sealed record FolhaCue(IReadOnlyList<string> Arquivos, FaixaDados? Dados);

/// <summary>
/// Leitura dos arquivos-índice de disco: <c>.cue</c> (faixas e arquivos) e <c>.m3u</c> (discos de um jogo).
/// São texto pequeno; a varredura lê os dois em toda passada para saber quais <c>.bin</c> e <c>.cue</c>
/// pertencem a outro jogo. Arquivo maior que <see cref="TamanhoMaximo"/> não é lista de disco.
/// </summary>
public static class ListasDeDisco
{
    public const int TamanhoMaximo = 64 * 1024;

    /// <summary>Lê um <c>.cue</c> do disco (só leitura). Devolve null se não for texto de cue plausível.</summary>
    public static FolhaCue? LerCue(string caminho)
    {
        var texto = LerTexto(caminho);
        return texto is null ? null : InterpretarCue(texto, Path.GetDirectoryName(Path.GetFullPath(caminho))!);
    }

    /// <summary>Lê um <c>.m3u</c> do disco (só leitura): os discos em ordem, com caminho absoluto.</summary>
    public static IReadOnlyList<string> LerM3u(string caminho)
    {
        var texto = LerTexto(caminho);
        return texto is null ? [] : InterpretarM3u(texto, Path.GetDirectoryName(Path.GetFullPath(caminho))!);
    }

    public static FolhaCue InterpretarCue(string texto, string pasta)
    {
        var arquivos = new List<string>();
        string? arquivoAtual = null;
        string? modoDados = null;
        string? arquivoDados = null;
        long inicio = 0;
        var aguardandoIndice = false;
        foreach (var bruta in texto.Split('\n'))
        {
            var linha = bruta.Trim();
            if (linha.StartsWith("FILE ", StringComparison.OrdinalIgnoreCase))
            {
                var nome = NomeDoArquivo(linha[5..]);
                if (nome is not null)
                {
                    arquivoAtual = Resolver(pasta, nome);
                    arquivos.Add(arquivoAtual);
                }
            }
            else if (linha.StartsWith("TRACK ", StringComparison.OrdinalIgnoreCase) && modoDados is null && arquivoAtual is not null)
            {
                var partes = linha.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (partes.Length >= 3 && partes[2].StartsWith("MODE", StringComparison.OrdinalIgnoreCase))
                {
                    modoDados = partes[2].ToUpperInvariant();
                    arquivoDados = arquivoAtual;
                    aguardandoIndice = true;
                }
            }
            else if (aguardandoIndice && linha.StartsWith("INDEX ", StringComparison.OrdinalIgnoreCase))
            {
                var partes = linha.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (partes.Length >= 3 && partes[1] == "01")
                {
                    inicio = Setor(partes[2]);
                    aguardandoIndice = false;
                }
            }
        }
        return new FolhaCue(arquivos, modoDados is null ? null : new FaixaDados(arquivoDados!, modoDados, inicio));
    }

    public static IReadOnlyList<string> InterpretarM3u(string texto, string pasta) =>
    [
        .. texto.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .Select(l => Resolver(pasta, l)),
    ];

    private static string? LerTexto(string caminho)
    {
        using var fluxo = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.SequentialScan);
        if (fluxo.Length > TamanhoMaximo)
        {
            return null;
        }
        using var leitor = new StreamReader(fluxo, detectEncodingFromByteOrderMarks: true);
        return leitor.ReadToEnd();
    }

    /// <summary><c>"nome com espaço.bin" BINARY</c> ou <c>nome.bin BINARY</c>.</summary>
    private static string? NomeDoArquivo(string resto)
    {
        resto = resto.Trim();
        if (resto.StartsWith('"'))
        {
            var fim = resto.IndexOf('"', 1);
            return fim > 1 ? resto[1..fim] : null;
        }
        var espaco = resto.LastIndexOf(' ');
        var nome = espaco > 0 ? resto[..espaco] : resto;
        return nome.Length > 0 ? nome : null;
    }

    private static string Resolver(string pasta, string nome)
    {
        nome = nome.Replace('/', Path.DirectorySeparatorChar);
        return Path.GetFullPath(Path.IsPathRooted(nome) ? nome : Path.Combine(pasta, nome));
    }

    /// <summary><c>mm:ss:ff</c> (75 quadros por segundo) → número do setor.</summary>
    private static long Setor(string msf)
    {
        var p = msf.Split(':');
        return p.Length == 3
            && int.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out var m)
            && int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out var s)
            && int.TryParse(p[2], NumberStyles.None, CultureInfo.InvariantCulture, out var f)
            ? (((m * 60L) + s) * 75) + f
            : 0;
    }
}

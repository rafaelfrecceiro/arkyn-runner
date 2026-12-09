// SPDX-License-Identifier: GPL-2.0-or-later
using System.Text.RegularExpressions;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Core.Identificacao;
using Arkyn.Runner.Diagnostico;

namespace Arkyn.Runner.Libretro;

/// <summary>
/// Os discos do jogo aberto (O2-E6b, §7.1 v9), só em jogo de mais de um disco: o <c>discos</c> do evento <c>painel</c>,
/// o <c>disco</c> do <c>slot-NN.json</c> e a troca pelo comando <c>disco</c> do pipe. Os nomes vêm das linhas do
/// <c>.m3u</c> (nome do arquivo limpo); se o núcleo carregou outra quantidade, do rótulo do núcleo ou "Disco N".
/// </summary>
internal sealed partial class DiscosJogo
{
    private readonly IControleDiscos _controle;

    private DiscosJogo(IControleDiscos controle, IReadOnlyList<string> nomes)
    {
        _controle = controle;
        Nomes = nomes;
    }

    public IReadOnlyList<string> Nomes { get; }

    public int Total => _controle.Total;

    public int Atual => _controle.Atual;

    /// <summary>Nulo sem interface de discos ou com um disco só (o painel não mostra a troca).</summary>
    /// <param name="caminhoJogo">O caminho que o núcleo recebeu (o <c>.m3u</c>, inclusive o extraído de um zip).</param>
    public static DiscosJogo? Criar(IControleDiscos? controle, string caminhoJogo)
    {
        if (controle is null)
        {
            return null;
        }
        var total = controle.Total;
        if (total < 2)
        {
            return null;
        }
        var doM3u = NomesDoM3u(caminhoJogo);
        IReadOnlyList<string> nomes = doM3u.Count == total
            ? doM3u
            : [.. Enumerable.Range(0, total).Select(i => controle.Rotulo(i) ?? $"Disco {i + 1}")];
        Log.Info($"Discos: {total} ({string.Join(" | ", nomes)}); na bandeja, o {controle.Atual + 1}.");
        return new DiscosJogo(controle, nomes);
    }

    /// <summary>O <c>discos</c> do evento <c>painel</c>; nulo se o núcleo der um índice fora da faixa (com log).</summary>
    public Discos? ParaContrato()
    {
        var (atual, total) = (Atual, Total);
        if (total != Nomes.Count || atual < 0 || atual >= total)
        {
            Log.Erro($"Discos fora do esperado (disco {atual + 1} de {total}, {Nomes.Count} nomes): o painel sai sem a troca.");
            return null;
        }
        return new Discos(atual, total, Nomes);
    }

    /// <summary>O <c>disco</c> do <c>slot-NN.json</c>: o índice em curso, ou nulo se o núcleo der um fora da faixa.</summary>
    public int? ParaSlot()
    {
        var atual = Atual;
        return atual >= 0 && atual < Total ? atual : null;
    }

    /// <summary>Troca para o disco <paramref name="indice"/>; o mesmo disco não é troca. Falso = fora da faixa ou recusado.</summary>
    public bool Trocar(int indice)
    {
        if (indice < 0 || indice >= Total)
        {
            return false;
        }
        return indice == Atual || _controle.Trocar(indice);
    }

    /// <summary>
    /// Nome para o painel a partir do arquivo: sem extensão, <c>_</c> vira espaço e saem os grupos entre parênteses ou
    /// colchetes, menos o do disco (<c>Final Fantasy VII (USA) (Disc 1).chd</c> → <c>Final Fantasy VII (Disc 1)</c>).
    /// </summary>
    internal static string NomeLimpo(string arquivo)
    {
        var bruto = Path.GetFileNameWithoutExtension(arquivo).Replace('_', ' ');
        var limpo = Espacos().Replace(Grupo().Replace(bruto, g => GrupoDeDisco().IsMatch(g.Value.Trim()) ? g.Value : ""), " ").Trim();
        return limpo.Length > 0 ? limpo : bruto.Trim();
    }

    private static IReadOnlyList<string> NomesDoM3u(string caminho)
    {
        if (!Path.GetExtension(caminho).Equals(".m3u", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }
        try
        {
            return [.. ListasDeDisco.LerM3u(caminho).Select(NomeLimpo)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Log.Aviso($"Discos: não deu para reler o .m3u ({ex.Message}); os nomes vêm do núcleo.");
            return [];
        }
    }

    [GeneratedRegex(@"\s*[\(\[][^\(\)\[\]]*[\)\]]")]
    private static partial Regex Grupo();

    [GeneratedRegex(@"^[\(\[]\s*(?:disc|disco|disk|cd)\s*\d", RegexOptions.IgnoreCase)]
    private static partial Regex GrupoDeDisco();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Espacos();
}

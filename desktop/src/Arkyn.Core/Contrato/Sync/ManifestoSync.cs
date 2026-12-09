// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Arkyn.Core.Contrato.Ponte;

namespace Arkyn.Core.Contrato.Sync;

/// <summary>Quem gravou uma revisão (§4.8): o id do aparelho (GUID, nunca restaurado) e o nome que o dono deu a ele.</summary>
public sealed record AparelhoSync(string Id, string Nome);

/// <summary>Um arquivo de save citado pelo manifesto: o nome dentro da pasta do jogo e o objeto pelo SHA-256 do conteúdo descomprimido.</summary>
public sealed record ArquivoSync(string Nome, string Sha256, long Bytes);

/// <summary>
/// O manifesto de um jogo na pasta de nuvem (§4.8, ADR-024): <c>Arkyn-saves\jogos\&lt;sistema&gt;\&lt;chave&gt;\atual.json</c>
/// e cada revisão guardada em <c>revisoes\</c>. Mesma forma nos dois (fixtures <c>contrato/fixtures/sync/</c>). Lido
/// com as opções estritas da ponte (<see cref="JsonPonte.Opcoes"/>): campo a mais ou a menos reprova.
/// </summary>
/// <param name="Revisao">Inteiro que só sobe (a primeira é 1).</param>
/// <param name="GravadoEm">Relógio de quem gravou: só informativo (aparece na tela do conflito); nenhuma decisão usa.</param>
/// <param name="TempoS">Tempo total de jogo em quem gravou, ou null sem o dado.</param>
public sealed record ManifestoSync(
    int VersaoFormato,
    SistemaId Sistema,
    string Chave,
    string Nome,
    long Revisao,
    AparelhoSync Aparelho,
    DateTimeOffset GravadoEm,
    long? TempoS,
    IReadOnlyList<ArquivoSync> Arquivos) : IJsonOnDeserialized
{
    public const int FormatoAtual = 1;

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (FormaSync.Problema(this) is { } problema)
        {
            throw new JsonException(problema);
        }
    }
}

/// <summary>Regras de forma do manifesto e dos nomes de arquivo da sincronização (§4.4, §4.8).</summary>
public static partial class FormaSync
{
    /// <summary>
    /// O nome é um dos arquivos que sincronizam (§4.8): <c>&lt;chave&gt;.srm</c>, <c>slot-NN.state/.png/.json</c> (01 a 10),
    /// <c>auto.state/.png/.json</c> ou um dos <paramref name="extras"/> (os <c>nucleo.salvos</c> do catálogo, como o
    /// <c>bram.brm</c> do Sega CD na 0.4.3).
    /// </summary>
    public static bool NomeValido(string? nome, string chave, IReadOnlyCollection<string>? extras = null) =>
        nome is not null
        && (nome == chave + ".srm"
            || RegexSlotOuAuto().IsMatch(nome)
            || (extras is not null && extras.Contains(nome, StringComparer.Ordinal)));

    public static bool ChaveValida(string? chave) => chave is not null && RegexChave().IsMatch(chave);

    public static bool ShaValido(string? sha) => sha is not null && RegexSha().IsMatch(sha);

    /// <summary>O primeiro problema de forma do manifesto, ou null. Nomes fora da lista não são problema aqui (veja <see cref="NomeValido"/>).</summary>
    public static string? Problema(ManifestoSync m)
    {
        if (m.VersaoFormato != ManifestoSync.FormatoAtual)
        {
            return $"versaoFormato {m.VersaoFormato} não é a {ManifestoSync.FormatoAtual}.";
        }
        if (!ChaveValida(m.Chave))
        {
            return "chave fora do formato [a-z0-9-]{1,80}.";
        }
        if (m.Revisao < 1 || m.TempoS is < 0 || m.Nome.Length == 0)
        {
            return "revisao ≥ 1, tempoS ≥ 0 e nome não vazio.";
        }
        if (m.Aparelho.Id.Length is 0 or > 64 || m.Aparelho.Nome.Length is 0 or > ConfigSync.AparelhoMaximo)
        {
            return "aparelho fora do formato.";
        }
        var nomes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in m.Arquivos)
        {
            if (a is null || a.Nome.Length is 0 or > 120 || a.Nome.IndexOfAny(['/', '\\', ':']) >= 0 || a.Nome is "." or ".."
                || !ShaValido(a.Sha256) || a.Bytes < 0 || !nomes.Add(a.Nome))
            {
                return $"arquivo fora do formato: {a?.Nome}.";
            }
        }
        return null;
    }

    [GeneratedRegex("^(slot-(0[1-9]|10)|auto)\\.(state|png|json)$", RegexOptions.CultureInvariant)]
    private static partial Regex RegexSlotOuAuto();

    [GeneratedRegex("^[a-z0-9-]{1,80}$", RegexOptions.CultureInvariant)]
    private static partial Regex RegexChave();

    [GeneratedRegex("^[0-9a-f]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex RegexSha();
}

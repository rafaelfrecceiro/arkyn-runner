// SPDX-License-Identifier: MIT
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Arkyn.Core.Slots;

namespace Arkyn.Core.Contrato.Ponte;

public sealed record ConquistaJogo(uint Id, string Nome, string Descricao, uint Pontos, bool Desbloqueada);
public sealed record ConquistasJogo(string Hash, IReadOnlyList<ConquistaJogo> Itens)
{
    public ResumoConquistas? Resumo() =>
        Itens is { Count: > 0 } ? new(Itens.Count(i => i.Desbloqueada), Itens.Count) : null;
}

public sealed record ResumoConquistas(int Desbloqueadas, int Total);

public static class CacheConquistas
{
    public const string AmbienteUsuario = "ARKYN_RA_USUARIO";
    public const string AmbienteToken = "ARKYN_RA_TOKEN";
    public const string AmbienteCache = "ARKYN_RA_CACHE";

    public static string Arquivo(string pasta, string usuario, string sistema, string chave)
    {
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{usuario.ToUpperInvariant()}\n{sistema.ToLowerInvariant()}\n{chave}")));
        return Path.Combine(Pasta(pasta), id + ".json");
    }

    // Uma enumeração para a biblioteca inteira. Só os jogos com arquivo correspondente são lidos.
    public static HashSet<string> Arquivos(string pasta)
    {
        try
        {
            return Directory.EnumerateFiles(Pasta(pasta), "*.json").ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static string Pasta(string dados) => Path.Combine(dados, "conquistas");

    public static ConquistasJogo? Ler(string arquivo)
    {
        try
        {
            var jogo = JsonSerializer.Deserialize<ConquistasJogo>(File.ReadAllBytes(arquivo), JsonPonte.Opcoes);
            return jogo?.Hash is { Length: 32 } && jogo.Itens is not null && jogo.Itens.All(i => i is not null) ? jogo : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public static void Gravar(string arquivo, ConquistasJogo jogo) =>
        GravacaoAtomica.Gravar(arquivo, JsonSerializer.SerializeToUtf8Bytes(jogo, JsonPonte.Opcoes));
}
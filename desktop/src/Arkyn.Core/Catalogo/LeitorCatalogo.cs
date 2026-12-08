// SPDX-License-Identifier: MIT
using System.Text.Json;
using Arkyn.Core.Contrato.Ponte;

namespace Arkyn.Core.Catalogo;

/// <summary>Resultado da leitura: o catálogo só com os sistemas válidos e a lista de problemas encontrados.</summary>
/// <remarks>Problema nenhum é a única situação aceitável no build: o teste do catálogo embutido exige a lista vazia.
/// Em produção, um catálogo com defeito não derruba o app: os sistemas inválidos ficam de fora e o problema vai para o log.</remarks>
public sealed record ResultadoCatalogo(CatalogoSistemas Catalogo, IReadOnlyList<string> Problemas)
{
    public bool Valido => Problemas.Count == 0;
}

/// <summary>Lê e valida o <c>sistemas.json</c> (tecnico.md §6.3). Nunca lança exceção.</summary>
public static class LeitorCatalogo
{
    private const string Recurso = "Arkyn.Core.Catalogo.sistemas.json";

    private static readonly Lazy<ResultadoCatalogo> EmbutidoLazy = new(LerEmbutido);

    /// <summary>O catálogo embutido no Core (lido uma vez).</summary>
    public static ResultadoCatalogo Embutido => EmbutidoLazy.Value;

    public static ResultadoCatalogo Ler(string json)
    {
        CatalogoSistemas? lido;
        try
        {
            lido = JsonSerializer.Deserialize<CatalogoSistemas>(json, JsonPonte.Opcoes);
        }
        catch (JsonException ex)
        {
            return new ResultadoCatalogo(CatalogoSistemas.Vazio, [$"JSON inválido: {ex.Message}"]);
        }
        if (lido is null)
        {
            return new ResultadoCatalogo(CatalogoSistemas.Vazio, ["O catálogo está vazio (null)."]);
        }
        return ValidadorCatalogo.Validar(lido);
    }

    public static ResultadoCatalogo Ler(Stream conteudo)
    {
        using var leitor = new StreamReader(conteudo);
        return Ler(leitor.ReadToEnd());
    }

    private static ResultadoCatalogo LerEmbutido()
    {
        using var recurso = typeof(LeitorCatalogo).Assembly.GetManifestResourceStream(Recurso);
        return recurso is null
            ? new ResultadoCatalogo(CatalogoSistemas.Vazio, [$"Recurso {Recurso} não está embutido no Core."])
            : Ler(recurso);
    }
}

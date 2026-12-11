// SPDX-License-Identifier: MIT
namespace Arkyn.Core.Contrato.Sync;

/// <summary>Identidade pública da conta. O código de acesso nunca faz parte da resposta.</summary>
public sealed record ContaSyncVps(string Id, string Nome);

public sealed record CodigoPareamentoSync(string Codigo, DateTimeOffset ExpiraEm)
{
    public override string ToString() => "CodigoPareamentoSync(***)";
}

public sealed record ContaPareadaSync(ContaSyncVps Conta, string Credencial)
{
    public override string ToString() => "ContaPareadaSync(***)";
}

public static class AcessoSyncVps
{
    public const string Prefixo = "/api/saves/v1";
    public const long LimiteArquivo = 64L * 1024 * 1024;
    public const long LimiteUpload = LimiteArquivo + 1024 * 1024;

    public static bool CodigoValido(string? codigo) =>
        codigo is { Length: 43 } && codigo.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    public const int DigitosPareamento = 8;

    public static bool PareamentoValido(string? codigo) =>
        codigo is { Length: DigitosPareamento } && codigo.All(char.IsAsciiDigit);

    public static string? NormalizarPareamento(string codigo)
    {
        if (codigo.Length > 24)
        {
            return null;
        }
        var digitos = string.Concat(codigo.Where(c => c != '-' && !char.IsWhiteSpace(c)));
        return PareamentoValido(digitos) ? digitos : null;
    }

    public static bool IdValido(string? id) =>
        id is not null && Guid.TryParseExact(id, "N", out var guid) && guid.ToString("N") == id;
}

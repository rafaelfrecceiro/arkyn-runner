// SPDX-License-Identifier: MIT
using System.Text;

namespace Arkyn.Core.Contrato.Sync;

public sealed record UsuarioSenhaSync(string Usuario, string Senha)
{
    public override string ToString() => "UsuarioSenhaSync(***)";
}

public static class RegrasContaSync
{
    public const int UsuarioMinimo = 3;
    public const int UsuarioMaximo = 24;
    public const int SenhaMinima = 15;
    public const int SenhaMaxima = 128;

    public static string? NormalizarUsuario(string? usuario)
    {
        var limpo = usuario?.Trim();
        return limpo is { Length: >= UsuarioMinimo and <= UsuarioMaximo }
            && char.IsAsciiLetterOrDigit(limpo[0]) && limpo.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
            ? limpo.ToLowerInvariant()
            : null;
    }

    public static string? NormalizarSenha(string? senha)
    {
        // O limite em UTF-16 antes da normalização mantém o custo limitado, inclusive com entrada não válida.
        if (senha is null || senha.Length > SenhaMaxima * 2 || senha.Any(char.IsControl) || string.IsNullOrWhiteSpace(senha))
        {
            return null;
        }
        try
        {
            var normalizada = senha.Normalize(NormalizationForm.FormC);
            var comprimento = normalizada.EnumerateRunes().Count();
            return comprimento is >= SenhaMinima and <= SenhaMaxima ? normalizada : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}

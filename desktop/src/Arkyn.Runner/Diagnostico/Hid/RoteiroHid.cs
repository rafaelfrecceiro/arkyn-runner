// SPDX-License-Identifier: GPL-2.0-or-later
namespace Arkyn.Runner.Diagnostico.Hid;

/// <summary>Um passo do roteiro na tela: o que fazer e quanto tempo há para fazer.</summary>
internal sealed record PassoRoteiro(string Texto, double Segundos);

/// <summary>Onde o roteiro está num instante: o passo (ou <see cref="RoteiroHid.Passos"/>.Count no fim) e quanto falta.</summary>
internal readonly record struct PosicaoRoteiro(int Indice, double Restante, bool Terminou);

/// <summary>
/// O roteiro da P-3 revista (T-091, ADR-018). Anda sozinho pelo relógio, porque o que se quer descobrir é justamente
/// se o aparelho avisa quando M1/M2 são apertados: não dá para esperar por eles para avançar. Cada passo vira uma
/// linha no arquivo, e o resumo final agrupa o que apareceu em cada um.
/// </summary>
internal static class RoteiroHid
{
    public static readonly IReadOnlyList<PassoRoteiro> Passos =
    [
        new("Não toque em nada: medindo o repouso.", 5),
        new("Toque M1 três vezes, devagar.", 8),
        new("Segure M1 por 2 segundos e solte.", 6),
        new("Toque M2 três vezes, devagar.", 8),
        new("Segure M2 por 2 segundos e solte.", 6),
        new("Segure M1 e M2 juntos por 2 segundos e solte.", 6),
        new("Toque View três vezes, devagar.", 8),
        new("Segure View por 2 segundos e solte.", 6),
        new("Toque Menu três vezes, devagar.", 8),
        new("Segure Menu por 2 segundos e solte.", 6),
        new("Toque o botão Xbox uma vez. Se o sistema abrir algo, feche e volte para esta tela.", 12),
        new("Segure o botão Xbox por 2 segundos e solte. Se abrir algo, feche e volte.", 12),
    ];

    public static double Total { get; } = Passos.Sum(p => p.Segundos);

    public static PosicaoRoteiro Em(double segundos)
    {
        var inicio = 0.0;
        for (var i = 0; i < Passos.Count; i++)
        {
            var fim = inicio + Passos[i].Segundos;
            if (segundos < fim)
            {
                return new PosicaoRoteiro(i, fim - Math.Max(segundos, 0), false);
            }
            inicio = fim;
        }
        return new PosicaoRoteiro(Passos.Count, 0, true);
    }
}

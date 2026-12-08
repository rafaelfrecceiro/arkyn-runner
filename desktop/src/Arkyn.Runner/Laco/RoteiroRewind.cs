// SPDX-License-Identifier: GPL-2.0-or-later
namespace Arkyn.Runner.Laco;

/// <summary>
/// Medição da T-030 sem mão no teclado (<c>--rewind-aos S --segurar-rewind D [--repetir-rewind P]</c>): o M1 fica
/// "segurado" de <see cref="InicioS"/> por <see cref="DuracaoS"/> segundos de relógio e, com
/// <see cref="PeriodoS"/> &gt; 0, de novo a cada período. Passa pelo mesmo caminho do aperto e do soltar do M1.
/// </summary>
internal sealed record RoteiroRewind(double InicioS, double DuracaoS, double PeriodoS = 0)
{
    /// <summary>O M1 está segurado no segundo <paramref name="t"/> do relógio do laço.</summary>
    public bool Segurando(double t)
    {
        if (t < InicioS || DuracaoS <= 0)
        {
            return false;
        }
        var desde = t - InicioS;
        if (PeriodoS > 0)
        {
            desde %= PeriodoS;
        }
        return desde < DuracaoS;
    }
}

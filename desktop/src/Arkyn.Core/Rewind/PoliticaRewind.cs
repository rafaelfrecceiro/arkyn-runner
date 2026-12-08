// SPDX-License-Identifier: MIT
namespace Arkyn.Core.Rewind;

/// <summary>
/// Regras do orçamento do rewind (§6.4): 30 s de relógio, no máximo 512 MB. A captura acontece a cada
/// <c>intervaloQuadros</c> quadros de relógio (60 por segundo, em qualquer velocidade: a 12× cada captura cobre 12
/// quadros de jogo).
/// </summary>
public static class PoliticaRewind
{
    public const double SegundosPadrao = 30;
    public const long TetoPadraoBytes = 512L * 1024 * 1024;
    public const double QuadrosRelogioPorSegundo = 60;

    /// <summary>Intervalos aceitos, em ordem; o ajuste automático anda nesta escada.</summary>
    public static readonly int[] Intervalos = [1, 2, 3, 4, 6, 8];

    /// <summary>Segundos de relógio que <paramref name="capturas"/> cobrem com o intervalo dado.</summary>
    public static double SegundosCobertos(int capturas, int intervalo) =>
        capturas * intervalo / QuadrosRelogioPorSegundo;

    /// <summary>Capturas que cobrem <paramref name="segundos"/> de relógio no intervalo dado (o <see cref="AnelRewind.LimiteCapturas"/>).</summary>
    public static int LimiteCapturas(double segundos, int intervalo) =>
        (int)Math.Ceiling(segundos * QuadrosRelogioPorSegundo / Math.Max(1, intervalo));

    /// <summary>
    /// Se o anel descartou capturas desde <paramref name="descartadasAntes"/> (a contagem no último ajuste) e cobre
    /// menos que <paramref name="segundosAlvo"/>, sobe um degrau no intervalo (o chamador registra no log). Senão,
    /// mantém. Só um degrau por descarte novo: depois de subir, espera o anel encher de novo.
    /// </summary>
    public static int Ajustar(int intervalo, AnelRewind anel, long descartadasAntes, double segundosAlvo = SegundosPadrao)
    {
        if (anel.Descartadas <= descartadasAntes || SegundosCobertos(anel.Quantidade, intervalo) >= segundosAlvo)
        {
            return intervalo;
        }
        var proximo = Intervalos.FirstOrDefault(i => i > intervalo);
        return proximo == 0 ? intervalo : proximo;
    }

    /// <summary>
    /// Menor intervalo da escada em que (a) a memória estimada para <paramref name="segundosAlvo"/> cabe em
    /// <paramref name="fracaoDoTeto"/> do teto e (b) o custo médio de captura por quadro de relógio fica dentro de
    /// <paramref name="orcamentoMsPorQuadro"/>. Se nenhum servir, o maior.
    /// </summary>
    public static int Recomendar(double bytesPorCaptura, long bytesBuffers, double msPorCaptura,
        double segundosAlvo = SegundosPadrao, long tetoBytes = TetoPadraoBytes,
        double fracaoDoTeto = 0.5, double orcamentoMsPorQuadro = 1.0)
    {
        foreach (var i in Intervalos)
        {
            var capturas = segundosAlvo * QuadrosRelogioPorSegundo / i;
            var memoria = (capturas * bytesPorCaptura) + bytesBuffers;
            if (memoria <= tetoBytes * fracaoDoTeto && msPorCaptura / i <= orcamentoMsPorQuadro)
            {
                return i;
            }
        }
        return Intervalos[^1];
    }
}

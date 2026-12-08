// SPDX-License-Identifier: GPL-2.0-or-later
namespace Arkyn.Runner.Laco;

/// <summary>
/// Decide quantos <c>retro_run</c> cabem em cada volta do laço (§6.4). A volta é marcada pelo vsync.
/// <list type="bullet">
/// <item><b>Sincronizado</b>: quando a tela é um múltiplo inteiro do fps do núcleo (dentro da tolerância, ±1%),
/// roda 1 quadro a cada N vsyncs (60 Hz → N=1; 120 Hz → N=2). O núcleo fica um pouco mais rápido ou mais lento que
/// o original, e o áudio compensa com a <see cref="RazaoAudioBase"/> (mais o ajuste dinâmico).</item>
/// <item><b>Relógio</b>: senão (75 Hz, 144 Hz...), acumulador de tempo real; alguns vsyncs ficam sem quadro novo.</item>
/// </list>
/// Vsync perdido (dt de 2 períodos) conta como 2 vsyncs. No máximo <see cref="MaxQuadrosPorVolta"/> por volta,
/// para um engasgo longo não virar uma rajada.
/// </summary>
public sealed class Ritmo
{
    public const int MaxQuadrosPorVolta = 3;
    private const double DtMaxRelogio = 0.1;

    private readonly double _hz;
    private int _vsyncsAcumulados;
    private double _tempoAcumulado;

    public Ritmo(double fpsNucleo, double hzTela, double tolerancia = 0.01)
    {
        if (fpsNucleo <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(fpsNucleo));
        }
        FpsNucleo = fpsNucleo;
        _hz = hzTela;
        if (hzTela > 0)
        {
            var n = Math.Max(1, (int)Math.Round(hzTela / fpsNucleo));
            var fpsEfetivo = hzTela / n;
            if (Math.Abs((fpsEfetivo / fpsNucleo) - 1) <= tolerancia)
            {
                Sincronizado = true;
                VsyncsPorQuadro = n;
                RazaoAudioBase = fpsEfetivo / fpsNucleo;
                return;
            }
        }
        Sincronizado = false;
        VsyncsPorQuadro = 0;
        RazaoAudioBase = 1.0;
    }

    public double FpsNucleo { get; }
    public bool Sincronizado { get; }
    public int VsyncsPorQuadro { get; }

    /// <summary>Razão de frequência do áudio que compensa o fps efetivo (1,0 no modo relógio).</summary>
    public double RazaoAudioBase { get; }

    /// <summary>Quantos quadros do núcleo rodar nesta volta, dado o tempo desde a volta anterior.</summary>
    public int Avancar(double dtSegundos)
    {
        if (Sincronizado)
        {
            var vsyncs = Math.Clamp((int)Math.Round(dtSegundos * _hz), 1, 4);
            _vsyncsAcumulados += vsyncs;
            var quadros = _vsyncsAcumulados / VsyncsPorQuadro;
            _vsyncsAcumulados -= quadros * VsyncsPorQuadro;
            return Math.Min(quadros, MaxQuadrosPorVolta);
        }

        _tempoAcumulado += Math.Min(Math.Max(dtSegundos, 0), DtMaxRelogio);
        var periodo = 1.0 / FpsNucleo;
        var q = (int)(_tempoAcumulado / periodo);
        _tempoAcumulado -= q * periodo;
        if (q > MaxQuadrosPorVolta)
        {
            q = MaxQuadrosPorVolta;
            _tempoAcumulado = 0;
        }
        return q;
    }
}

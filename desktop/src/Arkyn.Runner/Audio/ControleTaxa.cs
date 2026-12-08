// SPDX-License-Identifier: GPL-2.0-or-later
namespace Arkyn.Runner.Audio;

/// <summary>
/// Controle dinâmico de taxa (DRC, na linha do "Dynamic Rate Control" do RetroArch): mantém a fila de áudio
/// perto do alvo (~3 quadros) mexendo na razão de frequência do <c>SDL_AudioStream</c>.
/// Fila acima do alvo → razão &gt; base (toca um pouco mais rápido e drena); abaixo → razão &lt; base.
/// <list type="bullet">
/// <item>termo proporcional sobre a média móvel da fila (a fila sobe e desce a cada quadro);</item>
/// <item>termo integral lento, que absorve a diferença fixa entre o relógio da placa de som e o vsync
/// (sem ele a fila estaciona acima do alvo);</item>
/// <item>a razão final nunca sai de base × (1 ± <see cref="DesvioMaximo"/>).</item>
/// </list>
/// </summary>
public sealed class ControleTaxa
{
    private readonly double _alfa;
    private readonly double _ki;
    private double? _media;
    private double _integral;

    public ControleTaxa(double razaoBase, double alvoMs, double ganho = 0.005, double desvioMaximo = 0.01, double alfa = 0.05, double ki = 0.000002)
    {
        if (alvoMs <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(alvoMs));
        }
        RazaoBase = razaoBase;
        AlvoMs = alvoMs;
        Ganho = ganho;
        DesvioMaximo = desvioMaximo;
        _alfa = alfa;
        _ki = ki;
        Razao = razaoBase;
    }

    public double RazaoBase { get; }
    public double AlvoMs { get; }
    public double Ganho { get; }
    public double DesvioMaximo { get; }
    public double Razao { get; private set; }
    public double FilaMediaMs => _media ?? 0;

    /// <summary>Recebe a fila atual (ms), uma vez por volta do laço, e devolve a nova razão de frequência.</summary>
    public double Atualizar(double filaMs)
    {
        _media = _media is null ? filaMs : _media + (_alfa * (filaMs - _media.Value));
        var erro = Math.Clamp((_media.Value - AlvoMs) / AlvoMs, -1, 1);
        _integral = Math.Clamp(_integral + (erro * _ki), -DesvioMaximo / 2, DesvioMaximo / 2);
        var ajuste = Math.Clamp((erro * Ganho) + _integral, -DesvioMaximo, DesvioMaximo);
        Razao = RazaoBase * (1 + ajuste);
        return Razao;
    }
}

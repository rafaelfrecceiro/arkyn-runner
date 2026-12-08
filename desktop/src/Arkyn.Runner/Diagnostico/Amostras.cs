// SPDX-License-Identifier: GPL-2.0-or-later
using System.Globalization;

namespace Arkyn.Runner.Diagnostico;

/// <summary>Série de medições (ms, bytes...) com percentis, para os relatórios dos spikes.</summary>
internal sealed class Amostras(int capacidade = 4096)
{
    private readonly List<double> _v = new(capacidade);
    private double[]? _ordenado;

    public int Quantidade => _v.Count;
    public double Soma { get; private set; }
    public double Media => _v.Count == 0 ? 0 : Soma / _v.Count;
    public double Max => _v.Count == 0 ? 0 : P(100);

    public void Add(double valor)
    {
        _v.Add(valor);
        Soma += valor;
        _ordenado = null;
    }

    public double P(double percentil)
    {
        if (_v.Count == 0)
        {
            return 0;
        }
        _ordenado ??= [.. _v.Order()];
        var i = (int)Math.Clamp(Math.Ceiling(percentil / 100 * _ordenado.Length) - 1, 0, _ordenado.Length - 1);
        return _ordenado[i];
    }

    public int AcimaDe(double limite) => _v.Count(x => x > limite);

    /// <summary>"p50 x · p95 y · máx z" com o formato dado.</summary>
    public string Resumo(string formato = "0.000") =>
        string.Create(CultureInfo.InvariantCulture, $"p50 {P(50).ToString(formato, CultureInfo.InvariantCulture)} · p95 {P(95).ToString(formato, CultureInfo.InvariantCulture)} · máx {Max.ToString(formato, CultureInfo.InvariantCulture)}");
}

// SPDX-License-Identifier: GPL-2.0-or-later
using System.Globalization;

namespace Arkyn.Runner.Diagnostico;

/// <summary>Coleta números do laço para o log por segundo e o resumo final do spike.</summary>
internal sealed class Estatisticas
{
    private readonly List<double> _filaMs = new(20_000);
    private readonly List<double> _dtMs = new(20_000);
    private double _razaoMin = double.MaxValue, _razaoMax = double.MinValue, _razaoSoma;
    private long _razaoN;

    // janela de 1 s
    private double _janFilaMin = double.MaxValue, _janFilaMax, _janFilaSoma, _janDtMax;
    private int _janVoltas, _janQuadros;

    public long Voltas { get; private set; }
    public long Quadros { get; private set; }
    public long VoltasSemQuadro { get; private set; }
    public long VoltasComVarios { get; private set; }
    public long VsyncsPerdidos { get; private set; }

    public void Volta(double dtMs, int quadros, double periodoMs, bool contarDt)
    {
        Voltas++;
        Quadros += quadros;
        if (quadros == 0)
        {
            VoltasSemQuadro++;
        }
        else if (quadros > 1)
        {
            VoltasComVarios++;
        }
        if (contarDt)
        {
            _dtMs.Add(dtMs);
            if (periodoMs > 0 && dtMs > periodoMs * 1.5)
            {
                VsyncsPerdidos++;
            }
        }
        _janVoltas++;
        _janQuadros += quadros;
        _janDtMax = Math.Max(_janDtMax, dtMs);
    }

    public void Audio(double filaMs, double razao)
    {
        _filaMs.Add(filaMs);
        _razaoMin = Math.Min(_razaoMin, razao);
        _razaoMax = Math.Max(_razaoMax, razao);
        _razaoSoma += razao;
        _razaoN++;
        _janFilaMin = Math.Min(_janFilaMin, filaMs);
        _janFilaMax = Math.Max(_janFilaMax, filaMs);
        _janFilaSoma += filaMs;
    }

    public string FecharJanela(double segundos, double razao, long faltas)
    {
        var media = _janVoltas > 0 ? _janFilaSoma / _janVoltas : 0;
        var s = string.Create(CultureInfo.InvariantCulture,
            $"t={segundos,6:0.0}s voltas={_janVoltas} quadros={_janQuadros} dtMax={_janDtMax:0.0}ms fila(ms) min={(_janFilaMin == double.MaxValue ? 0 : _janFilaMin):0.0} med={media:0.0} max={_janFilaMax:0.0} razao={razao:0.00000} faltas={faltas}");
        _janFilaMin = double.MaxValue;
        _janFilaMax = _janFilaSoma = _janDtMax = 0;
        _janVoltas = _janQuadros = 0;
        return s;
    }

    public IEnumerable<string> Resumo(double segundos, long faltas, double msFaltando)
    {
        var inv = CultureInfo.InvariantCulture;
        yield return string.Create(inv, $"Duração: {segundos:0.0} s · voltas (vsyncs) {Voltas} ({Voltas / Math.Max(segundos, 0.001):0.00}/s) · quadros do núcleo {Quadros} ({Quadros / Math.Max(segundos, 0.001):0.000}/s)");
        yield return string.Create(inv, $"Voltas sem quadro: {VoltasSemQuadro} · com 2+ quadros: {VoltasComVarios} · vsyncs perdidos (dt > 1,5 período): {VsyncsPerdidos}");
        if (_dtMs.Count > 0)
        {
            yield return string.Create(inv, $"dt por volta (ms): p50 {P(_dtMs, 50):0.00} · p99 {P(_dtMs, 99):0.00} · p99.9 {P(_dtMs, 99.9):0.00} · máx {_dtMs.Max():0.00}");
        }
        if (_filaMs.Count > 0)
        {
            yield return string.Create(inv, $"Fila de áudio (ms): mín {_filaMs.Min():0.0} · p1 {P(_filaMs, 1):0.0} · p50 {P(_filaMs, 50):0.0} · p99 {P(_filaMs, 99):0.0} · máx {_filaMs.Max():0.0}");
            yield return string.Create(inv, $"Razão de frequência: mín {_razaoMin:0.00000} · média {_razaoSoma / _razaoN:0.00000} · máx {_razaoMax:0.00000}");
        }
        yield return string.Create(inv, $"Faltas de áudio (dispositivo pediu mais que a fila): {faltas} ({msFaltando:0.0} ms de silêncio no total)");
    }

    private static double P(List<double> v, double p)
    {
        var o = v.Order().ToArray();
        var i = (int)Math.Clamp(Math.Ceiling(p / 100 * o.Length) - 1, 0, o.Length - 1);
        return o[i];
    }
}

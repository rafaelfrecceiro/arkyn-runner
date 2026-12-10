// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Video;

namespace Arkyn.Runner.Spike.Video;

/// <summary>
/// (T-193, bancada) Tempo de GPU de um trecho por consultas de timestamp do D3D11, num anel de 8 medições: a leitura de
/// cada uma é feita quadros depois, sem esperar a GPU (<c>DONOTFLUSH</c>). Medição em intervalo disjunto (troca de
/// clock da GPU) é descartada e contada.
/// </summary>
internal sealed class CronometroGpu : IDisposable
{
    private const int Tamanho = 8;

    private readonly nint _ctx;
    private readonly nint[] _disjunto = new nint[Tamanho];
    private readonly nint[] _inicio = new nint[Tamanho];
    private readonly nint[] _fim = new nint[Tamanho];
    private readonly bool[] _pendente = new bool[Tamanho];
    private int _atual;

    public CronometroGpu(nint dispositivo, nint ctx)
    {
        _ctx = ctx;
        for (var i = 0; i < Tamanho; i++)
        {
            _disjunto[i] = D3D11.CriarConsulta(dispositivo, D3D11.QueryTimestampDisjoint);
            _inicio[i] = D3D11.CriarConsulta(dispositivo, D3D11.QueryTimestamp);
            _fim[i] = D3D11.CriarConsulta(dispositivo, D3D11.QueryTimestamp);
        }
    }

    public Amostras Ms { get; } = new(40_000);

    /// <summary>Falso = as medições que chegam são descartadas (aquecimento).</summary>
    public bool Gravando { get; set; } = true;

    public int Disjuntos { get; private set; }

    public int Perdidas { get; private set; }

    public void Comecar()
    {
        Colher();
        if (_pendente[_atual])
        {
            Perdidas++; // a GPU ainda não devolveu a de 8 quadros atrás: essa sai da conta
            _pendente[_atual] = false;
        }
        D3D11.Comecar(_ctx, _disjunto[_atual]);
        D3D11.Terminar(_ctx, _inicio[_atual]);
    }

    public void Terminar()
    {
        D3D11.Terminar(_ctx, _fim[_atual]);
        D3D11.Terminar(_ctx, _disjunto[_atual]);
        _pendente[_atual] = true;
        _atual = (_atual + 1) % Tamanho;
    }

    /// <summary>Lê as medições prontas (as que a GPU já terminou).</summary>
    public void Colher()
    {
        for (var i = 0; i < Tamanho; i++)
        {
            if (!_pendente[i] || !D3D11.LerDado<DadoDisjunto>(_ctx, _disjunto[i], out var d))
            {
                continue;
            }
            if (!D3D11.LerDado<ulong>(_ctx, _inicio[i], out var t0) || !D3D11.LerDado<ulong>(_ctx, _fim[i], out var t1))
            {
                continue;
            }
            _pendente[i] = false;
            if (d.Disjunto != 0 || d.Frequencia == 0)
            {
                Disjuntos++;
                continue;
            }
            if (Gravando)
            {
                Ms.Add((t1 - t0) * 1000.0 / d.Frequencia);
            }
        }
    }

    /// <summary>Descarrega o contexto e espera as medições pendentes (até <paramref name="prazoMs"/>).</summary>
    public void EsperarTodas(int prazoMs = 500)
    {
        D3D11.Descarregar(_ctx);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (_pendente.Any(p => p) && sw.ElapsedMilliseconds < prazoMs)
        {
            Thread.SpinWait(200);
            Colher();
        }
    }

    public void Dispose()
    {
        for (var i = 0; i < Tamanho; i++)
        {
            D3D11.Liberar(ref _disjunto[i]);
            D3D11.Liberar(ref _inicio[i]);
            D3D11.Liberar(ref _fim[i]);
        }
    }
}

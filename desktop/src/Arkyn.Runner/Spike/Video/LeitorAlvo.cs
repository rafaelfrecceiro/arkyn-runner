// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Video;
using SDL;
using static SDL.SDL3;

namespace Arkyn.Runner.Spike.Video;

/// <summary>
/// (T-193, item 4) Lê a textura-alvo do filtro (o quadro "como na tela", sem HUD nem abertura) por uma textura de
/// leitura própria: <c>CopyResource</c> → consulta de evento → <c>Map</c>. Separa a espera da GPU da cópia para a CPU.
/// </summary>
internal sealed unsafe class LeitorAlvo : IDisposable
{
    private readonly SDL_Renderer* _renderer;
    private readonly nint _ctx;
    private readonly nint _origem;
    private nint _leitura;
    private nint _evento;

    public LeitorAlvo(SDL_Renderer* renderer, nint dispositivo, nint ctx, SDL_Texture* alvo)
    {
        _renderer = renderer;
        _ctx = ctx;
        _origem = CadeiaLibrashader.TexturaD3D11(alvo);
        _leitura = D3D11.CriarTexturaLeitura(dispositivo, _origem);
        _evento = D3D11.CriarConsulta(dispositivo, 0 /* EVENT */);
        var d = D3D11.Descricao(_origem);
        (Largura, Altura) = ((int)d.Largura, (int)d.Altura);
    }

    public int Largura { get; }

    public int Altura { get; }

    public Amostras EsperaGpuMs { get; } = new();

    public Amostras CopiaMs { get; } = new();

    public Amostras TotalMs { get; } = new();

    /// <summary>BGRA com linhas contíguas.</summary>
    public byte[] Ler()
    {
        var t0 = Stopwatch.GetTimestamp();
        SDL_FlushRenderer(_renderer);
        D3D11.Copiar(_ctx, _leitura, _origem);
        D3D11.Terminar(_ctx, _evento);
        D3D11.Descarregar(_ctx);
        while (!D3D11.LerDado<int>(_ctx, _evento, out _))
        {
            Thread.SpinWait(100);
        }
        var t1 = Stopwatch.GetTimestamp();
        var m = D3D11.Mapear(_ctx, _leitura);
        var bgra = GC.AllocateUninitializedArray<byte>(Largura * Altura * 4);
        for (var y = 0; y < Altura; y++)
        {
            new ReadOnlySpan<byte>(m.Dados + (y * m.Linha), Largura * 4).CopyTo(bgra.AsSpan(y * Largura * 4));
        }
        D3D11.Desmapear(_ctx, _leitura);
        var t2 = Stopwatch.GetTimestamp();
        EsperaGpuMs.Add(Stopwatch.GetElapsedTime(t0, t1).TotalMilliseconds);
        CopiaMs.Add(Stopwatch.GetElapsedTime(t1, t2).TotalMilliseconds);
        TotalMs.Add(Stopwatch.GetElapsedTime(t0, t2).TotalMilliseconds);
        return bgra;
    }

    public void Dispose()
    {
        D3D11.Liberar(ref _leitura);
        D3D11.Liberar(ref _evento);
    }
}

// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Laco;
using Arkyn.Runner.Libretro;
using Arkyn.Runner.Video;
using SDL;
using static SDL.SDL3;

namespace Arkyn.Runner.Spike.Video;

/// <summary>
/// (T-193) O estágio de vídeo do pipeline v2 na bancada (ADR-020 item 1, sem rebobinar, moldura, abertura nem HUD):
/// quadro do núcleo → textura → filtro (uma vez por quadro novo, na textura-alvo do tamanho da área) → cópia do alvo
/// na área → present. Mede o tempo de GPU do filtro (timestamps do D3D11), o de CPU, e o intervalo entre presents
/// (vsync perdido = intervalo acima de 1,5 período da tela).
/// </summary>
internal sealed unsafe class EtapaVideoBancada : IEtapaVideo, IDisposable
{
    private readonly SDL_Renderer* _renderer;
    private readonly Nucleo _nucleo;
    private readonly IFiltroBancada _filtro;
    private readonly CronometroGpu? _crono;
    private readonly double _periodoMs;
    private SDL_Texture* _quadro;
    private SDL_Texture* _alvo;
    private int _wq, _hq;
    private FormatoPixel _formato;
    private SDL_FRect _area;
    private ulong _numero;
    private long _ultimoPresent;

    public EtapaVideoBancada(SDL_Renderer* renderer, Nucleo nucleo, IFiltroBancada filtro, CronometroGpu? crono, double hzTela)
    {
        _renderer = renderer;
        (_nucleo, _filtro, _crono) = (nucleo, filtro, crono);
        _periodoMs = hzTela > 0 ? 1000.0 / hzTela : 1000.0 / 60;
    }

    /// <summary>Medir só depois do aquecimento (o primeiro present e a carga da cadeia ficam de fora).</summary>
    public bool Medindo { get; set; }

    public Amostras CpuFiltroMs { get; } = new(40_000);

    public Amostras IntervaloMs { get; } = new(40_000);

    public int VsyncsPerdidos => IntervaloMs.AcimaDe(_periodoMs * 1.5);

    public long QuadrosFiltrados { get; private set; }

    public long Presents { get; private set; }

    public SDL_Texture* Alvo => _alvo;

    public SDL_Texture* TexturaQuadro => _quadro;

    public SDL_FRect Area => _area;

    public void Apresentar(in VoltaPasso volta) => Apresentar();

    public void Apresentar()
    {
        int w, h;
        SDL_GetRenderOutputSize(_renderer, &w, &h);
        if (_nucleo.QuadroNovo && _nucleo.LarguraQuadro > 0)
        {
            Subir(w, h);
            var t0 = Stopwatch.GetTimestamp();
            _crono?.Comecar();
            _filtro.Aplicar(_quadro, _alvo, _numero++);
            _crono?.Terminar();
            if (Medindo)
            {
                CpuFiltroMs.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                QuadrosFiltrados++;
            }
        }
        SDL_SetRenderTarget(_renderer, null);
        SDL_SetRenderDrawColor(_renderer, 0, 0, 0, 255);
        SDL_RenderClear(_renderer);
        if (_alvo != null)
        {
            var area = _area;
            SDL_RenderTexture(_renderer, _alvo, null, &area); // o vsync só copia o alvo (1:1 na área)
        }
        SDL_RenderPresent(_renderer);
        var agora = Stopwatch.GetTimestamp();
        if (Medindo && _ultimoPresent != 0)
        {
            IntervaloMs.Add(Stopwatch.GetElapsedTime(_ultimoPresent, agora).TotalMilliseconds);
            Presents++;
        }
        _ultimoPresent = agora;
    }

    /// <summary>Sobe o quadro novo e garante a textura do quadro e o alvo do tamanho da área (proporção do núcleo).</summary>
    public void Subir(int wSaida, int hSaida)
    {
        int w = _nucleo.LarguraQuadro, h = _nucleo.AlturaQuadro;
        if (_quadro == null || w != _wq || h != _hq || _nucleo.Formato != _formato)
        {
            if (_quadro != null)
            {
                SDL_DestroyTexture(_quadro);
            }
            var fmt = _nucleo.Formato switch
            {
                FormatoPixel.Xrgb8888 => SDL_PixelFormat.SDL_PIXELFORMAT_XRGB8888,
                FormatoPixel.Rgb565 => SDL_PixelFormat.SDL_PIXELFORMAT_RGB565,
                _ => SDL_PixelFormat.SDL_PIXELFORMAT_XRGB1555,
            };
            _quadro = SDL_CreateTexture(_renderer, fmt, SDL_TextureAccess.SDL_TEXTUREACCESS_STREAMING, w, h);
            (_wq, _hq, _formato) = (w, h, _nucleo.Formato);
            Log.Info($"[bancada] textura do quadro {w}x{h} {fmt}");
        }
        fixed (byte* p = _nucleo.Quadro)
        {
            SDL_UpdateTexture(_quadro, null, (nint)p, w * _nucleo.BytesPorPixel);
        }
        _nucleo.QuadroNovo = false;

        var aspecto = _nucleo.Av.Geometry.AspectRatio > 0 ? _nucleo.Av.Geometry.AspectRatio : (float)w / h;
        var area = Arredondar(Encaixar(wSaida, hSaida, aspecto));
        if (_alvo == null || (int)area.w != (int)_area.w || (int)area.h != (int)_area.h)
        {
            if (_alvo != null)
            {
                SDL_DestroyTexture(_alvo);
            }
            _alvo = SDL_CreateTexture(_renderer, SDL_PixelFormat.SDL_PIXELFORMAT_ARGB8888, SDL_TextureAccess.SDL_TEXTUREACCESS_TARGET, (int)area.w, (int)area.h);
            SDL_SetTextureBlendMode(_alvo, SDL_BlendMode.SDL_BLENDMODE_NONE); // o alfa que o preset escreve não vaza
            SDL_SetTextureScaleMode(_alvo, SDL_ScaleMode.SDL_SCALEMODE_NEAREST);
            Log.Info($"[bancada] área {(int)area.w}x{(int)area.h} em x {(int)area.x}, y {(int)area.y} (saída {wSaida}x{hSaida})");
        }
        _area = area;
    }

    /// <summary>A área em pixels inteiros (a cópia do alvo fica 1:1).</summary>
    /// <summary>O destino da 0.4.3 (<see cref="AreaJogo.Encaixar"/>) no tipo da SDL.</summary>
    internal static SDL_FRect Encaixar(int w, int h, float aspecto)
    {
        var r = AreaJogo.Encaixar(w, h, aspecto);
        return new SDL_FRect { x = r.X, y = r.Y, w = r.Largura, h = r.Altura };
    }

    internal static SDL_FRect Arredondar(SDL_FRect r)
    {
        var w = MathF.Round(r.w);
        var h = MathF.Round(r.h);
        return new SDL_FRect { x = MathF.Floor(r.x + ((r.w - w) / 2)), y = MathF.Floor(r.y + ((r.h - h) / 2)), w = w, h = h };
    }

    public void Dispose()
    {
        if (_alvo != null)
        {
            SDL_DestroyTexture(_alvo);
        }
        if (_quadro != null)
        {
            SDL_DestroyTexture(_quadro);
        }
    }
}

/// <summary>Entrada da bancada: eventos da SDL (Esc ou fechar a janela encerra); o controle é o roteiro do núcleo.</summary>
internal sealed unsafe class EntradaBancada : IEtapaEntrada
{
    public bool Sair { get; private set; }

    public bool AntesDoNucleo()
    {
        SDL_Event ev;
        while (SDL_PollEvent(&ev))
        {
            var tipo = (SDL_EventType)ev.type;
            if (tipo == SDL_EventType.SDL_EVENT_QUIT || tipo == SDL_EventType.SDL_EVENT_WINDOW_CLOSE_REQUESTED
                || (tipo == SDL_EventType.SDL_EVENT_KEY_DOWN && ev.key.scancode == SDL_Scancode.SDL_SCANCODE_ESCAPE))
            {
                Sair = true;
            }
        }
        return Sair;
    }

    public bool DepoisDoNucleo() => false;
}

/// <summary>Ritmo da bancada: um quadro de jogo por volta (o present espera o vsync; a 60 Hz, 1 quadro por vsync).</summary>
internal sealed class RitmoBancada : IRitmoPasso
{
    private readonly Stopwatch _relogio = Stopwatch.StartNew();
    private double _anterior;

    public VoltaPasso Medir()
    {
        var agora = _relogio.Elapsed.TotalSeconds;
        var volta = new VoltaPasso(agora, agora - _anterior, 1, 1);
        _anterior = agora;
        return volta;
    }

    public void Contar(in VoltaPasso volta)
    {
    }
}

/// <summary>A bancada é muda: o áudio do núcleo é descartado.</summary>
internal sealed class AudioMudo : ISaidaAudioPasso
{
    public void Som(ReadOnlySpan<short> amostras)
    {
    }

    public void Silencio()
    {
    }
}

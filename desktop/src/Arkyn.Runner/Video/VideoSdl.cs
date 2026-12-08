// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Libretro;
using SDL;
using static SDL.SDL3;

namespace Arkyn.Runner.Video;

/// <summary>
/// Janela e apresentação (§6.4): SDL3 Renderer em D3D11 com vsync, tela cheia sem borda.
/// Escala em dois passos, sem shader: inteira com nearest numa textura intermediária e depois linear até
/// preencher a altura, mantendo a proporção do núcleo (resultado tipo sharp bilinear).
/// </summary>
internal sealed unsafe class VideoSdl : IDisposable
{
    private readonly SDL_Window* _janela;
    private readonly SDL_Renderer* _renderer;
    private SDL_Texture* _texQuadro;
    private SDL_Texture* _texInter;
    private int _wQuadro, _hQuadro, _escala, _wSaida, _hSaida;
    private FormatoPixel _formato;

    public VideoSdl(bool telaCheia, int larguraJanela, int alturaJanela)
    {
        var flags = SDL_WindowFlags.SDL_WINDOW_HIGH_PIXEL_DENSITY | (telaCheia ? SDL_WindowFlags.SDL_WINDOW_FULLSCREEN : SDL_WindowFlags.SDL_WINDOW_RESIZABLE);
        _janela = SDL_CreateWindow("Arkyn", larguraJanela, alturaJanela, flags);
        if (_janela == null)
        {
            throw new FalhaMidiaException("SDL_CreateWindow: " + SDL_GetError());
        }
        _renderer = SDL_CreateRenderer(_janela, "direct3d11");
        if (_renderer == null)
        {
            // D3D11 é o caminho do produto (ADR-003). Sem ele (driver de vídeo offscreen dos testes, máquina sem
            // D3D11), a SDL escolhe outro, em vez de o jogo nem abrir.
            Log.Aviso("SDL_CreateRenderer(direct3d11): " + SDL_GetError() + " · tentando o renderer padrão");
            _renderer = SDL_CreateRenderer(_janela, (string?)null);
        }
        if (_renderer == null)
        {
            SDL_DestroyWindow(_janela);
            throw new FalhaMidiaException("SDL_CreateRenderer: " + SDL_GetError());
        }
        if (!SDL_SetRenderVSync(_renderer, 1))
        {
            Log.Aviso("Vsync não aceito: " + SDL_GetError());
        }
        if (telaCheia)
        {
            SDL_HideCursor();
        }
        var modo = SDL_GetCurrentDisplayMode(SDL_GetDisplayForWindow(_janela));
        HzTela = modo != null ? modo->refresh_rate : 0;
        Log.Info($"Vídeo: renderer {SDL_GetRendererName(_renderer)}, tela {(modo != null ? $"{modo->w}x{modo->h}" : "?")} a {HzTela:0.###} Hz, {(telaCheia ? "tela cheia sem borda" : "janela")}");
    }

    public double HzTela { get; }

    /// <summary>Rewind segurado (T-030): os quadros novos sobem um pouco dessaturados (<see cref="Dessaturacao"/>).</summary>
    public bool Dessaturado { get; set; }

    /// <summary>Desenhada por cima do jogo antes de cada present (indicadores no jogo, T-033).</summary>
    public ISobreposicao? Sobreposicao { get; set; }

    private byte[] _quadroDessaturado = [];

    /// <summary>HWND da janela do jogo (vai no evento <c>pronto</c> e serve para voltar à frente).</summary>
    public nint Hwnd => SDL_GetPointerProperty(SDL_GetWindowProperties(_janela), SDL_PROP_WINDOW_WIN32_HWND_POINTER, 0);

    /// <summary>Envia o quadro novo (se houver), desenha nos dois passos e apresenta (bloqueia no vsync).</summary>
    public void Apresentar(Nucleo nucleo)
    {
        if (nucleo.QuadroNovo && nucleo.LarguraQuadro > 0)
        {
            GarantirTexturas(nucleo.LarguraQuadro, nucleo.AlturaQuadro, nucleo.Formato);
            var quadro = nucleo.Quadro;
            if (Dessaturado)
            {
                if (_quadroDessaturado.Length < quadro.Length)
                {
                    _quadroDessaturado = new byte[quadro.Length];
                }
                Dessaturacao.Aplicar(quadro, _quadroDessaturado, nucleo.Formato);
                quadro = _quadroDessaturado.AsSpan(0, quadro.Length);
            }
            fixed (byte* p = quadro)
            {
                SDL_UpdateTexture(_texQuadro, null, (nint)p, nucleo.LarguraQuadro * nucleo.BytesPorPixel);
            }
            nucleo.QuadroNovo = false;
        }

        SDL_SetRenderDrawColor(_renderer, 0, 0, 0, 255);
        int w, h;
        SDL_GetRenderOutputSize(_renderer, &w, &h);
        var destino = default(SDL_FRect);
        if (_texQuadro != null)
        {
            AjustarEscala(w, h);

            // Passo 1: escala inteira (nearest) na textura intermediária.
            SDL_SetRenderTarget(_renderer, _texInter);
            SDL_RenderTexture(_renderer, _texQuadro, null, null);

            // Passo 2: linear até a altura da tela, na proporção do núcleo.
            SDL_SetRenderTarget(_renderer, null);
            SDL_RenderClear(_renderer);
            var aspecto = nucleo.Av.Geometry.AspectRatio > 0 ? nucleo.Av.Geometry.AspectRatio : (float)_wQuadro / _hQuadro;
            destino = Encaixar(w, h, aspecto);
            SDL_RenderTexture(_renderer, _texInter, null, &destino);
        }
        else
        {
            SDL_RenderClear(_renderer);
        }
        Sobreposicao?.Desenhar(_renderer, w, h, _texInter, destino);
        SDL_RenderPresent(_renderer);
    }

    /// <summary>Maior retângulo com a proporção pedida que cabe na saída, centralizado.</summary>
    internal static SDL_FRect Encaixar(int w, int h, float aspecto)
    {
        float dh = h, dw = h * aspecto;
        if (dw > w)
        {
            dw = w;
            dh = w / aspecto;
        }
        return new SDL_FRect { x = (w - dw) / 2, y = (h - dh) / 2, w = dw, h = dh };
    }

    /// <summary>Fator inteiro do passo 1: o maior que não passa da altura da saída (mínimo 1).</summary>
    internal static int EscalaInteira(int alturaSaida, int alturaQuadro) => Math.Max(1, alturaSaida / Math.Max(1, alturaQuadro));

    private void GarantirTexturas(int w, int h, FormatoPixel formato)
    {
        if (_texQuadro != null && w == _wQuadro && h == _hQuadro && formato == _formato)
        {
            return;
        }
        if (_texQuadro != null)
        {
            SDL_DestroyTexture(_texQuadro);
        }
        var fmt = formato switch
        {
            FormatoPixel.Xrgb8888 => SDL_PixelFormat.SDL_PIXELFORMAT_XRGB8888,
            FormatoPixel.Rgb565 => SDL_PixelFormat.SDL_PIXELFORMAT_RGB565,
            _ => SDL_PixelFormat.SDL_PIXELFORMAT_XRGB1555,
        };
        _texQuadro = SDL_CreateTexture(_renderer, fmt, SDL_TextureAccess.SDL_TEXTUREACCESS_STREAMING, w, h);
        if (_texQuadro == null)
        {
            throw new FalhaMidiaException("SDL_CreateTexture: " + SDL_GetError());
        }
        SDL_SetTextureScaleMode(_texQuadro, SDL_ScaleMode.SDL_SCALEMODE_NEAREST);
        _wQuadro = w;
        _hQuadro = h;
        _formato = formato;
        _escala = 0; // força recriar a intermediária
        Log.Info($"Textura do quadro: {w}x{h} {fmt}");
    }

    private void AjustarEscala(int wSaida, int hSaida)
    {
        var k = EscalaInteira(hSaida, _hQuadro);
        if (k == _escala && _texInter != null && wSaida == _wSaida && hSaida == _hSaida)
        {
            return;
        }
        if (_texInter != null)
        {
            SDL_DestroyTexture(_texInter);
        }
        _texInter = SDL_CreateTexture(_renderer, SDL_PixelFormat.SDL_PIXELFORMAT_XRGB8888, SDL_TextureAccess.SDL_TEXTUREACCESS_TARGET, _wQuadro * k, _hQuadro * k);
        SDL_SetTextureScaleMode(_texInter, SDL_ScaleMode.SDL_SCALEMODE_LINEAR);
        _escala = k;
        _wSaida = wSaida;
        _hSaida = hSaida;
        Log.Info($"Escala: {k}x inteira ({_wQuadro * k}x{_hQuadro * k}) + linear até {wSaida}x{hSaida}");
    }

    public void Dispose()
    {
        if (_texInter != null)
        {
            SDL_DestroyTexture(_texInter);
        }
        if (_texQuadro != null)
        {
            SDL_DestroyTexture(_texQuadro);
        }
        SDL_DestroyRenderer(_renderer);
        SDL_DestroyWindow(_janela);
    }
}

/// <summary>Falha de vídeo ou áudio da SDL (código de saída 14).</summary>
internal sealed class FalhaMidiaException(string mensagem) : Exception(mensagem);

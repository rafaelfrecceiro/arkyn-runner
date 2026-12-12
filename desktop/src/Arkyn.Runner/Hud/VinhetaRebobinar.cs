// SPDX-License-Identifier: GPL-2.0-or-later
using SDL;
using static SDL.SDL3;

namespace Arkyn.Runner.Hud;

/// <summary>Escurece suavemente só as bordas do jogo enquanto o rebobinar estiver ativo.</summary>
internal sealed unsafe class VinhetaRebobinar : IDisposable
{
    private const int Tamanho = 64;
    private SDL_Texture* _textura;
    private bool _tentou;

    public void Desenhar(SDL_Renderer* renderer, SDL_FRect destino)
    {
        if (destino.w <= 0 || destino.h <= 0)
        {
            return;
        }
        if (!_tentou)
        {
            _tentou = true;
            _textura = Criar(renderer);
        }
        if (_textura != null)
        {
            SDL_RenderTexture(renderer, _textura, null, &destino);
        }
    }

    private static SDL_Texture* Criar(SDL_Renderer* renderer)
    {
        var textura = SDL_CreateTexture(renderer, SDL_PixelFormat.SDL_PIXELFORMAT_ARGB8888,
            SDL_TextureAccess.SDL_TEXTUREACCESS_STATIC, Tamanho, Tamanho);
        if (textura == null)
        {
            return null;
        }
        Span<uint> pixels = stackalloc uint[Tamanho * Tamanho];
        for (var y = 0; y < Tamanho; y++)
        {
            for (var x = 0; x < Tamanho; x++)
            {
                var dx = (x * 2f / (Tamanho - 1)) - 1;
                var dy = (y * 2f / (Tamanho - 1)) - 1;
                var borda = Math.Clamp((MathF.Sqrt(dx * dx + dy * dy) - 0.48f) / 0.93f, 0, 1);
                var alfa = (uint)MathF.Round(54 * borda * borda);
                pixels[y * Tamanho + x] = alfa << 24;
            }
        }
        fixed (uint* p = pixels)
        {
            if (SDL_UpdateTexture(textura, null, (nint)p, Tamanho * sizeof(uint))
                && SDL_SetTextureBlendMode(textura, SDL_BlendMode.SDL_BLENDMODE_BLEND)
                && SDL_SetTextureScaleMode(textura, SDL_ScaleMode.SDL_SCALEMODE_LINEAR))
            {
                return textura;
            }
        }
        SDL_DestroyTexture(textura);
        return null;
    }

    public void Dispose()
    {
        if (_textura != null)
        {
            SDL_DestroyTexture(_textura);
            _textura = null;
        }
    }
}

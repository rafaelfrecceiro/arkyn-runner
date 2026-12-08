// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Diagnostico;
using SDL;
using static SDL.SDL3;

namespace Arkyn.Runner.Hud;

/// <summary>
/// O "vidro" da pílula (<c>backdrop-filter: blur(34px)</c> do protótipo) sem shader: o jogo atrás da pílula é copiado
/// para uma textura do tamanho dela e reduzido à metade N vezes (cada redução com filtro linear é a média exata de
/// 2×2), até ~1/32 a 1080p, e ampliado de volta ao dobro nível a nível, também linear; a metade da pílula volta
/// esticada, recortada no formato dela (<c>SDL_RenderGeometry</c>). Por cima vem a textura do SkiaSharp com o vidro forte a 72%. É composição na GPU a cada
/// quadro, como o próprio jogo: o SkiaSharp continua só redesenhando quando o valor muda. Sem o <c>saturate(1.3)</c>.
/// </summary>
internal sealed unsafe class FundoVidro : IDisposable
{
    private const int SegmentosPorMeiaVolta = 24;

    private readonly List<nint> _niveis = [];
    private int _largura, _altura;
    private readonly SDL_Vertex[] _vertices = new SDL_Vertex[1 + (2 * (SegmentosPorMeiaVolta + 1))];
    private readonly int[] _indices = new int[3 * 2 * (SegmentosPorMeiaVolta + 1)];
    private SDL_FRect _pilula;
    private float _opacidade = 1;
    private bool _falhou;

    /// <summary>Quantas reduções à metade dão um desfoque próximo do sigma de 34 px do protótipo nessa escala.</summary>
    internal static int Reducoes(double escala) => Math.Clamp((int)Math.Round(Math.Log2(Math.Max(1, 34 * escala))), 1, 6);

    /// <param name="jogo">Textura do jogo (escala inteira) e <paramref name="destinoJogo"/>, onde ela está na tela.</param>
    /// <param name="pilula">Retângulo da pílula na tela, em pixels inteiros (o y pode ser fracionário na entrada da cola).</param>
    /// <param name="opacidade">(T-104) 0 a 1: a cola entra e sai com fade, e o vidro acompanha.</param>
    public void Desenhar(SDL_Renderer* renderer, SDL_Texture* jogo, SDL_FRect destinoJogo, SDL_FRect pilula, double escala, float opacidade = 1)
    {
        if (_falhou || jogo == null || pilula.w < 2 || pilula.h < 2 || opacidade <= 0)
        {
            return;
        }
        if (!Garantir(renderer, (int)pilula.w, (int)pilula.h, Reducoes(escala)))
        {
            return;
        }
        var anterior = SDL_GetRenderTarget(renderer);
        SDL_SetRenderDrawColor(renderer, 0, 0, 0, 255);

        // Nível 0: o que está na tela atrás da pílula (fora do jogo, as faixas pretas).
        SDL_SetRenderTarget(renderer, (SDL_Texture*)_niveis[0]);
        SDL_RenderClear(renderer);
        var noNivel0 = new SDL_FRect { x = destinoJogo.x - pilula.x, y = destinoJogo.y - pilula.y, w = destinoJogo.w, h = destinoJogo.h };
        SDL_RenderTexture(renderer, jogo, null, &noNivel0);

        // Reduções à metade e, na volta, ampliações ao dobro nível a nível (esticar a menor direto para o tamanho da
        // pílula deixava manchas com bordas visíveis; a cascata de filtros lineares fica lisa).
        for (var i = 1; i < _niveis.Count; i++)
        {
            SDL_SetRenderTarget(renderer, (SDL_Texture*)_niveis[i]);
            SDL_RenderTexture(renderer, (SDL_Texture*)_niveis[i - 1], null, null);
        }
        for (var i = _niveis.Count - 2; i >= 1; i--)
        {
            SDL_SetRenderTarget(renderer, (SDL_Texture*)_niveis[i]);
            SDL_RenderTexture(renderer, (SDL_Texture*)_niveis[i + 1], null, null);
        }
        SDL_SetRenderTarget(renderer, anterior);

        opacidade = Math.Min(1, opacidade);
        if (pilula.x != _pilula.x || pilula.y != _pilula.y || pilula.w != _pilula.w || pilula.h != _pilula.h || opacidade != _opacidade)
        {
            _opacidade = opacidade;
            MontarPilula(pilula);
        }
        var textura = (SDL_Texture*)_niveis[Math.Min(1, _niveis.Count - 1)];
        var translucido = opacidade < 1;
        if (translucido)
        {
            SDL_SetTextureBlendMode(textura, SDL_BlendMode.SDL_BLENDMODE_BLEND); // o alfa do vértice faz o fade
        }
        fixed (SDL_Vertex* v = _vertices)
        fixed (int* ind = _indices)
        {
            SDL_RenderGeometry(renderer, textura, v, _vertices.Length, ind, _indices.Length);
        }
        if (translucido)
        {
            SDL_SetTextureBlendMode(textura, SDL_BlendMode.SDL_BLENDMODE_NONE);
        }
    }

    private bool Garantir(SDL_Renderer* renderer, int largura, int altura, int reducoes)
    {
        if (largura == _largura && altura == _altura && _niveis.Count == reducoes + 1)
        {
            return true;
        }
        Liberar();
        int w = largura, h = altura;
        for (var i = 0; i <= reducoes; i++)
        {
            var t = SDL_CreateTexture(renderer, SDL_PixelFormat.SDL_PIXELFORMAT_XRGB8888, SDL_TextureAccess.SDL_TEXTUREACCESS_TARGET, w, h);
            if (t == null)
            {
                Log.Aviso("HUD: textura do vidro não criada (" + SDL_GetError() + "); a pílula segue sem o desfoque.");
                Liberar();
                _falhou = true;
                return false;
            }
            SDL_SetTextureScaleMode(t, SDL_ScaleMode.SDL_SCALEMODE_LINEAR);
            SDL_SetTextureBlendMode(t, SDL_BlendMode.SDL_BLENDMODE_NONE);
            _niveis.Add((nint)t);
            w = Math.Max(1, (w + 1) / 2);
            h = Math.Max(1, (h + 1) / 2);
        }
        _largura = largura;
        _altura = altura;
        return true;
    }

    /// <summary>Leque de triângulos no formato da pílula, 1 px para dentro (a borda de verdade vem do SkiaSharp, com antisserrilhado).</summary>
    private void MontarPilula(SDL_FRect p)
    {
        _pilula = p;
        var cor = new SDL_FColor { r = 1, g = 1, b = 1, a = _opacidade };
        var r = (p.h / 2) - 1;
        var cy = p.y + (p.h / 2);
        var direita = p.x + p.w - (p.h / 2);
        var esquerda = p.x + (p.h / 2);
        SDL_Vertex Vertice(float x, float y) => new()
        {
            position = new SDL_FPoint { x = x, y = y },
            color = cor,
            tex_coord = new SDL_FPoint { x = (x - p.x) / p.w, y = (y - p.y) / p.h },
        };
        _vertices[0] = Vertice(p.x + (p.w / 2), cy);
        var n = 1;
        for (var i = 0; i <= SegmentosPorMeiaVolta; i++)
        {
            var a = (-Math.PI / 2) + (Math.PI * i / SegmentosPorMeiaVolta); // de cima para baixo, pela direita
            _vertices[n++] = Vertice(direita + (r * (float)Math.Cos(a)), cy + (r * (float)Math.Sin(a)));
        }
        for (var i = 0; i <= SegmentosPorMeiaVolta; i++)
        {
            var a = (Math.PI / 2) + (Math.PI * i / SegmentosPorMeiaVolta); // de baixo para cima, pela esquerda
            _vertices[n++] = Vertice(esquerda + (r * (float)Math.Cos(a)), cy + (r * (float)Math.Sin(a)));
        }
        var k = 0;
        for (var i = 1; i < n; i++)
        {
            _indices[k++] = 0;
            _indices[k++] = i;
            _indices[k++] = i + 1 < n ? i + 1 : 1;
        }
    }

    private void Liberar()
    {
        foreach (var t in _niveis)
        {
            SDL_DestroyTexture((SDL_Texture*)t);
        }
        _niveis.Clear();
        _largura = _altura = 0;
    }

    public void Dispose() => Liberar();
}

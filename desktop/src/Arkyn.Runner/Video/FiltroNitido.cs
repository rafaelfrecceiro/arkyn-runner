// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Runner.Diagnostico;
using SDL;
using static SDL.SDL3;

namespace Arkyn.Runner.Video;

/// <summary>
/// (v12, T-197, ADR-020) O estágio de filtro do pipeline: recebe o quadro do núcleo (já numa textura) e o desenha no destino
/// da área. A T-199 liga a librashader atrás desta interface; o que não carregar cai no <see cref="FiltroNitido"/>.
/// </summary>
internal unsafe interface IFiltroVideo : IDisposable
{
    FiltroId Id { get; }

    /// <summary>
    /// Só quando chega quadro novo do núcleo (ou a área mudou): o trabalho caro, numa textura própria. Deixa o renderer
    /// com o alvo que tinha.
    /// </summary>
    void Preparar(SDL_Renderer* renderer, SDL_Texture* quadro, int larguraQuadro, int alturaQuadro, RetanguloF destino, bool escalaInteira);

    /// <summary>A cada vsync: copia o resultado para o destino, no alvo atual do renderer.</summary>
    void Desenhar(SDL_Renderer* renderer, RetanguloF destino);

    /// <summary>O jogo como o vidro do HUD o desfoca (nulo antes do 1º quadro).</summary>
    SDL_Texture* Jogo { get; }
}

/// <summary>
/// O visual da 0.4.3 (e a reserva de todo filtro): escala inteira com <i>nearest</i> numa textura intermediária e linear
/// até o destino (tipo <i>sharp bilinear</i>), sem shader. O passo 1 roda só com quadro novo; o passo 2, a cada vsync,
/// custa o mesmo que copiar uma textura do tamanho da área, então não há textura-alvo à parte.
/// </summary>
internal sealed unsafe class FiltroNitido : IFiltroVideo
{
    private SDL_Texture* _inter;
    private int _w, _h, _k;

    public FiltroId Id => FiltroId.Nitido;

    public SDL_Texture* Jogo => _inter;

    /// <summary>
    /// Fator do passo 1: sem escala inteira, o maior que não passa da altura da saída, como na 0.4.3; com ela, o da área
    /// (o passo 2 fica 1:1 na vertical, e no <c>pixel</c> também na horizontal: o pixel sai duro).
    /// </summary>
    internal static int Fator(int alturaSaida, int alturaQuadro, RetanguloF destino, bool escalaInteira) =>
        escalaInteira
            ? Math.Max(1, (int)destino.Altura / Math.Max(1, alturaQuadro))
            : Math.Max(1, alturaSaida / Math.Max(1, alturaQuadro));

    public void Preparar(SDL_Renderer* renderer, SDL_Texture* quadro, int larguraQuadro, int alturaQuadro, RetanguloF destino, bool escalaInteira)
    {
        int ws, hs;
        SDL_GetRenderOutputSize(renderer, &ws, &hs);
        var k = Fator(hs, alturaQuadro, destino, escalaInteira);
        if (_inter == null || k != _k || larguraQuadro != _w || alturaQuadro != _h)
        {
            if (_inter != null)
            {
                SDL_DestroyTexture(_inter);
            }
            _inter = SDL_CreateTexture(renderer, SDL_PixelFormat.SDL_PIXELFORMAT_XRGB8888, SDL_TextureAccess.SDL_TEXTUREACCESS_TARGET, larguraQuadro * k, alturaQuadro * k);
            if (_inter == null)
            {
                throw new FalhaMidiaException("SDL_CreateTexture (intermediária): " + SDL_GetError());
            }
            SDL_SetTextureScaleMode(_inter, SDL_ScaleMode.SDL_SCALEMODE_LINEAR);
            (_w, _h, _k) = (larguraQuadro, alturaQuadro, k);
            Log.Info($"Escala: {k}x inteira ({larguraQuadro * k}x{alturaQuadro * k}) + linear até {destino.Largura:0.#}x{destino.Altura:0.#}");
        }
        var alvo = SDL_GetRenderTarget(renderer);
        SDL_SetRenderTarget(renderer, _inter);
        SDL_RenderTexture(renderer, quadro, null, null);
        SDL_SetRenderTarget(renderer, alvo);
    }

    public void Desenhar(SDL_Renderer* renderer, RetanguloF destino)
    {
        if (_inter == null)
        {
            return;
        }
        var d = new SDL_FRect { x = destino.X, y = destino.Y, w = destino.Largura, h = destino.Altura };
        SDL_RenderTexture(renderer, _inter, null, &d);
    }

    public void Dispose()
    {
        if (_inter != null)
        {
            SDL_DestroyTexture(_inter);
            _inter = null;
        }
    }
}

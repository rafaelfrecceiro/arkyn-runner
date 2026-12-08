// SPDX-License-Identifier: GPL-2.0-or-later
using SDL;

namespace Arkyn.Runner.Video;

/// <summary>
/// O que o <see cref="VideoSdl"/> desenha por cima do jogo, depois do quadro e antes do present (os indicadores no
/// jogo da T-033, em <c>Hud/</c>).
/// </summary>
internal unsafe interface ISobreposicao
{
    /// <param name="largura">Largura da saída em pixels (<c>SDL_GetRenderOutputSize</c>).</param>
    /// <param name="altura">Altura da saída em pixels.</param>
    /// <param name="jogo">A textura do jogo já na escala inteira (nulo antes do primeiro quadro), para o vidro desfocar o que está atrás.</param>
    /// <param name="destinoJogo">Onde essa textura foi desenhada na saída.</param>
    void Desenhar(SDL_Renderer* renderer, int largura, int altura, SDL_Texture* jogo, SDL_FRect destinoJogo);
}

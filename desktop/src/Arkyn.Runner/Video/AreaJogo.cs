// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Contrato.Ponte;

namespace Arkyn.Runner.Video;

/// <summary>Um retângulo em px da saída, em ponto flutuante (o destino do quadro antes de arredondar para a <see cref="Area"/>).</summary>
internal readonly record struct RetanguloF(float X, float Y, float Largura, float Altura);

/// <summary>
/// (v12, T-197, ADR-020) O estágio de área do pipeline: onde o jogo fica na janela, por função pura (testável sem SDL), a
/// partir do tamanho da saída, da geometria do núcleo e do <see cref="AjustesImagem"/> do pedido ou do <c>imagem</c>.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><b>Proporção:</b> <c>nucleo</c> = o <c>aspect_ratio</c> do núcleo (sem ele, a do quadro); <c>4:3</c>; <c>pixel</c> =
/// a do quadro, pixel quadrado (SNES 256×224 = 8:7); <c>esticar</c> = a saída inteira (a escala inteira é ignorada).</item>
/// <item><b>Escala inteira:</b> a altura vira o maior múltiplo da altura do quadro que cabe (SNES a 1080p = 4×, 896 px),
/// diminuindo o fator se a largura não couber; posição em px inteiros, para o pixel não cair entre dois da tela. Em
/// <c>pixel</c>, a largura também é múltipla (o pixel sai quadrado e duro). Se nem 1× cabe (janela menor que o quadro),
/// encaixa como sem ela.</item>
/// <item>Sem escala inteira, o maior retângulo na proporção que cabe, centrado: com o padrão (<c>nucleo</c>, sem escala
/// inteira, <c>nitido</c>), exatamente o destino da 0.4.3 (<see cref="Encaixar"/>), para a tela não mudar.</item>
/// </list>
/// </remarks>
internal static class AreaJogo
{
    public static RetanguloF Calcular(int larguraSaida, int alturaSaida, int larguraQuadro, int alturaQuadro, float aspectoNucleo, AjustesImagem ajustes)
    {
        if (larguraSaida < 1 || alturaSaida < 1)
        {
            return new RetanguloF(0, 0, Math.Max(1, larguraSaida), Math.Max(1, alturaSaida));
        }
        if (ajustes.Proporcao == Proporcao.Esticar)
        {
            return new RetanguloF(0, 0, larguraSaida, alturaSaida);
        }
        if (larguraQuadro < 1 || alturaQuadro < 1)
        {
            return Encaixar(larguraSaida, alturaSaida, aspectoNucleo > 0 ? aspectoNucleo : 4f / 3);
        }
        var aspecto = ProporcaoEfetiva(larguraQuadro, alturaQuadro, aspectoNucleo, ajustes.Proporcao);
        if (!ajustes.EscalaInteira)
        {
            return Encaixar(larguraSaida, alturaSaida, aspecto);
        }
        for (var k = alturaSaida / alturaQuadro; k >= 1; k--)
        {
            var h = alturaQuadro * k;
            var w = ajustes.Proporcao == Proporcao.Pixel ? larguraQuadro * k : (int)MathF.Round(h * aspecto);
            if (w <= larguraSaida)
            {
                return new RetanguloF((larguraSaida - w) / 2, (alturaSaida - h) / 2, w, h);
            }
        }
        return Encaixar(larguraSaida, alturaSaida, aspecto);
    }

    public static float ProporcaoEfetiva(int larguraQuadro, int alturaQuadro, float aspectoNucleo, Proporcao proporcao)
    {
        var aspectoQuadro = (float)larguraQuadro / alturaQuadro;
        return proporcao switch
        {
            Proporcao.QuatroPorTres => 4f / 3,
            Proporcao.Pixel => aspectoQuadro,
            _ => aspectoNucleo > 0 ? aspectoNucleo : aspectoQuadro,
        };
    }

    /// <summary>Maior retângulo com a proporção pedida que cabe na saída, centrado (o destino da 0.4.3).</summary>
    public static RetanguloF Encaixar(int w, int h, float aspecto)
    {
        float dh = h, dw = h * aspecto;
        if (dw > w)
        {
            dw = w;
            dh = w / aspecto;
        }
        return new RetanguloF((w - dw) / 2, (h - dh) / 2, dw, dh);
    }

    /// <summary>O retângulo arredondado para px inteiros, com largura e altura ≥ 1 (o <c>area</c> do contrato).</summary>
    public static Area ParaArea(RetanguloF r)
    {
        var x = (int)MathF.Round(r.X);
        var y = (int)MathF.Round(r.Y);
        return new Area(x, y, Math.Max(1, (int)MathF.Round(r.X + r.Largura) - x), Math.Max(1, (int)MathF.Round(r.Y + r.Altura) - y));
    }
}

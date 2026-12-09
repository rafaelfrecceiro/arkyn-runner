// SPDX-License-Identifier: GPL-2.0-or-later
using System.Globalization;
using SkiaSharp;

namespace Arkyn.Runner.Hud;

/// <summary>
/// (v20, T-162; V1 · Chip de vidro, DU-37c) Medidas do indicador do acelerar em px de uma tela de 1080
/// (<c>design/indicador-acelerar/especificacao.md</c> §2): caixa em (44, 56), altura 48, raio 24, respiro 12 à esquerda e
/// 14 à direita, 8 entre o ícone de 22 e o número em Sora 24/600; sombra <c>0 12px 32px −10px #0009</c>.
/// </summary>
internal static class MedidasChip
{
    public const float X = 44;
    public const float Topo = 56;
    public const float Altura = 48;
    public const float RespiroEsquerda = 12;
    public const float RespiroDireita = 14;
    public const float Vao = 8;
    public const float Icone = 22;
    public const float Numero = 24;
    public const float SombraY = 12;
    public const float SombraSigma = 16;
    public const float SombraEncolhe = 10;
}

/// <summary>
/// Desenha o chip do acelerar com SkiaSharp (vidro forte, filete, sombra pequena, ▶▶ em aurora a 135° e "N×" em
/// <c>texto</c>), em BGRA pré-multiplicado na resolução da tela (k = altura ÷ 1080), num buffer reaproveitado: o resultado
/// vale até a próxima chamada. A opacidade não é daqui: o HUD compõe a textura com o alpha mod (o desenho é sempre o
/// aceso). O desfoque atrás do vidro também não: é o <see cref="FundoVidro"/>, na GPU.
/// </summary>
internal sealed class IndicadorAcelerarSkia : IDisposable
{
    private readonly SKTypeface _sora = FonteSora.Carregar(600);
    private SKBitmap? _bitmap;

    /// <summary>O texto do número: "2×" (sinal de multiplicação U+00D7, como a cola "Acelerar 2×").</summary>
    public static string Texto(int velocidade) => velocidade.ToString(CultureInfo.InvariantCulture) + "×";

    /// <summary>Largura da caixa (sem a sombra), em px da saída, arredondada para o pixel.</summary>
    public int Largura(int velocidade, int alturaSaida)
    {
        var k = alturaSaida / (float)EstadoHud.AlturaProjeto;
        using var fonte = Fonte(MedidasChip.Numero * k);
        return (int)Math.Round(((MedidasChip.RespiroEsquerda + MedidasChip.Icone + MedidasChip.Vao + MedidasChip.RespiroDireita) * k) + LarguraNumero(velocidade, fonte));
    }

    public ImagemPilula Desenhar(int velocidade, int alturaSaida)
    {
        if (velocidade <= 0 || alturaSaida <= 0)
        {
            return ImagemPilula.Vazia;
        }
        var k = alturaSaida / (float)EstadoHud.AlturaProjeto;
        using var fonte = Fonte(MedidasChip.Numero * k);
        var w = Largura(velocidade, alturaSaida);
        var h = (int)Math.Round(MedidasChip.Altura * k);

        // Margens para a sombra (3 sigma além do retângulo encolhido e deslocado), como na pílula.
        var alcance = 3 * MedidasChip.SombraSigma * k;
        var mx = (int)Math.Ceiling(alcance - (MedidasChip.SombraEncolhe * k)) + 2;
        var mt = Math.Max(1, (int)Math.Ceiling(alcance - ((MedidasChip.SombraEncolhe + MedidasChip.SombraY) * k)) + 2);
        var mb = (int)Math.Ceiling(alcance + ((MedidasChip.SombraY - MedidasChip.SombraEncolhe) * k)) + 2;
        var bitmap = Bitmap(w + (2 * mx), h + mt + mb);

        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        canvas.Translate(mx, mt);
        var chip = new SKRoundRect(new SKRect(0, 0, w, h), h / 2f);
        PilulaSkia.DesenharSombra(canvas, chip, k, MedidasChip.SombraY, MedidasChip.SombraSigma, MedidasChip.SombraEncolhe);
        PilulaSkia.DesenharVidro(canvas, chip, k);

        var cy = h / 2f;
        var icone = MedidasChip.Icone * k;
        var x = MedidasChip.RespiroEsquerda * k;
        var y = cy - (icone / 2);
        // 135° no CSS sobre a caixa (quadrada) do ícone: do canto de cima à esquerda ao de baixo à direita (viewBox 24).
        using (var aurora = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(24, 24), [PilulaSkia.Aurora1, PilulaSkia.Aurora2], SKShaderTileMode.Clamp),
        })
        {
            canvas.Save();
            canvas.Translate(x, y);
            canvas.Scale(icone / 24f);
            canvas.DrawPath(PilulaSkia.IconeAvancar, aurora);
            canvas.Restore();
        }
        x += icone + (MedidasChip.Vao * k);
        using var tinta = new SKPaint { Color = PilulaSkia.CorTexto, IsAntialias = true };
        DesenharNumero(canvas, velocidade, x, PilulaSkia.Linha(fonte, cy), fonte, tinta);
        canvas.Flush();
        return new ImagemPilula(bitmap.GetPixels(), bitmap.Width, bitmap.Height, bitmap.RowBytes, mx, mt, w, h);
    }

    /// <summary>Canto da caixa na tela: (44, 56) × k, no pixel inteiro (a posição é da tela, não do quadro do jogo).</summary>
    public static (float X, float Y) Posicao(int alturaSaida)
    {
        var k = alturaSaida / (float)EstadoHud.AlturaProjeto;
        return (MathF.Round(MedidasChip.X * k), MathF.Round(MedidasChip.Topo * k));
    }

    /// <summary>
    /// Algarismos tabulares (o <c>tnum</c> da Sora no protótipo): cada algarismo numa célula fixa, centrado nela, e o "×"
    /// noutra. As células vêm das larguras que o Chromium mediu (<c>medidas.json</c>: 88,5 no "2×" e 104,7 no "12×" a
    /// 24 px, ou seja, 16,2 por algarismo e 16,3 do "×"), porque o SkiaSharp não aplica o <c>tnum</c> e as larguras
    /// proporcionais da Sora embutida ("0" com 18,1, "×" com 14,3) deixariam o "12×" 2 px mais largo e o "2×" variando.
    /// </summary>
    private const float CelulaAlgarismo = 16.2f / 24;
    private const float CelulaVezes = 16.3f / 24;

    private static float LarguraNumero(int velocidade, SKFont fonte) =>
        ((velocidade.ToString(CultureInfo.InvariantCulture).Length * CelulaAlgarismo) + CelulaVezes) * fonte.Size;

    private static void DesenharNumero(SKCanvas canvas, int velocidade, float x, float linha, SKFont fonte, SKPaint tinta)
    {
        foreach (var c in velocidade.ToString(CultureInfo.InvariantCulture) + "×")
        {
            var s = c.ToString();
            var celula = (c == '×' ? CelulaVezes : CelulaAlgarismo) * fonte.Size;
            canvas.DrawText(s, x + ((celula - fonte.MeasureText(s)) / 2), linha, SKTextAlign.Left, fonte, tinta);
            x += celula;
        }
    }

    private SKFont Fonte(float tamanho) => new(_sora, tamanho)
    {
        Edging = SKFontEdging.Antialias,
        Subpixel = true,
        Hinting = SKFontHinting.Slight,
    };

    private SKBitmap Bitmap(int largura, int altura)
    {
        if (_bitmap is null || _bitmap.Width != largura || _bitmap.Height != altura)
        {
            _bitmap?.Dispose();
            _bitmap = new SKBitmap(new SKImageInfo(largura, altura, SKColorType.Bgra8888, SKAlphaType.Premul));
        }
        return _bitmap;
    }

    public void Dispose()
    {
        _bitmap?.Dispose();
        _sora.Dispose();
    }
}

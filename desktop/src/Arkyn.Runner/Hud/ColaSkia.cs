// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Contrato.Ponte;
using SkiaSharp;
using EntradaAtalho = Arkyn.Core.Contrato.Ponte.Entrada;

namespace Arkyn.Runner.Hud;

/// <summary>
/// Desenha a cola de atalhos (R-01 = V-30, T-104) com SkiaSharp, pela especificação da T-103: o vidro da pílula
/// (vidro forte, filete e sombra só por fora, <see cref="PilulaSkia.DesenharSombra"/>), os glifos desenhados a partir
/// das formas e dos caminhos SVG (nítidos em qualquer escala; a tecla é sempre desenhada), o "+" em texto fraco, os
/// rótulos em Sora 24/600 e os divisores. Sai em BGRA pré-multiplicado num buffer reaproveitado, como a pílula; o
/// desfoque do jogo atrás é do <see cref="FundoVidro"/>.
/// </summary>
internal sealed class ColaSkia : IDisposable
{
    private static readonly SKColor CorTexto = new(0xF4, 0xF7, 0xFB);
    private static readonly SKColor CorFraco = new(0x8E, 0x9A, 0xB2);
    private static readonly SKColor CorDivisor = new(0xFF, 0xFF, 0xFF, 0x24);

    // Caminhos da especificação (viewBox 24; a cruz centrada em 0,0).
    private static readonly SKPath ViewTras = SKPath.ParseSvgPathData("M10.5 4h8a2 2 0 0 1 2 2v5.5a2 2 0 0 1-2 2h-3V12a2 2 0 0 0-2-2H8.5V6a2 2 0 0 1 2-2z");
    private static readonly SKPath ViewFrente = SKPath.ParseSvgPathData("M5.5 10h8a2 2 0 0 1 2 2v5.5a2 2 0 0 1-2 2h-8a2 2 0 0 1-2-2V12a2 2 0 0 1 2-2z");
    private static readonly SKPath Menu = SKPath.ParseSvgPathData("M5 7h14M5 12h14M5 17h14");
    private static readonly SKPath Cruz = SKPath.ParseSvgPathData("M-5 -12a2 2 0 0 1 2-2h6a2 2 0 0 1 2 2V-5H12a2 2 0 0 1 2 2v6a2 2 0 0 1-2 2H5V12a2 2 0 0 1-2 2h-6a2 2 0 0 1-2-2V5H-12a2 2 0 0 1-2-2v-6a2 2 0 0 1 2-2H-5z");

    private static readonly Dictionary<string, SKPath> Bracos = new(StringComparer.Ordinal)
    {
        ["DPUP"] = SKPath.ParseSvgPathData("M-5 -12a2 2 0 0 1 2-2h6a2 2 0 0 1 2 2V-4h-10z"),
        ["DPDOWN"] = SKPath.ParseSvgPathData("M-5 4h10V12a2 2 0 0 1-2 2h-6a2 2 0 0 1-2-2z"),
        ["DPLEFT"] = SKPath.ParseSvgPathData("M-12 -5H-4v10H-12a2 2 0 0 1-2-2v-6a2 2 0 0 1 2-2z"),
        ["DPRIGHT"] = SKPath.ParseSvgPathData("M4 -5H12a2 2 0 0 1 2 2v6a2 2 0 0 1-2 2H4z"),
    };

    private readonly SKTypeface _sora600 = FonteSora.Carregar(600);
    private readonly SKTypeface _sora700 = FonteSora.Carregar(700);
    private SKBitmap? _bitmap;

    /// <summary>Medida do texto na Sora, para a <see cref="RegrasCola.Montar"/>.</summary>
    public float Medir(string texto, float tamanho, int peso)
    {
        using var fonte = Fonte(peso, tamanho);
        return fonte.MeasureText(texto);
    }

    /// <summary>Desenha a montagem na escala <paramref name="k"/> (a mesma da montagem). Montagem vazia = imagem vazia.</summary>
    public ImagemPilula Desenhar(MontagemCola m, float k)
    {
        if (m.EhVazia || m.Largura <= 0 || m.Altura <= 0)
        {
            return ImagemPilula.Vazia;
        }
        int w = m.Largura, h = m.Altura;
        var alcance = 3 * MedidasPilula.SombraSigma * k;
        var mx = (int)Math.Ceiling(alcance - (MedidasPilula.SombraEncolhe * k)) + 2;
        var mt = (int)Math.Ceiling(alcance - ((MedidasPilula.SombraEncolhe + MedidasPilula.SombraY) * k)) + 2;
        var mb = (int)Math.Ceiling(alcance + ((MedidasPilula.SombraY - MedidasPilula.SombraEncolhe) * k)) + 2;
        var bitmap = Bitmap(w + (2 * mx), h + mt + mb);

        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        canvas.Translate(mx, mt);
        var caixa = new SKRoundRect(new SKRect(0, 0, w, h), h / 2f);
        PilulaSkia.DesenharSombra(canvas, caixa, k);
        PilulaSkia.DesenharVidro(canvas, caixa, k);

        using var tinta = new SKPaint { Color = CorTexto, IsAntialias = true };
        using var fonteRotulo = Fonte(MedidasCola.PesoRotulo, MedidasCola.Rotulo * k);
        foreach (var p in m.Pecas)
        {
            switch (p.Tipo)
            {
                case TipoPecaCola.Glifo when p.Entrada is { } e:
                    DesenharGlifo(canvas, e, p.X, p.Y, p.Largura, p.Altura, k);
                    break;
                case TipoPecaCola.Mais:
                    DesenharMais(canvas, p.X + (p.Largura / 2), p.Y + (p.Altura / 2), k);
                    break;
                case TipoPecaCola.Rotulo when p.Texto is { } texto:
                    canvas.DrawText(texto, p.X, MedidasCola.Base(h / 2f, MedidasCola.Rotulo * k), SKTextAlign.Left, fonteRotulo, tinta);
                    break;
                case TipoPecaCola.Divisor:
                    using (var divisor = new SKPaint { Color = CorDivisor })
                    {
                        canvas.DrawRect(new SKRect(p.X, p.Y, p.X + p.Largura, p.Y + p.Altura), divisor);
                    }
                    break;
            }
        }
        canvas.Flush();
        return new ImagemPilula(bitmap.GetPixels(), bitmap.Width, bitmap.Height, bitmap.RowBytes, mx, mt, w, h);
    }

    /// <summary>
    /// (T-134) O "+" entre os glifos de um combo, centrado em (<paramref name="cx"/>, <paramref name="cy"/>): Sora 24/600
    /// em texto fraco, como na cola.
    /// </summary>
    internal void DesenharMais(SKCanvas c, float cx, float cy, float k) =>
        Letra(c, "+", cx, cy, MedidasCola.PesoMais, MedidasCola.Letra * k, CorFraco);

    /// <summary>Um glifo (48 × k de altura, largura de <see cref="RegrasCola.LarguraGlifo"/>) com o canto em (x, y). Também o da pílula do desfazer (T-134).</summary>
    internal void DesenharGlifo(SKCanvas c, EntradaAtalho e, float x, float y, float w, float h, float k)
    {
        c.Save();
        c.Translate(x, y);
        var letra = MedidasCola.Letra * k;
        if (e.Tipo == TipoEntrada.Tecla)
        {
            // Tecla: caixa de raio 10, corpo 20% → 12%, faixa de base de 4 px preta 42% recortada pela caixa.
            var raio = 10 * k;
            Corpo(c, w, h, raio, raio, 0.20f, 0.12f, k);
            var baseH = MedidasCola.TeclaBase * k;
            using (var preta = new SKPaint { Color = new SKColor(0, 0, 0, 107), IsAntialias = true })
            {
                c.Save();
                c.ClipRoundRect(Caixa(0, 0, w, h, raio, raio), antialias: true);
                c.DrawRect(new SKRect(0, h - baseH, w, h), preta);
                c.Restore();
            }
            Letra(c, EntradaAtalho.RotuloTecla(e.Codigo), w / 2, ((h - baseH) / 2) + k, MedidasCola.PesoTecla, letra, CorTexto);
        }
        else if (e.Tipo == TipoEntrada.Paddle)
        {
            Corpo(c, w, h, 12 * k, 12 * k, 0.13f, 0.09f, k);
            using var aro = new SKPaint { Color = new SKColor(0xFF, 0xFF, 0xFF, 89), IsAntialias = true, IsStroke = true, StrokeWidth = 2 * k };
            c.DrawRoundRect(Caixa(4 * k, 4 * k, w - (8 * k), h - (8 * k), 8 * k, 8 * k), aro);
            Letra(c, e.Codigo, w / 2, h / 2, MedidasCola.PesoLetra, letra, CorTexto);
        }
        else
        {
            DesenharBotao(c, e.Codigo, w, h, k, letra);
        }
        c.Restore();
    }

    private void DesenharBotao(SKCanvas c, string codigo, float w, float h, float k, float letra)
    {
        switch (codigo)
        {
            case "LEFTSHOULDER" or "RIGHTSHOULDER":
                Corpo(c, w, h, 20 * k, 12 * k, 0.24f, 0.13f, k);
                Letra(c, codigo == "LEFTSHOULDER" ? "LB" : "RB", w / 2, h / 2, MedidasCola.PesoLetra, letra, CorTexto);
                return;
            case "LEFTTRIGGER" or "RIGHTTRIGGER":
                Corpo(c, w, h, 24 * k, 10 * k, 0.24f, 0.13f, k);
                // Centro óptico 1 px abaixo: o topo é meia-lua, o peso visual fica embaixo.
                Letra(c, codigo == "LEFTTRIGGER" ? "LT" : "RT", w / 2, (h / 2) + k, MedidasCola.PesoLetra, letra, CorTexto);
                return;
        }
        // Os demais: círculo de 48.
        Corpo(c, w, h, h / 2, h / 2, 0.24f, 0.13f, k);
        var icone = MedidasCola.Icone * k;
        switch (codigo)
        {
            case "BACK":
                Icone(c, w, h, icone, 2, SKStrokeCap.Butt, ViewTras, ViewFrente);
                break;
            case "START":
                Icone(c, w, h, icone, 2.4f, SKStrokeCap.Round, Menu);
                break;
            case "LEFTSTICK" or "RIGHTSTICK":
                using (var aro = new SKPaint { Color = new SKColor(0xFF, 0xFF, 0xFF, 66), IsAntialias = true, IsStroke = true, StrokeWidth = 3 * k })
                {
                    c.DrawCircle(w / 2, h / 2, 20.5f * k, aro);
                }
                Letra(c, codigo == "LEFTSTICK" ? "L3" : "R3", w / 2, h / 2, MedidasCola.PesoLetra, MedidasCola.LetraAnalogico * k, CorTexto);
                break;
            case "DPUP" or "DPDOWN" or "DPLEFT" or "DPRIGHT":
                c.Save();
                c.Translate(w / 2, h / 2);
                c.Scale(k);
                using (var fundo = new SKPaint { Color = new SKColor(0xFF, 0xFF, 0xFF, 56), IsAntialias = true })
                using (var braco = new SKPaint { Color = CorTexto, IsAntialias = true })
                {
                    c.DrawPath(Cruz, fundo);
                    c.DrawPath(Bracos[codigo], braco);
                }
                c.Restore();
                break;
            default:
                Letra(c, codigo, w / 2, h / 2, MedidasCola.PesoLetra, letra, CorTexto); // A, B, X, Y e qualquer outro
                break;
        }
    }

    /// <summary>Ícone de traço (viewBox 24) numa caixa de 26 × k centrada no glifo.</summary>
    private static void Icone(SKCanvas c, float w, float h, float tamanho, float traco, SKStrokeCap ponta, params SKPath[] caminhos)
    {
        c.Save();
        c.Translate((w - tamanho) / 2, (h - tamanho) / 2);
        c.Scale(tamanho / 24f);
        using var tinta = new SKPaint
        {
            Color = CorTexto,
            IsAntialias = true,
            IsStroke = true,
            StrokeWidth = traco,
            StrokeCap = ponta,
            StrokeJoin = SKStrokeJoin.Round,
        };
        foreach (var caminho in caminhos)
        {
            c.DrawPath(caminho, tinta);
        }
        c.Restore();
    }

    /// <summary>
    /// Acabamento comum: corpo em gradiente vertical branco (<paramref name="topo"/> → <paramref name="base"/>) e filete
    /// de 1 px por dentro, também vertical (34% no topo, 8% no meio, 6% na base): a luz vem de cima.
    /// </summary>
    private static void Corpo(SKCanvas c, float w, float h, float rt, float rb, float topo, float @base, float k)
    {
        using var corpo = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, h), [Branco(topo), Branco(@base)], SKShaderTileMode.Clamp),
        };
        c.DrawRoundRect(Caixa(0, 0, w, h, rt, rb), corpo);
        var espessura = Math.Max(1f, MathF.Round(k));
        var meio = espessura / 2;
        using var filete = new SKPaint
        {
            IsAntialias = true,
            IsStroke = true,
            StrokeWidth = espessura,
            Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, h), [Branco(0.34f), Branco(0.08f), Branco(0.06f)], [0, 0.5f, 1], SKShaderTileMode.Clamp),
        };
        c.DrawRoundRect(Caixa(meio, meio, w - espessura, h - espessura, Math.Max(0, rt - meio), Math.Max(0, rb - meio)), filete);
    }

    private static SKColor Branco(float alfa) => new(0xFF, 0xFF, 0xFF, (byte)Math.Round(alfa * 255));

    /// <summary>Retângulo com raios <paramref name="rt"/> em cima e <paramref name="rb"/> embaixo.</summary>
    private static SKRoundRect Caixa(float x, float y, float w, float h, float rt, float rb)
    {
        var r = new SKRoundRect();
        var a = new SKPoint(rt, rt);
        var b = new SKPoint(rb, rb);
        r.SetRectRadii(new SKRect(x, y, x + w, y + h), [a, a, b, b]); // sup. esq., sup. dir., inf. dir., inf. esq.
        return r;
    }

    private void Letra(SKCanvas c, string texto, float cx, float cy, int peso, float tamanho, SKColor cor)
    {
        using var fonte = Fonte(peso, tamanho);
        using var tinta = new SKPaint { Color = cor, IsAntialias = true };
        c.DrawText(texto, cx, MedidasCola.Base(cy, tamanho), SKTextAlign.Center, fonte, tinta);
    }

    private SKFont Fonte(int peso, float tamanho) => new(peso >= 700 ? _sora700 : _sora600, tamanho)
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
        _sora600.Dispose();
        _sora700.Dispose();
    }
}

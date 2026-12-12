// SPDX-License-Identifier: GPL-2.0-or-later
using System.Globalization;
using SkiaSharp;

namespace Arkyn.Runner.Hud;

/// <summary>
/// Desenha a pílula dos indicadores no jogo com SkiaSharp (T-033), fiel ao protótipo aprovado (app.css: <c>.ind</c>,
/// <c>.vidro</c>, <c>.barra</c>; tokens do design.md): vidro forte <c>#0E1422B8</c> com filete <c>#FFFFFF24</c>, sombra
/// <c>0 30px 80px -20px #0009</c> (só por fora, como no CSS), Sora 600, ícones do protótipo e o gradiente aurora.
/// O desenho sai em BGRA pré-multiplicado, na resolução da tela, num buffer reaproveitado (sem lixo no laço): o
/// resultado vale até a próxima chamada. O desfoque do jogo atrás do vidro (<c>backdrop-filter</c>) não é daqui: é
/// composição na GPU a cada quadro (<see cref="FundoVidro"/>), por baixo desta textura.
/// </summary>
internal sealed class PilulaSkia : IDisposable
{
    // Tokens do design.md em #RRGGBBAA (o SKColor.Parse lê #AARRGGBB: por isso os componentes à mão).
    internal static readonly SKColor CorTexto = new(0xF4, 0xF7, 0xFB);
    private static readonly SKColor CorVidroForte = new(0x0E, 0x14, 0x22, 0xB8);
    private static readonly SKColor CorVidroBorda = new(0xFF, 0xFF, 0xFF, 0x24);
    private static readonly SKColor CorVidro = new(0xFF, 0xFF, 0xFF, 0x14);
    private static readonly SKColor CorSombra = new(0x00, 0x00, 0x00, 0x99);
    internal static readonly SKColor Aurora1 = new(0x7F, 0xE0, 0xFF);
    internal static readonly SKColor Aurora2 = new(0xA9, 0x8B, 0xFF);
    private static readonly SKColor CorErro = new(0xFF, 0x6B, 0x7A); // (T-102) ícone das falhas
    private static readonly SKColor CorAlerta = new(0xFF, 0xC8, 0x57); // (T-102) ícone dos avisos
    private static readonly SKColor CorTextoSuave = new(0xC8, 0xD1, 0xE0); // (T-134) .dica
    private static readonly SKColor CorSucesso = new(0x5B, 0xE3, 0xA6); // (T-134) o visto do "pode soltar"
    private static readonly SKColor CorAnelMarca = new(0x0E, 0x14, 0x22); // (T-134) box-shadow 0 0 0 3px da marca

    /// <summary>(T-134) O visto (<c>IC.ok</c> de falhas.js): traço de 2,4 com pontas redondas, viewBox 24.</summary>
    private static readonly SKPath IconeOk = SKPath.ParseSvgPathData("M5 12.5l4.5 4.5L19 7");

    /// <summary>Ícones do protótipo (app.js, <c>IC.rewind</c> e <c>IC.ff</c>), em viewBox 24×24.</summary>
    private static readonly SKPath IconeVoltar = SKPath.ParseSvgPathData("M11.5 6v12L3 12zM21 6v12l-8.5-6z");
    internal static readonly SKPath IconeAvancar = SKPath.ParseSvgPathData("M12.5 6v12L21 12zM3 6v12l8.5-6z");

    /// <summary>
    /// (v7, T-096) Ícones das pílulas de aviso, em viewBox 24×24, no mesmo traço cheio dos de cima: disquete (salvo),
    /// seta para baixo na bandeja (carregado), três linhas (slot), câmera (captura), seta circular (reiniciado) e
    /// triângulo de alerta (problema: em <c>erro</c> nas falhas e em <c>alerta</c> nos avisos, T-102).
    /// </summary>
    private static readonly SKPath Triangulo = Caminho("M12 2 1 21h22zM11 9h2v6h-2zM11 16.5h2v2h-2z", evenOdd: true);

    private static readonly Dictionary<IconeAviso, SKPath> IconesAviso = new()
    {
        [IconeAviso.Salvo] = Caminho("M5 3h11l3 3v15H5zM8 5v4h7V5zM12 12.5a2.5 2.5 0 1 0 0 5 2.5 2.5 0 0 0 0-5z", evenOdd: true),
        [IconeAviso.Carregado] = Caminho("M10 3h4v7h4l-6 6-6-6h4zM4 18h16v3H4z"),
        [IconeAviso.Slot] = Caminho("M4 5h16v3H4zM4 10.5h16v3H4zM4 16h16v3H4z"),
        [IconeAviso.Captura] = Caminho("M9 3 7.5 5H4a2 2 0 0 0-2 2v11a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2V7a2 2 0 0 0-2-2h-3.5L15 3zM12 8.5a4 4 0 1 1 0 8 4 4 0 0 1 0-8z", evenOdd: true),
        [IconeAviso.Reiniciado] = Caminho("M12 4V1L7 5.5 12 10V7a5.5 5.5 0 1 1-5.5 5.5H3.5A8.5 8.5 0 1 0 12 4z"),
        [IconeAviso.Falha] = Triangulo,
        [IconeAviso.Alerta] = Triangulo,
        [IconeAviso.Conquista] = Caminho("M7 3h10v2h4v3c0 3-2 5-5 5h-.5a5.2 5.2 0 0 1-2.5 2v4h4v2H7v-2h4v-4a5.2 5.2 0 0 1-2.5-2H8c-3 0-5-2-5-5V5h4zm0 4H5v1c0 1.6 1 2.8 2.5 3A7 7 0 0 1 7 9zm10 0v2a7 7 0 0 1-.5 2C18 10.8 19 9.6 19 8V7z", evenOdd: true),
    };

    public const string TextoVoltando = "Rebobinando"; // T-136 (U-12): "Voltar" fica só para o B

    /// <summary>(T-134, 3A) A dica do desfazer: "Segure [combo] para desfazer".</summary>
    public const string TextoSegure = "Segure";
    public const string TextoParaDesfazer = "para desfazer";

    /// <summary>(T-134, 3A-solte) Voltou ao momento de antes do carregar.</summary>
    public const string TextoAntesDeCarregar = "Antes de carregar";
    public const string TextoPodeSoltar = "pode soltar";

    private readonly SKTypeface _sora;
    private SKBitmap? _bitmap;
    private SKBitmap? _bitmapIcone; // (T-201) o ícone à parte, para o pulso das falhas
    private (string Arquivo, DateTime Gravado, SKImage? Imagem) _miniatura; // (T-201) a última miniatura lida
    private ColaSkia? _glifos; // (T-134) os glifos da cola, para o combo do rebobinar

    public PilulaSkia()
    {
        // Sora é variável (wght 100–800); o protótipo usa 600 em toda a pílula.
        _sora = FonteSora.Carregar(600);
    }

    /// <summary>Peso efetivo da fonte (o teste confere que a variação 600 pegou).</summary>
    public float Peso => _sora.VariationDesignPosition is { Length: > 0 } p ? p[0].Value : 0;

    /// <summary>
    /// (T-201) Onde fica o centro do ícone na última imagem desenhada (px da imagem, com a margem da sombra): o pulso
    /// compõe o ícone à parte (<see cref="DesenharIcone"/>) em volta desse ponto.
    /// </summary>
    public (float X, float Y) CentroIcone { get; private set; }

    /// <summary>(T-201) A última imagem saiu com a miniatura do slot no lugar do ícone.</summary>
    public bool ComMiniatura { get; private set; }

    /// <summary>
    /// Desenha a pílula do estado. <see cref="ImagemPilula.Pixels"/> aponta para o buffer interno (vale até a próxima
    /// chamada). Estado <see cref="Indicador.Nenhum"/> = imagem vazia. (T-201) <paramref name="semIcone"/> deixa o lugar
    /// do ícone vazio (o pulso o desenha por cima); com <see cref="EstadoHud.Miniatura"/> legível, a miniatura do slot
    /// (60 × 44, raio 12, com 20 de respiro à esquerda) fica no lugar do ícone.
    /// </summary>
    public ImagemPilula Desenhar(EstadoHud e, bool semIcone = false)
    {
        if (e.Indicador == Indicador.Nenhum || e.AlturaSaida <= 0)
        {
            return ImagemPilula.Vazia;
        }
        var k = (float)e.Escala;
        using var fonte = Fonte(MedidasPilula.Texto * k);
        using var fonteNumero = Fonte(MedidasPilula.Numero * k);
        var icone = MedidasPilula.Icone * k;
        var vao = MedidasPilula.Vao * k;

        // Larguras do conteúdo (flex com gap de 18 px).
        float conteudo;
        string texto, numero = "";
        float larguraTexto, larguraNumero = 0, celula = 0;
        if (e.Indicador == Indicador.Voltando)
        {
            texto = TextoVoltando;
            larguraTexto = fonte.MeasureText(texto);
            numero = e.Segundos.ToString(CultureInfo.InvariantCulture);
            // Campo com lugar para 2 algarismos do mais largo: a pílula não muda de largura nem treme enquanto conta
            // de 30 a 0 (o texto encosta à direita do campo).
            celula = MaiorAlgarismo(fonteNumero);
            larguraNumero = (Math.Max(2, numero.Length) * celula) + fonteNumero.MeasureText(" s");
            conteudo = icone + vao + larguraTexto + vao + (MedidasPilula.LarguraBarra * k) + vao + larguraNumero;
        }
        else if (e.Indicador == Indicador.PodeSoltar)
        {
            texto = TextoAntesDeCarregar;
            larguraTexto = fonte.MeasureText(texto);
            conteudo = icone + vao + larguraTexto;
        }
        else
        {
            // (v7) Aviso: ícone e texto, sem barra nem número ("Salvo no slot 3"). (T-201) Com a miniatura, ela no
            // lugar do ícone.
            texto = e.Texto ?? "";
            larguraTexto = fonte.MeasureText(texto);
            conteudo = icone + vao + larguraTexto;
        }
        var miniatura = e.Indicador == Indicador.Aviso && e.Miniatura is { } arq ? Miniatura(arq) : null;
        ComMiniatura = miniatura is not null;
        if (miniatura is not null)
        {
            conteudo += (MedidasPilula.MiniaturaLargura - MedidasPilula.Icone) * k;
        }

        // (T-134) A segunda parte depois do divisor: "Segure [combo] para desfazer" ou "pode soltar".
        using var fonteDica = Fonte(MedidasPilula.Dica * k);
        var espessura = Math.Max(1f, MathF.Round(k));
        var combo = e.Indicador == Indicador.Aviso && e.Combo is { Count: > 0 } c ? c : null;
        var temDica = combo is not null || e.Indicador == Indicador.PodeSoltar;
        float larguraDica = 0, larguraCombo = 0;
        if (combo is not null)
        {
            larguraCombo = LarguraCombo(combo, k);
            larguraDica = fonteDica.MeasureText(TextoSegure) + (MedidasPilula.VaoDica * k) + larguraCombo
                + (MedidasPilula.VaoDica * k) + fonteDica.MeasureText(TextoParaDesfazer);
        }
        else if (e.Indicador == Indicador.PodeSoltar)
        {
            larguraDica = fonteDica.MeasureText(TextoPodeSoltar);
        }
        if (temDica)
        {
            conteudo += vao + (2 * MedidasPilula.DivisorMargem * k) + espessura + vao + larguraDica;
        }
        var esquerda = (miniatura is null ? MedidasPilula.PaddingX : MedidasPilula.MiniaturaRespiro) * k;
        var w = (int)Math.Round(esquerda + (MedidasPilula.PaddingX * k) + conteudo);
        var h = (int)Math.Round(MedidasPilula.Altura * k);

        // Margens para a sombra (3 sigma além do retângulo encolhido e deslocado).
        var alcance = 3 * MedidasPilula.SombraSigma * k;
        var mx = (int)Math.Ceiling(alcance - (MedidasPilula.SombraEncolhe * k)) + 2;
        var mt = (int)Math.Ceiling(alcance - ((MedidasPilula.SombraEncolhe + MedidasPilula.SombraY) * k)) + 2;
        var mb = (int)Math.Ceiling(alcance + ((MedidasPilula.SombraY - MedidasPilula.SombraEncolhe) * k)) + 2;
        var bitmap = Bitmap(w + (2 * mx), h + mt + mb);

        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        canvas.Translate(mx, mt);
        var pilula = new SKRoundRect(new SKRect(0, 0, w, h), h / 2f);
        DesenharSombra(canvas, pilula, k);
        DesenharVidro(canvas, pilula, k);

        var x = esquerda;
        var cy = h / 2f;
        CentroIcone = (mx + x + (icone / 2), mt + cy);
        using var tinta = new SKPaint { Color = CorTexto, IsAntialias = true };
        var desenho = e.Indicador switch
        {
            Indicador.Voltando => IconeVoltar,
            Indicador.PodeSoltar => IconeOk,
            _ => IconesAviso[e.Icone],
        };
        if (miniatura is not null)
        {
            DesenharMiniatura(canvas, miniatura, x, cy, k);
            icone = MedidasPilula.MiniaturaLargura * k;
        }
        else if (semIcone)
        {
            // (T-201) o pulso compõe o ícone à parte
        }
        else if (e.Indicador == Indicador.PodeSoltar)
        {
            using var tintaOk = new SKPaint
            {
                Color = CorSucesso,
                IsAntialias = true,
                IsStroke = true,
                StrokeWidth = 2.4f,
                StrokeCap = SKStrokeCap.Round,
                StrokeJoin = SKStrokeJoin.Round,
            };
            DesenharIcone(canvas, desenho, x, cy, icone, tintaOk);
        }
        else if (e.Indicador == Indicador.Aviso && CorIcone(e.Icone) is { } cor)
        {
            using var tintaIcone = new SKPaint { Color = cor, IsAntialias = true };
            DesenharIcone(canvas, desenho, x, cy, icone, tintaIcone);
        }
        else
        {
            DesenharIcone(canvas, desenho, x, cy, icone, tinta);
        }
        x += icone + vao;
        if (e.Indicador is Indicador.Aviso or Indicador.PodeSoltar)
        {
            canvas.DrawText(texto, x, Linha(fonte, cy), SKTextAlign.Left, fonte, tinta);
            if (temDica)
            {
                x += larguraTexto + vao + (MedidasPilula.DivisorMargem * k);
                var hd = MedidasPilula.DivisorAltura * k;
                using (var divisor = new SKPaint { Color = CorVidroBorda })
                {
                    var xd = MathF.Round(x);
                    canvas.DrawRect(new SKRect(xd, MathF.Round(cy - (hd / 2)), xd + espessura, MathF.Round(cy + (hd / 2))), divisor);
                }
                x += espessura + (MedidasPilula.DivisorMargem * k) + vao;
                using var tintaDica = new SKPaint { Color = CorTextoSuave, IsAntialias = true };
                var linhaDica = Linha(fonteDica, cy);
                if (combo is null)
                {
                    canvas.DrawText(TextoPodeSoltar, x, linhaDica, SKTextAlign.Left, fonteDica, tintaDica);
                }
                else
                {
                    canvas.DrawText(TextoSegure, x, linhaDica, SKTextAlign.Left, fonteDica, tintaDica);
                    x += fonteDica.MeasureText(TextoSegure) + (MedidasPilula.VaoDica * k);
                    DesenharCombo(canvas, combo, x, cy, k);
                    x += larguraCombo + (MedidasPilula.VaoDica * k);
                    canvas.DrawText(TextoParaDesfazer, x, linhaDica, SKTextAlign.Left, fonteDica, tintaDica);
                }
            }
        }
        else
        {
            canvas.DrawText(texto, x, Linha(fonte, cy), SKTextAlign.Left, fonte, tinta);
            x += larguraTexto + vao;
            DesenharBarra(canvas, x, cy, k, e.BarraPx, e.MarcaPx, e.DuracaoBarra);
            x += (MedidasPilula.LarguraBarra * k) + vao;
            DesenharNumero(canvas, numero, x, Linha(fonteNumero, cy), larguraNumero, fonteNumero, tinta);
        }
        canvas.Flush();
        return new ImagemPilula(bitmap.GetPixels(), bitmap.Width, bitmap.Height, bitmap.RowBytes, mx, mt, w, h);
    }

    /// <summary>
    /// (T-201) Só o ícone do aviso, no tamanho do pico do pulso (30 × 1,18 × k) e com folga para a borda lisa: o HUD o
    /// compõe por cima da pílula, centrado em <see cref="CentroIcone"/>, reduzido pela escala do momento (nunca ampliado).
    /// Vale até a próxima chamada.
    /// </summary>
    public ImagemPilula DesenharIcone(EstadoHud e)
    {
        if (e.Indicador != Indicador.Aviso || e.AlturaSaida <= 0)
        {
            return ImagemPilula.Vazia;
        }
        var tamanho = (float)(MedidasPilula.Icone * MovimentoPilula.PicoPulso * e.Escala);
        var lado = (int)Math.Ceiling(tamanho) + 4;
        if (_bitmapIcone is null || _bitmapIcone.Width != lado)
        {
            _bitmapIcone?.Dispose();
            _bitmapIcone = new SKBitmap(new SKImageInfo(lado, lado, SKColorType.Bgra8888, SKAlphaType.Premul));
        }
        using var canvas = new SKCanvas(_bitmapIcone);
        canvas.Clear(SKColors.Transparent);
        using var tinta = new SKPaint { Color = CorIcone(e.Icone) ?? CorTexto, IsAntialias = true };
        DesenharIcone(canvas, IconesAviso[e.Icone], (lado - tamanho) / 2, lado / 2f, tamanho, tinta);
        canvas.Flush();
        return new ImagemPilula(_bitmapIcone.GetPixels(), lado, lado, _bitmapIcone.RowBytes, 0, 0, lado, lado);
    }

    /// <summary>
    /// (T-201) A miniatura do slot (o PNG do quadro cru), lida uma vez por arquivo gravado; nula se o arquivo não existe ou
    /// não abre (a pílula fica com o ícone).
    /// </summary>
    private SKImage? Miniatura(string arquivo)
    {
        try
        {
            var gravado = File.GetLastWriteTimeUtc(arquivo);
            if (_miniatura.Arquivo == arquivo && _miniatura.Gravado == gravado)
            {
                return _miniatura.Imagem;
            }
            _miniatura.Imagem?.Dispose();
            _miniatura = (arquivo, gravado, File.Exists(arquivo) ? SKImage.FromEncodedData(arquivo) : null);
            return _miniatura.Imagem;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// (T-201) 60 × 44 com raio 12, recortada em <c>cover</c> centrado e reduzida com filtro linear (com mipmaps: de 256 px
    /// para 60, o vizinho mais próximo serrilha), e o filete de 1 px <c>#FFFFFF24</c> por dentro.
    /// </summary>
    private static void DesenharMiniatura(SKCanvas canvas, SKImage imagem, float x, float cy, float k)
    {
        var w = MedidasPilula.MiniaturaLargura * k;
        var h = MedidasPilula.MiniaturaAltura * k;
        var destino = new SKRect(x, MathF.Round(cy - (h / 2)), x + w, MathF.Round(cy - (h / 2)) + h);
        var forma = new SKRoundRect(destino, MedidasPilula.MiniaturaRaio * k);
        var origem = Cover(imagem.Width, imagem.Height, w / h);
        canvas.Save();
        canvas.ClipRoundRect(forma, antialias: true);
        using (var pintura = new SKPaint { IsAntialias = true })
        {
            canvas.DrawImage(imagem, origem, destino, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), pintura);
        }
        canvas.Restore();
        var espessura = Math.Max(1f, MathF.Round(k));
        var r = destino;
        r.Inflate(-espessura / 2, -espessura / 2);
        using var borda = new SKPaint { Color = CorVidroBorda, IsAntialias = true, IsStroke = true, StrokeWidth = espessura };
        canvas.DrawRoundRect(new SKRoundRect(r, Math.Max(0, (MedidasPilula.MiniaturaRaio * k) - (espessura / 2))), borda);
    }

    /// <summary>(T-201) O recorte <c>cover</c> centrado: a maior caixa da imagem na proporção pedida.</summary>
    internal static SKRect Cover(int largura, int altura, float proporcao)
    {
        if (largura <= 0 || altura <= 0)
        {
            return SKRect.Empty;
        }
        if ((float)largura / altura > proporcao)
        {
            var w = altura * proporcao;
            return new SKRect((largura - w) / 2, 0, ((largura - w) / 2) + w, altura);
        }
        var h = largura / proporcao;
        return new SKRect(0, (altura - h) / 2, largura, ((altura - h) / 2) + h);
    }

    /// <summary>(T-102) Cor do ícone do aviso: falha em <c>erro</c>, alerta em <c>alerta</c>; nulo = branco como o texto.</summary>
    internal static SKColor? CorIcone(IconeAviso icone) => icone switch
    {
        IconeAviso.Falha => CorErro,
        IconeAviso.Alerta => CorAlerta,
        _ => null,
    };

    private static SKPath Caminho(string svg, bool evenOdd = false)
    {
        var caminho = SKPath.ParseSvgPathData(svg);
        if (evenOdd)
        {
            caminho.FillType = SKPathFillType.EvenOdd; // furos (o visor do disquete, a lente da câmera, o "!")
        }
        return caminho;
    }

    private SKFont Fonte(float tamanho) => new(_sora, tamanho)
    {
        Edging = SKFontEdging.Antialias, // tons de cinza: a textura é composta sobre qualquer fundo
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

    /// <summary>Linha de base que centraliza a caixa da linha na altura (como o <c>align-items: center</c>).</summary>
    internal static float Linha(SKFont fonte, float cy)
    {
        var m = fonte.Metrics;
        return cy - ((m.Ascent + m.Descent) / 2);
    }

    private static float MaiorAlgarismo(SKFont fonte)
    {
        var maior = 0f;
        for (var c = '0'; c <= '9'; c++)
        {
            maior = Math.Max(maior, fonte.MeasureText(c.ToString()));
        }
        return maior;
    }

    /// <summary>Sombra de fora: no CSS, o <c>box-shadow</c> não aparece por baixo do vidro translúcido.</summary>
    internal static void DesenharSombra(SKCanvas canvas, SKRoundRect pilula, float k) =>
        DesenharSombra(canvas, pilula, k, MedidasPilula.SombraY, MedidasPilula.SombraSigma, MedidasPilula.SombraEncolhe);

    /// <summary>(T-162) A mesma sombra com outros números (o chip do acelerar: <c>0 12px 32px −10px</c>).</summary>
    internal static void DesenharSombra(SKCanvas canvas, SKRoundRect pilula, float k, float y, float sigma, float encolhimento)
    {
        var encolhe = encolhimento * k;
        var r = pilula.Rect;
        var sombra = new SKRect(r.Left + encolhe, r.Top + encolhe, r.Right - encolhe, r.Bottom - encolhe);
        sombra.Offset(0, y * k);
        using var tinta = new SKPaint
        {
            Color = CorSombra,
            IsAntialias = true,
            MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, sigma * k),
        };
        canvas.Save();
        canvas.ClipRoundRect(pilula, SKClipOperation.Difference, antialias: true);
        canvas.DrawRoundRect(new SKRoundRect(sombra, sombra.Height / 2), tinta);
        canvas.Restore();
    }

    internal static void DesenharVidro(SKCanvas canvas, SKRoundRect pilula, float k)
    {
        using var fundo = new SKPaint { Color = CorVidroForte, IsAntialias = true };
        canvas.DrawRoundRect(pilula, fundo);
        // Filete de 1 px por dentro da borda (box-sizing: border-box); nunca mais fino que 1 pixel da tela.
        var espessura = Math.Max(1f, MathF.Round(k));
        var r = pilula.Rect;
        r.Inflate(-espessura / 2, -espessura / 2);
        using var borda = new SKPaint { Color = CorVidroBorda, IsAntialias = true, IsStroke = true, StrokeWidth = espessura };
        canvas.DrawRoundRect(new SKRoundRect(r, r.Height / 2), borda);
    }

    private static void DesenharIcone(SKCanvas canvas, SKPath icone, float x, float cy, float tamanho, SKPaint tinta)
    {
        canvas.Save();
        canvas.Translate(x, cy - (tamanho / 2));
        canvas.Scale(tamanho / 24f);
        canvas.DrawPath(icone, tinta);
        canvas.Restore();
    }

    /// <summary>
    /// <c>.barra</c> de 260×10 em vidro, com o preenchimento em aurora (90°, na largura do próprio preenchimento).
    /// (T-134) Com <paramref name="marcaPx"/> ≥ 0, a marca branca do momento de antes do carregar (<c>.trilho-rb .mk</c>).
    /// </summary>
    private static void DesenharBarra(SKCanvas canvas, float x, float cy, float k, int preenchidoPx, int marcaPx, double duracao)
    {
        var altura = MedidasPilula.AlturaBarra * k;
        var trilho = new SKRoundRect(new SKRect(x, cy - (altura / 2), x + (MedidasPilula.LarguraBarra * k), cy + (altura / 2)), altura / 2);
        using var vidro = new SKPaint { Color = CorVidro, IsAntialias = true };
        canvas.DrawRoundRect(trilho, vidro);
        if (preenchidoPx > 0)
        {
            var cheio = new SKRect(x, trilho.Rect.Top, x + preenchidoPx, trilho.Rect.Bottom);
            using var aurora = new SKPaint
            {
                IsAntialias = true,
                Shader = SKShader.CreateLinearGradient(new SKPoint(cheio.Left, 0), new SKPoint(cheio.Right, 0), [Aurora1, Aurora2], SKShaderTileMode.Clamp),
            };
            canvas.Save();
            canvas.ClipRoundRect(trilho, antialias: true); // overflow: hidden do trilho
            canvas.DrawRoundRect(new SKRoundRect(cheio, Math.Min(altura / 2, cheio.Width / 2)), aurora);
            canvas.Restore();
        }
        var distancia = duracao > 0 ? trilho.Rect.Width * 5 / duracao : 0;
        if (distancia >= 3 * k)
        {
            using var risco = new SKPaint { Color = CorTexto.WithAlpha(150), StrokeWidth = Math.Max(1, k) };
            for (var i = distancia; i < trilho.Rect.Width - 2 * k; i += distancia)
            {
                var t = MathF.Round(x + (float)i);
                canvas.DrawLine(t, cy - altura / 3, t, cy + altura / 3, risco);
            }
        }
        if (marcaPx < 0)
        {
            return;
        }
        var mx = MathF.Round(x + marcaPx);
        var mw = MedidasPilula.MarcaLargura * k;
        var mh = MedidasPilula.MarcaAltura * k;
        var marca = new SKRect(mx - (mw / 2), cy - (mh / 2), mx + (mw / 2), cy + (mh / 2));
        var anel = marca;
        anel.Inflate(MedidasPilula.MarcaAnel * k, MedidasPilula.MarcaAnel * k);
        using var fundo = new SKPaint { Color = CorAnelMarca, IsAntialias = true };
        using var branca = new SKPaint { Color = CorTexto, IsAntialias = true };
        canvas.DrawRoundRect(new SKRoundRect(anel, (2 + MedidasPilula.MarcaAnel) * k), fundo);
        canvas.DrawRoundRect(new SKRoundRect(marca, 2 * k), branca);
    }

    /// <summary>(T-134) Largura do combo: glifos de 48 × k com "+" entre eles (<c>.combo</c>, gap de 8).</summary>
    private float LarguraCombo(IReadOnlyList<Arkyn.Core.Contrato.Ponte.Entrada> combo, float k)
    {
        var glifos = _glifos ??= new ColaSkia();
        var total = 0f;
        for (var i = 0; i < combo.Count; i++)
        {
            if (i > 0)
            {
                total += (2 * MedidasCola.MaisFolga * k) + MathF.Round(glifos.Medir("+", MedidasCola.Letra * k, MedidasCola.PesoMais));
            }
            total += RegrasCola.LarguraGlifo(combo[i], glifos.Medir, k);
        }
        return total;
    }

    /// <summary>(T-134) O combo do rebobinar, com os glifos da cola (mesmo desenho), centrado na altura da pílula.</summary>
    private void DesenharCombo(SKCanvas canvas, IReadOnlyList<Arkyn.Core.Contrato.Ponte.Entrada> combo, float x, float cy, float k)
    {
        var glifos = _glifos ??= new ColaSkia();
        var h = MathF.Round(MedidasCola.Glifo * k);
        var y = MathF.Round(cy - (h / 2));
        var largMais = MathF.Round(glifos.Medir("+", MedidasCola.Letra * k, MedidasCola.PesoMais));
        for (var i = 0; i < combo.Count; i++)
        {
            if (i > 0)
            {
                x += MedidasCola.MaisFolga * k;
                glifos.DesenharMais(canvas, x + (largMais / 2), cy, k);
                x += largMais + (MedidasCola.MaisFolga * k);
            }
            x = MathF.Round(x); // glifo no pixel inteiro, como na cola
            var w = RegrasCola.LarguraGlifo(combo[i], glifos.Medir, k);
            glifos.DesenharGlifo(canvas, combo[i], x, y, w, h, k);
            x += w;
        }
    }

    /// <summary>"18 s" alinhado à direita no campo reservado (a largura de dois algarismos mais o " s").</summary>
    private static void DesenharNumero(SKCanvas canvas, string numero, float x, float linha, float campo, SKFont fonte, SKPaint tinta) =>
        canvas.DrawText(numero + " s", x + campo, linha, SKTextAlign.Right, fonte, tinta);

    public void Dispose()
    {
        _bitmap?.Dispose();
        _bitmapIcone?.Dispose();
        _miniatura.Imagem?.Dispose();
        _glifos?.Dispose();
        _sora.Dispose();
    }
}

/// <summary>
/// A pílula desenhada: BGRA pré-multiplicado (<see cref="Passo"/> bytes por linha), com a sombra em volta. A pílula
/// em si começa em (<see cref="PilulaX"/>, <see cref="PilulaY"/>) dentro da imagem.
/// </summary>
internal readonly record struct ImagemPilula(nint Pixels, int Largura, int Altura, int Passo, int PilulaX, int PilulaY, int PilulaLargura, int PilulaAltura)
{
    public static readonly ImagemPilula Vazia = default;

    public bool EhVazia => Pixels == 0;

    /// <summary>Canto da imagem na tela: pílula centralizada na largura, a 56 px (escalados) do topo.</summary>
    public (int X, int Y) Posicao(int larguraSaida, double escala) =>
        ((int)Math.Round((larguraSaida - PilulaLargura) / 2.0) - PilulaX, (int)Math.Round(MedidasPilula.Topo * escala) - PilulaY);
}

/// <summary>A Sora embutida no Runner (OFL 1.1), no peso pedido (a fonte é variável, wght 100–800).</summary>
internal static class FonteSora
{
    public static SKTypeface Carregar(float peso)
    {
        using var recurso = typeof(FonteSora).Assembly.GetManifestResourceStream("Arkyn.Runner.Hud.Sora.ttf")
            ?? throw new InvalidOperationException("Fonte Sora não embutida no Runner.");
        using var copia = new MemoryStream();
        recurso.CopyTo(copia);
        using var dados = SKData.CreateCopy(copia.GetBuffer().AsSpan(0, (int)copia.Length));
        using var variavel = SKTypeface.FromData(dados) ?? throw new InvalidOperationException("Fonte Sora ilegível.");
        return variavel.Clone([new SKFontVariationPositionCoordinate { Axis = SKFourByteTag.Parse("wght"), Value = peso }])
            ?? throw new InvalidOperationException($"A fonte Sora não aceitou o peso {peso}.");
    }
}

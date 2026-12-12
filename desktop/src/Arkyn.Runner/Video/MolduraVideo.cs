// SPDX-License-Identifier: GPL-2.0-or-later
using System.Text.Json;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Runner.Diagnostico;
using SDL;
using SkiaSharp;
using static SDL.SDL3;

namespace Arkyn.Runner.Video;

/// <summary>Uma arte de moldura do catálogo e o recorte transparente que recebe o jogo.</summary>
internal sealed unsafe class MolduraVideo(SDL_Texture* textura, JanelaMoldura janela) : IDisposable
{
    private readonly SDL_Texture* _textura = textura;
    public JanelaMoldura Janela { get; } = janela;

    public static MolduraVideo? Carregar(SDL_Renderer* renderer, string pasta, string nome)
    {
        var baseArquivo = Path.Combine(pasta, nome);
        var json = baseArquivo + ".json";
        var png = baseArquivo + ".png";
        if (!File.Exists(json) && !File.Exists(png))
        {
            return null;
        }

        try
        {
            using var arquivo = File.OpenRead(json);
            var recorte = JsonSerializer.Deserialize<JanelaMoldura>(arquivo, JsonPonte.Opcoes);
            if (!recorte.Valida)
            {
                Log.Aviso($"Moldura {nome}: janela fora da imagem.");
                return null;
            }
            using var codec = SKCodec.Create(png);
            if (codec is null || codec.EncodedFormat != SKEncodedImageFormat.Png
                || codec.Info.Width != JanelaMoldura.LarguraArte || codec.Info.Height != JanelaMoldura.AlturaArte)
            {
                Log.Aviso($"Moldura {nome}: é necessário um PNG de 1920 × 1080.");
                return null;
            }
            var info = new SKImageInfo(JanelaMoldura.LarguraArte, JanelaMoldura.AlturaArte, SKColorType.Bgra8888, SKAlphaType.Unpremul);
            using var bitmap = new SKBitmap(info);
            if (codec.GetPixels(info, bitmap.GetPixels()) != SKCodecResult.Success)
            {
                Log.Aviso($"Moldura {nome}: PNG ilegível.");
                return null;
            }
            var tex = SDL_CreateTexture(renderer, SDL_PixelFormat.SDL_PIXELFORMAT_ARGB8888,
                SDL_TextureAccess.SDL_TEXTUREACCESS_STATIC, info.Width, info.Height);
            if (tex != null)
            {
                if (SDL_UpdateTexture(tex, null, bitmap.GetPixels(), bitmap.RowBytes)
                    && SDL_SetTextureBlendMode(tex, SDL_BlendMode.SDL_BLENDMODE_BLEND)
                    && SDL_SetTextureScaleMode(tex, SDL_ScaleMode.SDL_SCALEMODE_LINEAR))
                {
                    return new MolduraVideo(tex, recorte);
                }
                SDL_DestroyTexture(tex);
            }
            Log.Aviso($"Moldura {nome}: textura indisponível ({SDL_GetError()}).");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            Log.Aviso($"Moldura {nome}: {ex.Message}");
        }
        return null;
    }

    public void Desenhar(SDL_Renderer* renderer, RetanguloF area)
    {
        var destino = new SDL_FRect { x = area.X, y = area.Y, w = area.Largura, h = area.Altura };
        SDL_RenderTexture(renderer, _textura, null, &destino);
    }

    public void Dispose() => SDL_DestroyTexture(_textura);
}

/// <summary>Recorte em pixels da arte, convertido em uma janela de pixels inteiros da saída.</summary>
internal readonly record struct JanelaMoldura(int X, int Y, int Largura, int Altura)
{
    public const int LarguraArte = 1920;
    public const int AlturaArte = 1080;

    public bool Valida => X >= 0 && Y >= 0 && Largura > 0 && Altura > 0
        && Largura <= LarguraArte - X && Altura <= AlturaArte - Y;

    public static bool TelaCompativel(int largura, int altura) => altura > 0 && (float)largura / altura >= 1.4f;
    public const float AspectoHorizontal = 4f / 3;
    public const float AspectoVertical = 3f / 4;

    // Tolera pequenas diferenças de arredondamento do aspect ratio vindo do núcleo.
    public static bool Compativel(float aspecto, float alvo) => MathF.Abs(aspecto - alvo) <= 0.02f;

    public RetanguloF AreaArte(int largura, int altura) =>
        AreaJogo.Encaixar(largura, altura, (float)LarguraArte / AlturaArte);

    public RetanguloF Encaixar(RetanguloF arte, int larguraQuadro, int alturaQuadro, float aspecto, AjustesImagem ajustes)
    {
        var escala = arte.Largura / LarguraArte;
        var x = (int)MathF.Ceiling(arte.X + X * escala);
        var y = (int)MathF.Ceiling(arte.Y + Y * escala);
        var largura = (int)MathF.Floor(arte.X + (X + Largura) * escala) - x;
        var altura = (int)MathF.Floor(arte.Y + (Y + Altura) * escala) - y;
        var jogo = AreaJogo.Calcular(largura, altura, larguraQuadro, alturaQuadro, aspecto, ajustes);
        return jogo with { X = x + jogo.X, Y = y + jogo.Y };
    }
}

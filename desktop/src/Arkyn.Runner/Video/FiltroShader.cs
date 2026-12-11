// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Runner.Diagnostico;
using SDL;
using static SDL.SDL3;

namespace Arkyn.Runner.Video;

/// <summary>
/// (T-199, ADR-020) Os filtros de shader do catálogo (CRT, CRT curvo, LCD, Suave): o preset embutido em
/// <c>filtros/&lt;id&gt;/</c> pela librashader. O passo caro roda uma vez por quadro novo do núcleo (ou área nova),
/// numa textura-alvo do tamanho da área; cada vsync só copia a textura, 1:1.
/// </summary>
internal static class CatalogoFiltros
{
    /// <summary>A pasta e o nome do preset de cada filtro (o mesmo texto do <c>FiltroId</c> no contrato).</summary>
    public static IReadOnlyDictionary<FiltroId, string> Pastas { get; } = new Dictionary<FiltroId, string>
    {
        [FiltroId.Crt] = "crt",
        [FiltroId.CrtCurvo] = "crt-curvo",
        [FiltroId.Lcd] = "lcd",
        [FiltroId.Suave] = "suave",
    };

    /// <summary><c>filtros\</c> ao lado do exe (o pacote e a saída do build).</summary>
    public static string PastaPadrao => Path.Combine(AppContext.BaseDirectory, "filtros");

    /// <summary>
    /// A DLL ao lado do exe. <c>ARKYN_LIBRASHADER</c> troca o caminho (testes: "DLL apagada" sem mexer na saída do
    /// build; e a bancada no aparelho).
    /// </summary>
    public static string DllPadrao =>
        Environment.GetEnvironmentVariable("ARKYN_LIBRASHADER") is { Length: > 0 } outra ? outra : Path.Combine(AppContext.BaseDirectory, "librashader.dll");

    public static string Preset(string pasta, FiltroId id) =>
        Pastas.TryGetValue(id, out var nome) ? Path.Combine(pasta, nome, nome + ".slangp") : throw new ArgumentException($"{id} não tem preset.", nameof(id));
}

internal unsafe interface ICadeiaFiltro : IDisposable
{
    double CargaMs { get; }
    void Aplicar(SDL_Texture* entrada, SDL_Texture* alvo, ulong quadro);
}

/// <summary>Um filtro de shader no estágio de filtro do <see cref="VideoSdl"/>.</summary>
internal sealed unsafe class FiltroShader : IFiltroVideo
{
    private readonly ICadeiaFiltro _cadeia;
    private SDL_Texture* _alvo;
    private int _wAlvo, _hAlvo;
    private ulong _quadro;

    public FiltroShader(FiltroId id, ICadeiaFiltro cadeia)
    {
        Id = id;
        _cadeia = cadeia;
    }

    public FiltroId Id { get; }

    public SDL_Texture* Jogo => _alvo;

    public double CargaMs => _cadeia.CargaMs;

    /// <summary>
    /// O preset do quadro para a textura-alvo do tamanho da área (px inteiros, como a <c>area</c> do contrato). A escala
    /// inteira já está na área (<see cref="AreaJogo"/>): o shader só desenha nela.
    /// </summary>
    public void Preparar(SDL_Renderer* renderer, SDL_Texture* quadro, int larguraQuadro, int alturaQuadro, RetanguloF destino, bool escalaInteira)
    {
        var area = AreaJogo.ParaArea(destino);
        if (_alvo == null || area.Largura != _wAlvo || area.Altura != _hAlvo)
        {
            if (_alvo != null)
            {
                SDL_DestroyTexture(_alvo);
            }
            _alvo = SDL_CreateTexture(renderer, SDL_PixelFormat.SDL_PIXELFORMAT_ARGB8888, SDL_TextureAccess.SDL_TEXTUREACCESS_TARGET, area.Largura, area.Altura);
            if (_alvo == null)
            {
                throw new FalhaLibrashaderException("SDL_CreateTexture (alvo do filtro): " + SDL_GetError());
            }
            SDL_SetTextureBlendMode(_alvo, SDL_BlendMode.SDL_BLENDMODE_NONE); // o alfa que o preset escreve não vaza
            SDL_SetTextureScaleMode(_alvo, SDL_ScaleMode.SDL_SCALEMODE_NEAREST); // a cópia é 1:1
            (_wAlvo, _hAlvo) = (area.Largura, area.Altura);
            Log.Info($"Filtro {Id}: alvo {area.Largura}x{area.Altura}");
        }
        _cadeia.Aplicar(quadro, _alvo, _quadro++);
    }

    public void Desenhar(SDL_Renderer* renderer, RetanguloF destino)
    {
        if (_alvo == null)
        {
            return;
        }
        var area = AreaJogo.ParaArea(destino);
        var d = new SDL_FRect { x = area.X, y = area.Y, w = area.Largura, h = area.Altura };
        SDL_RenderTexture(renderer, _alvo, null, &d);
    }

    public void Dispose()
    {
        _cadeia.Dispose();
        if (_alvo != null)
        {
            SDL_DestroyTexture(_alvo);
            _alvo = null;
        }
    }
}

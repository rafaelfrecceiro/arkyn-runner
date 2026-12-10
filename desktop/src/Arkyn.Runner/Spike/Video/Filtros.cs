// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Video;
using SDL;
using static SDL.SDL3;

namespace Arkyn.Runner.Spike.Video;

/// <summary>
/// (T-193, bancada) O estágio de filtro do pipeline v2 (ADR-020): o quadro do núcleo (textura de streaming na resolução
/// nativa) vira a textura-alvo do tamanho da área, uma vez por quadro novo. O vsync só copia o alvo.
/// </summary>
internal unsafe interface IFiltroBancada : IDisposable
{
    string Nome { get; }

    /// <summary>Entrada → alvo (as duas texturas da SDL). Tudo o que estava na fila da SDL sai antes.</summary>
    void Aplicar(SDL_Texture* entrada, SDL_Texture* alvo, ulong quadro);
}

/// <summary>
/// O Nítido: o caminho de hoje (<see cref="Arkyn.Runner.Video.VideoSdl"/>), inteira com nearest numa intermediária e
/// linear até a área, agora gravando na textura-alvo. Sem runtime de shader: é a reserva quando o filtro não carrega.
/// </summary>
internal sealed unsafe class FiltroNitido(SDL_Renderer* renderer) : IFiltroBancada
{
    private SDL_Texture* _inter;
    private int _wi, _hi;

    public string Nome => "nitido";

    public void Aplicar(SDL_Texture* entrada, SDL_Texture* alvo, ulong quadro)
    {
        float we, he, wa, ha;
        SDL_GetTextureSize(entrada, &we, &he);
        SDL_GetTextureSize(alvo, &wa, &ha);
        var k = Math.Max(1, (int)ha / Math.Max(1, (int)he));
        if (_inter == null || _wi != (int)we * k || _hi != (int)he * k)
        {
            if (_inter != null)
            {
                SDL_DestroyTexture(_inter);
            }
            _wi = (int)we * k;
            _hi = (int)he * k;
            _inter = SDL_CreateTexture(renderer, SDL_PixelFormat.SDL_PIXELFORMAT_XRGB8888, SDL_TextureAccess.SDL_TEXTUREACCESS_TARGET, _wi, _hi);
            SDL_SetTextureScaleMode(_inter, SDL_ScaleMode.SDL_SCALEMODE_LINEAR);
        }
        SDL_SetTextureScaleMode(entrada, SDL_ScaleMode.SDL_SCALEMODE_NEAREST);
        SDL_SetRenderTarget(renderer, _inter);
        SDL_RenderTexture(renderer, entrada, null, null);
        SDL_SetRenderTarget(renderer, alvo);
        SDL_RenderTexture(renderer, _inter, null, null);
        SDL_SetRenderTarget(renderer, null);
        SDL_FlushRenderer(renderer); // a GPU recebe os dois passos aqui (o cronômetro mede este trecho)
    }

    public void Dispose()
    {
        if (_inter != null)
        {
            SDL_DestroyTexture(_inter);
        }
    }
}

/// <summary>
/// Um preset <c>.slangp</c> pela librashader D3D11 (a <see cref="CadeiaLibrashader"/> do Runner de produção, desde a
/// T-199), gravando na textura-alvo da bancada.
/// </summary>
internal sealed unsafe class FiltroLibrashader : IFiltroBancada
{
    private readonly CadeiaLibrashader _cadeia;

    public FiltroLibrashader(SDL_Renderer* renderer, Librashader libra, string nome, string preset, IReadOnlyDictionary<string, float>? parametros)
    {
        Nome = nome;
        _cadeia = CadeiaLibrashader.Criar(renderer, libra, preset, parametros);
    }

    public string Nome { get; }

    /// <summary>Ler o preset e compilar a cadeia (com o cache de shaders da librashader, se já houver).</summary>
    public double CargaMs => _cadeia.CargaMs;

    public static nint DispositivoD3D11(SDL_Renderer* renderer)
    {
        var d = CadeiaLibrashader.DispositivoD3D11(renderer);
        return d != 0 ? d : throw new InvalidOperationException("O renderer não é D3D11 (sem SDL_PROP_RENDERER_D3D11_DEVICE_POINTER).");
    }

    public void Aplicar(SDL_Texture* entrada, SDL_Texture* alvo, ulong quadro) => _cadeia.Aplicar(entrada, alvo, quadro);

    public void Dispose()
    {
        _cadeia.Dispose();
        Log.Info($"Filtro {Nome} descartado.");
    }
}

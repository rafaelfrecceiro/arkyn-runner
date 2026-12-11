// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using SDL;
using static SDL.SDL3;

namespace Arkyn.Runner.Video;

/// <summary>
/// (T-193 → T-199, ADR-020) Um preset <c>.slangp</c> pela librashader D3D11, sobre o <c>ID3D11Device</c> do renderer
/// da SDL (<c>SDL_PROP_RENDERER_D3D11_DEVICE_POINTER</c>). Regras que a bancada provou: o <c>filter_chain_create</c>
/// invalida o preset; SRV e RTV com formato UNORM explícito (<see cref="D3D11.FormatoDaView"/>: as texturas da SDL são
/// TYPELESS); <c>SDL_FlushRenderer</c> antes de cada quadro (a SDL manda o que tinha na fila: a subida do quadro).
/// (T-199) A cadeia roda num estado de contexto próprio (<see cref="D3D11.CriarEstadoProprio"/>, trocado antes e
/// devolvido depois): a SDL guarda parte do estado do D3D11 só na criação do renderer e, sem a troca, desenhava preto
/// depois da librashader (a bancada da T-193 lia o alvo direto e não via).
/// </summary>
internal sealed unsafe class CadeiaLibrashader : ICadeiaFiltro
{
    private readonly SDL_Renderer* _renderer;
    private readonly Librashader _libra;
    private readonly nint _dispositivo;
    private nint _ctx;
    private nint _ctx1;
    private nint _estado;
    private nint _cadeia;
    private nint _srv, _rtv;
    private nint _entradaSrv, _alvoRtv; // as texturas D3D11 das views (a view segura a textura viva: o endereço não se repete)

    private CadeiaLibrashader(SDL_Renderer* renderer, Librashader libra, nint dispositivo)
    {
        _renderer = renderer;
        _libra = libra;
        _dispositivo = dispositivo;
        _ctx = D3D11.ContextoImediato(dispositivo);
        try
        {
            (_estado, _ctx1) = D3D11.CriarEstadoProprio(dispositivo, _ctx);
        }
        catch
        {
            D3D11.Liberar(ref _ctx);
            throw;
        }
    }

    /// <summary>
    /// Lê o preset e cria a cadeia (com o cache de shaders da librashader, se já houver: 20 a 130 ms; sem ele, 0,7 a
    /// 1,1 s). Renderer que não é D3D11 ou preset que não carrega = <see cref="FalhaLibrashaderException"/>.
    /// </summary>
    public static CadeiaLibrashader Criar(SDL_Renderer* renderer, Librashader libra, string preset, IReadOnlyDictionary<string, float>? parametros = null)
    {
        var dispositivo = DispositivoD3D11(renderer);
        if (dispositivo == 0)
        {
            throw new FalhaLibrashaderException($"o renderer é {SDL_GetRendererName(renderer)}, não direct3d11");
        }
        var sw = Stopwatch.StartNew();
        CadeiaLibrashader c;
        try
        {
            c = new CadeiaLibrashader(renderer, libra, dispositivo);
        }
        catch (InvalidOperationException ex)
        {
            throw new FalhaLibrashaderException(ex.Message);
        }
        try
        {
            // A criação invalida o preset, com sucesso ou não: liberar depois dela dá pânico na DLL (Option vazio).
            var p = libra.CriarPreset(preset, parametros);
            SDL_FlushRenderer(renderer);
            var anterior = D3D11.TrocarEstado(c._ctx1, c._estado);
            try
            {
                c._cadeia = libra.CriarCadeiaD3D11(ref p, dispositivo);
            }
            finally
            {
                c.Devolver(anterior);
            }
        }
        catch
        {
            c.Dispose();
            throw;
        }
        c.CargaMs = sw.Elapsed.TotalMilliseconds;
        return c;
    }

    /// <summary>Ler o preset e compilar a cadeia.</summary>
    public double CargaMs { get; private set; }

    public nint Dispositivo => _dispositivo;

    public nint Contexto => _ctx;

    /// <summary>O <c>ID3D11Device</c> do renderer; 0 se ele não for D3D11 (offscreen dos testes, software).</summary>
    public static nint DispositivoD3D11(SDL_Renderer* renderer) =>
        SDL_GetPointerProperty(SDL_GetRendererProperties(renderer), SDL_PROP_RENDERER_D3D11_DEVICE_POINTER, 0);

    public static nint TexturaD3D11(SDL_Texture* t) =>
        SDL_GetPointerProperty(SDL_GetTextureProperties(t), SDL_PROP_TEXTURE_D3D11_TEXTURE_POINTER, 0);

    /// <summary>Um quadro: <paramref name="entrada"/> → <paramref name="alvo"/> (as duas texturas da SDL).</summary>
    public void Aplicar(SDL_Texture* entrada, SDL_Texture* alvo, ulong quadro)
    {
        // Compara as texturas D3D11, não os SDL_Texture*: a SDL pode reaproveitar o endereço da struct de uma textura
        // destruída, mas a textura D3D11 antiga continua viva enquanto a nossa view a segura.
        var texEntrada = TexturaD3D11(entrada);
        if (texEntrada != _entradaSrv)
        {
            D3D11.Liberar(ref _srv);
            _srv = D3D11.CriarSrv(_dispositivo, texEntrada);
            _entradaSrv = texEntrada;
        }
        var texAlvo = TexturaD3D11(alvo);
        if (texAlvo != _alvoRtv)
        {
            D3D11.Liberar(ref _rtv);
            _rtv = D3D11.CriarRtv(_dispositivo, texAlvo);
            _alvoRtv = texAlvo;
        }
        float wa, ha;
        SDL_GetTextureSize(alvo, &wa, &ha);
        SDL_FlushRenderer(_renderer);
        var anterior = D3D11.TrocarEstado(_ctx1, _estado);
        try
        {
            _libra.QuadroD3D11(ref _cadeia, _ctx, quadro, _srv, _rtv, new Viewport { Largura = (uint)wa, Altura = (uint)ha });
        }
        finally
        {
            Devolver(anterior);
        }
    }

    /// <summary>Volta o estado da SDL e solta a referência que a troca devolveu (a do nosso estado).</summary>
    private void Devolver(nint anterior)
    {
        var nosso = D3D11.TrocarEstado(_ctx1, anterior);
        D3D11.Liberar(ref nosso);
        D3D11.Liberar(ref anterior);
    }

    /// <summary>O valor de um parâmetro na cadeia (testes: o que o shader recebe).</summary>
    public float Parametro(string nome) => _libra.LerParametroD3D11(ref _cadeia, nome);

    /// <summary>Muda um parâmetro na cadeia já criada (testes e bancada: comparar com o valor do preset de origem).</summary>
    public void DefinirParametro(string nome, float valor) => _libra.ParametroD3D11(ref _cadeia, nome, valor);

    public void Dispose()
    {
        D3D11.Liberar(ref _srv);
        D3D11.Liberar(ref _rtv);
        if (_cadeia != 0)
        {
            _libra.LiberarCadeiaD3D11(ref _cadeia);
            _cadeia = 0;
        }
        D3D11.Liberar(ref _estado);
        D3D11.Liberar(ref _ctx1);
        D3D11.Liberar(ref _ctx);
    }
}

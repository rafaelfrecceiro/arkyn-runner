// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using Arkyn.Runner.Diagnostico;
using SDL;
using static SDL.SDL3;

namespace Arkyn.Runner.Video;

/// <summary>
/// (T-199) <c>Arkyn.Runner --conferir-filtros</c>: o teste de fumaça dos filtros no pacote (T-148). Confere a DLL da
/// librashader ao lado do exe (carrega, ABI = 2, API ≥ 5), lê os 4 presets de <c>filtros\</c> e, se houver D3D11 (janela
/// escondida, sem roubar o foco), cria a cadeia de cada um e desenha um quadro de teste. Sai com 0 (tudo certo) ou
/// <see cref="CodigoFalha"/> (o que falhou vai no log). Com <c>SDL_VIDEO_DRIVER=offscreen</c> não há D3D11: confere só
/// a DLL e os presets.
/// </summary>
internal static unsafe class ConferenciaFiltros
{
    public const int CodigoFalha = 3;

    public static int Rodar(string? pastaFiltros = null, string? dll = null)
    {
        pastaFiltros ??= CatalogoFiltros.PastaPadrao;
        dll ??= CatalogoFiltros.DllPadrao;
        Librashader libra;
        try
        {
            libra = Librashader.CarregarConferida(dll);
        }
        catch (FalhaLibrashaderException ex)
        {
            Log.Erro("[filtros] " + ex.Message);
            return CodigoFalha;
        }
        using (libra)
        {
            Log.Info($"[filtros] librashader ABI {libra.Abi}, API {libra.Api} ({dll})");
            var falhas = 0;
            foreach (var id in CatalogoFiltros.Pastas.Keys)
            {
                var preset = CatalogoFiltros.Preset(pastaFiltros, id);
                try
                {
                    var p = libra.CriarPreset(preset);
                    libra.LiberarPreset(ref p);
                    Log.Info($"[filtros] {id}: preset ok ({preset})");
                }
                catch (FalhaLibrashaderException ex)
                {
                    Log.Erro($"[filtros] {id}: {ex.Message}");
                    falhas++;
                }
            }
            if (falhas == 0)
            {
                falhas += DesenharComD3D11(libra, pastaFiltros);
            }
            Log.Info(falhas == 0 ? "[filtros] conferidos" : $"[filtros] {falhas} falha(s)");
            return falhas == 0 ? 0 : CodigoFalha;
        }
    }

    /// <summary>Uma cadeia por filtro num renderer D3D11 de janela escondida; um quadro cinza de 16×16 para 64×64.</summary>
    private static int DesenharComD3D11(Librashader libra, string pastaFiltros)
    {
        SDL_SetHint(SDL_HINT_WINDOW_ACTIVATE_WHEN_SHOWN, "0");
        if (!SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO))
        {
            Log.Erro("[filtros] SDL_Init: " + SDL_GetError());
            return 1;
        }
        SDL_Window* janela = null;
        SDL_Renderer* renderer = null;
        SDL_Texture* entrada = null;
        SDL_Texture* alvo = null;
        try
        {
            janela = SDL_CreateWindow("Arkyn · filtros", 64, 64, SDL_WindowFlags.SDL_WINDOW_HIDDEN);
            renderer = janela == null ? null : SDL_CreateRenderer(janela, "direct3d11");
            if (renderer == null)
            {
                Log.Aviso($"[filtros] sem renderer D3D11 ({SDL_GetError()}): só a DLL e os presets foram conferidos.");
                return 0;
            }
            entrada = SDL_CreateTexture(renderer, SDL_PixelFormat.SDL_PIXELFORMAT_XRGB8888, SDL_TextureAccess.SDL_TEXTUREACCESS_STREAMING, 16, 16);
            alvo = SDL_CreateTexture(renderer, SDL_PixelFormat.SDL_PIXELFORMAT_ARGB8888, SDL_TextureAccess.SDL_TEXTUREACCESS_TARGET, 64, 64);
            var cinza = new uint[16 * 16];
            Array.Fill(cinza, 0xFF808080u);
            fixed (uint* p = cinza)
            {
                SDL_UpdateTexture(entrada, null, (nint)p, 16 * 4);
            }
            var falhas = 0;
            foreach (var id in CatalogoFiltros.Pastas.Keys)
            {
                try
                {
                    var t0 = Stopwatch.GetTimestamp();
                    using var cadeia = CadeiaLibrashader.Criar(renderer, libra, CatalogoFiltros.Preset(pastaFiltros, id));
                    cadeia.Aplicar(entrada, alvo, 0);
                    var maximo = MaiorCanal(renderer, alvo);
                    if (maximo < 32)
                    {
                        Log.Erro($"[filtros] {id}: o quadro de teste saiu preto (máximo {maximo}).");
                        falhas++;
                        continue;
                    }
                    Log.Info($"[filtros] {id}: cadeia D3D11 ok em {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0} ms (máximo {maximo})");
                }
                catch (Exception ex) when (ex is FalhaLibrashaderException or InvalidOperationException)
                {
                    Log.Erro($"[filtros] {id}: {ex.Message}");
                    falhas++;
                }
            }
            return falhas;
        }
        finally
        {
            if (alvo != null)
            {
                SDL_DestroyTexture(alvo);
            }
            if (entrada != null)
            {
                SDL_DestroyTexture(entrada);
            }
            if (renderer != null)
            {
                SDL_DestroyRenderer(renderer);
            }
            if (janela != null)
            {
                SDL_DestroyWindow(janela);
            }
            SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO);
        }
    }

    /// <summary>O maior valor de R, G ou B na textura (BGRA lida de volta pela SDL).</summary>
    internal static int MaiorCanal(SDL_Renderer* renderer, SDL_Texture* textura)
    {
        var anterior = SDL_GetRenderTarget(renderer);
        SDL_SetRenderTarget(renderer, textura);
        var lida = SDL_RenderReadPixels(renderer, null);
        SDL_SetRenderTarget(renderer, anterior);
        if (lida == null)
        {
            throw new InvalidOperationException("SDL_RenderReadPixels: " + SDL_GetError());
        }
        try
        {
            var maximo = 0;
            for (var y = 0; y < lida->h; y++)
            {
                var linha = new ReadOnlySpan<byte>((byte*)lida->pixels + (y * lida->pitch), lida->w * 4);
                for (var x = 0; x < linha.Length; x += 4)
                {
                    maximo = Math.Max(maximo, Math.Max(linha[x], Math.Max(linha[x + 1], linha[x + 2])));
                }
            }
            return maximo;
        }
        finally
        {
            SDL_DestroySurface(lida);
        }
    }
}

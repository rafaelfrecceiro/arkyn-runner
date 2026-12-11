// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using System.Runtime.InteropServices;
using SDL;
using static SDL.SDL3;

namespace Arkyn.Runner.Video;

/// <summary>Executa o preset num contexto separado para isolar o estado OpenGL do SDL e do núcleo.</summary>
internal sealed unsafe class CadeiaLibrashaderGl : ICadeiaFiltro
{
    private const uint Rgba8 = 0x8058;
    private readonly VideoOpenGl _video;
    private readonly SDL_Renderer* _renderer;
    private readonly Librashader _libra;
    private nint _cadeia;

    private CadeiaLibrashaderGl(VideoOpenGl video, SDL_Renderer* renderer, Librashader libra)
    {
        _video = video;
        _renderer = renderer;
        _libra = libra;
    }

    public double CargaMs { get; private set; }

    public static CadeiaLibrashaderGl Criar(VideoOpenGl video, SDL_Renderer* renderer, Librashader libra, string caminho)
    {
        var cadeia = new CadeiaLibrashaderGl(video, renderer, libra);
        var inicio = Stopwatch.GetTimestamp();
        try
        {
            using var contexto = video.EntrarNoFiltro();
            var sdl = NativeLibrary.Load("SDL3", typeof(SDL3).Assembly, null);
            try
            {
                var carregarGl = NativeLibrary.GetExport(sdl, "SDL_GL_GetProcAddress");
                var preset = libra.CriarPreset(caminho);
                cadeia._cadeia = libra.CriarCadeiaGl(ref preset, carregarGl, 330);
            }
            finally
            {
                NativeLibrary.Free(sdl);
            }
        }
        catch (FalhaMidiaException ex)
        {
            throw new FalhaLibrashaderException(ex.Message);
        }
        cadeia.CargaMs = Stopwatch.GetElapsedTime(inicio).TotalMilliseconds;
        return cadeia;
    }

    public void Aplicar(SDL_Texture* entrada, SDL_Texture* alvo, ulong quadro)
    {
        try
        {
            var origem = Imagem(entrada);
            var destino = Imagem(alvo);
            _video.PrepararFiltro(_renderer);
            using var contexto = _video.EntrarNoFiltro();
            _libra.QuadroGl(ref _cadeia, quadro, origem, destino);
        }
        catch (FalhaMidiaException ex)
        {
            throw new FalhaLibrashaderException(ex.Message);
        }
    }

    private static ImagemGl Imagem(SDL_Texture* textura)
    {
        float w, h;
        if (!SDL_GetTextureSize(textura, &w, &h))
        {
            throw new FalhaLibrashaderException("SDL_GetTextureSize: " + SDL_GetError());
        }
        return new ImagemGl { Textura = VideoOpenGl.IdTextura(textura), Formato = Rgba8, Largura = (uint)w, Altura = (uint)h };
    }

    public void Dispose()
    {
        if (_cadeia != 0)
        {
            using var contexto = _video.EntrarNoFiltro();
            _libra.LiberarCadeiaGl(ref _cadeia);
        }
    }
}

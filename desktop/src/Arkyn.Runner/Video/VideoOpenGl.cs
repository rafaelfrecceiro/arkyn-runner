// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.InteropServices;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Libretro;
using SDL;
using static SDL.SDL3;

namespace Arkyn.Runner.Video;

/// <summary>O núcleo e o SDL compartilham texturas. Cada contexto tem seus próprios FBOs.</summary>
internal sealed unsafe class VideoOpenGl : IDisposable
{
    private const uint Textura2D = 0x0DE1, Rgba8 = 0x8058, Rgba = 0x1908, Bgra = 0x80E1, ByteSemSinal = 0x1401;
    private const uint Framebuffer = 0x8D40, Leitura = 0x8CA8, Escrita = 0x8CA9, Completo = 0x8CD5;
    private const uint BindingLeitura = 0x8CAA, BindingEscrita = 0x8CA6, Cor0 = 0x8CE0, ReadBuffer = 0x0C02;
    private const uint Renderbuffer = 0x8D41, Profundidade = 0x8D00, Stencil = 0x8D20, ProfundidadeStencil = 0x821A;
    private const uint Depth24 = 0x81A6, Stencil8 = 0x8D48, Depth24Stencil8 = 0x88F0;
    private const uint PackBuffer = 0x88EB, PackBufferBinding = 0x88ED, UnpackBuffer = 0x88EC, UnpackBufferBinding = 0x88EF;
    private const uint PackAlignment = 0x0D05, PackRowLength = 0x0D02, PackSkipRows = 0x0D03, PackSkipPixels = 0x0D04;
    private const uint TextureBinding = 0x8069, RenderbufferBinding = 0x8CA7, TextureMaxLevel = 0x813D;
    private const uint LimiteTextura = 0x0D33, LimiteRenderbuffer = 0x84E8, Versao = 0x1F02;
    private const uint CorBit = 0x4000, Nearest = 0x2600, Scissor = 0x0C11, Srgb = 0x8DB9;

    private readonly SDL_Window* _janela;
    private readonly SDL_GLContextState* _renderer;
    private SDL_GLContextState* _nucleo;
    private SDL_GLContextState* _filtro;
    private delegate* unmanaged<void> _concluirFiltro;
    private readonly Gl _glRender;
    private readonly Gl _glNucleo;
    private uint _fboNucleo, _fboLer, _fboEscrever, _cor, _profundidade;
    private readonly RetroHwRender _pedido;
    private readonly bool _sincronizarNaGpu;
    private nint _quadroPronto, _copiaPronta;
    private int _largura, _altura;

    public VideoOpenGl(SDL_Window* janela, RetroHwRender pedido, RetroGameGeometry geometria)
    {
        _janela = janela;
        _pedido = pedido;
        _renderer = SDL_GL_GetCurrentContext();
        if (_renderer == null)
        {
            throw new FalhaMidiaException("O renderer SDL OpenGL não publicou o contexto.");
        }
        _glRender = new Gl();
        try
        {
            _nucleo = CriarContexto(janela, pedido);
            _glNucleo = new Gl();
            _sincronizarNaGpu = _glRender.TemSincronizacao && _glNucleo.TemSincronizacao;
            _fboNucleo = Gerar(_glNucleo.GenFramebuffers);
            _cor = Gerar(_glNucleo.GenTextures);
            if (pedido.Profundidade != 0 || pedido.Stencil != 0)
            {
                _profundidade = Gerar(_glNucleo.GenRenderbuffers);
            }
            Redimensionar(geometria);
            Log.Info($"OpenGL do núcleo: {Marshal.PtrToStringAnsi(_glNucleo.GetString(Versao))} · framebuffer {_largura}x{_altura}");
            UsarRenderer();
            _fboLer = Gerar(_glRender.GenFramebuffers);
            _fboEscrever = Gerar(_glRender.GenFramebuffers);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static uint Gerar(delegate* unmanaged<int, uint*, void> gerar)
    {
        uint id = 0;
        gerar(1, &id);
        return id != 0 ? id : throw new FalhaMidiaException("Falha ao alocar objeto OpenGL.");
    }

    private static SDL_GLContextState* CriarContexto(SDL_Window* janela, RetroHwRender pedido)
    {
        var core = pedido.Tipo == ContextoHw.OpenGlCore;
        var atributos = new (SDL_GLAttr Atributo, int Valor)[]
        {
            (SDL_GLAttr.SDL_GL_CONTEXT_MAJOR_VERSION, core ? (int)pedido.VersaoMaior : 2),
            (SDL_GLAttr.SDL_GL_CONTEXT_MINOR_VERSION, core ? (int)pedido.VersaoMenor : 1),
            (SDL_GLAttr.SDL_GL_CONTEXT_PROFILE_MASK, core ? (int)SDL_GLProfile.SDL_GL_CONTEXT_PROFILE_CORE : 0),
            (SDL_GLAttr.SDL_GL_CONTEXT_FLAGS, pedido.Debug != 0 ? 1 : 0),
            (SDL_GLAttr.SDL_GL_SHARE_WITH_CURRENT_CONTEXT, 1),
        };
        var anteriores = new int[atributos.Length];
        var alterados = 0;
        try
        {
            foreach (var (atributo, valor) in atributos)
            {
                int anterior = 0;
                SDL_GL_GetAttribute(atributo, &anterior);
                anteriores[alterados] = anterior;
                ConferirSdl(SDL_GL_SetAttribute(atributo, valor), "SDL_GL_SetAttribute");
                alterados++;
            }
            var contexto = SDL_GL_CreateContext(janela);
            return contexto != null ? contexto : throw new FalhaMidiaException("SDL_GL_CreateContext (núcleo): " + SDL_GetError());
        }
        finally
        {
            for (var i = alterados - 1; i >= 0; i--)
            {
                SDL_GL_SetAttribute(atributos[i].Atributo, anteriores[i]);
            }
        }
    }

    private static void ConferirSdl(bool ok, string operacao)
    {
        if (!ok)
        {
            throw new FalhaMidiaException(operacao + ": " + SDL_GetError());
        }
    }

    public nuint IdFramebuffer => _fboNucleo;

    public void UsarNucleo()
    {
        MudarContexto(_nucleo);
        Esperar(_glNucleo, ref _copiaPronta);
    }
    public void UsarRenderer() => MudarContexto(_renderer);

    private void MudarContexto(SDL_GLContextState* contexto)
    {
        if (SDL_GL_GetCurrentContext() != contexto)
        {
            ConferirSdl(SDL_GL_MakeCurrent(_janela, contexto), "SDL_GL_MakeCurrent");
        }
    }

    public void PrepararFiltro(SDL_Renderer* renderer)
    {
        ConferirSdl(SDL_FlushRenderer(renderer), "SDL_FlushRenderer");
        _glRender.Finish();
    }

    public ContextoFiltro EntrarNoFiltro()
    {
        if (_filtro == null)
        {
            UsarRenderer();
            _filtro = CriarContexto(_janela, new RetroHwRender
            {
                Tipo = ContextoHw.OpenGlCore,
                VersaoMaior = 3,
                VersaoMenor = 3,
            });
            _concluirFiltro = (delegate* unmanaged<void>)SDL_GL_GetProcAddress("glFinish");
        }
        MudarContexto(_filtro);
        return new ContextoFiltro(this);
    }

    public readonly ref struct ContextoFiltro(VideoOpenGl video)
    {
        public void Dispose()
        {
            video._concluirFiltro();
            video.UsarRenderer();
        }
    }

    public bool Cabe(uint largura, uint altura) => largura > 0 && altura > 0 && largura <= _largura && altura <= _altura;

    public void Redimensionar(RetroGameGeometry geometria)
    {
        var gl = _glNucleo;
        var w = Math.Max(geometria.MaxWidth, geometria.BaseWidth);
        var h = Math.Max(geometria.MaxHeight, geometria.BaseHeight);
        if (w == _largura && h == _altura)
        {
            return;
        }
        var limite = gl.Inteiro(LimiteTextura);
        if (_profundidade != 0)
        {
            limite = Math.Min(limite, gl.Inteiro(LimiteRenderbuffer));
        }
        if (w == 0 || h == 0 || w > limite || h > limite)
        {
            throw new FalhaMidiaException($"Framebuffer OpenGL {w}x{h} fora do limite da GPU ({limite}).");
        }
        using var fbo = new RestaurarFramebuffer(gl);
        var textura = gl.Inteiro(TextureBinding);
        var buffer = gl.Inteiro(UnpackBufferBinding);
        var renderbuffer = gl.Inteiro(RenderbufferBinding);
        try
        {
            gl.BindFramebuffer(Framebuffer, _fboNucleo);
            gl.BindTexture(Textura2D, _cor);
            gl.BindBuffer(UnpackBuffer, 0);
            gl.TexImage2D(Textura2D, 0, (int)Rgba8, (int)w, (int)h, 0, Rgba, ByteSemSinal, null);
            gl.FramebufferTexture2D(Framebuffer, Cor0, Textura2D, _cor, 0);
            if (_profundidade != 0)
            {
                var ambos = _pedido.Profundidade != 0 && _pedido.Stencil != 0;
                var formato = ambos ? Depth24Stencil8 : _pedido.Profundidade != 0 ? Depth24 : Stencil8;
                var ponto = ambos ? ProfundidadeStencil : _pedido.Profundidade != 0 ? Profundidade : Stencil;
                gl.BindRenderbuffer(Renderbuffer, _profundidade);
                gl.RenderbufferStorage(Renderbuffer, formato, (int)w, (int)h);
                gl.FramebufferRenderbuffer(Framebuffer, ponto, Renderbuffer, _profundidade);
            }
            ConferirFbo(gl, Framebuffer);
            (_largura, _altura) = ((int)w, (int)h);
        }
        finally
        {
            gl.BindRenderbuffer(Renderbuffer, (uint)renderbuffer);
            gl.BindBuffer(UnpackBuffer, (uint)buffer);
            gl.BindTexture(Textura2D, (uint)textura);
        }
    }

    private static void ConferirFbo(Gl gl, uint alvo)
    {
        var estado = gl.CheckFramebufferStatus(alvo);
        if (estado != Completo)
        {
            throw new FalhaMidiaException($"Framebuffer OpenGL incompleto (0x{estado:X}).");
        }
    }

    public void ConcluirQuadro() => Sinalizar(_glNucleo, ref _quadroPronto);

    private void Sinalizar(Gl gl, ref nint sinal)
    {
        if (_sincronizarNaGpu)
        {
            LiberarSinal(gl, ref sinal);
            sinal = gl.FenceSync(0x9117, 0); // GL_SYNC_GPU_COMMANDS_COMPLETE
            if (sinal != 0)
            {
                gl.Flush();
                return;
            }
        }
        gl.Finish();
    }

    private static void Esperar(Gl gl, ref nint sinal)
    {
        if (sinal != 0)
        {
            gl.WaitSync(sinal, 0, ulong.MaxValue); // GL_TIMEOUT_IGNORED: dependência na fila da GPU.
            LiberarSinal(gl, ref sinal);
        }
    }

    private static void LiberarSinal(Gl gl, ref nint sinal)
    {
        if (sinal != 0)
        {
            gl.DeleteSync(sinal);
            sinal = 0;
        }
    }

    public void CopiarPara(SDL_Renderer* renderer, SDL_Texture* destino, int largura, int altura)
    {
        ConferirSdl(SDL_FlushRenderer(renderer), "SDL_FlushRenderer");
        var textura = IdTextura(destino);
        var gl = _glRender;
        Esperar(gl, ref _quadroPronto);
        using var fbo = new RestaurarFramebuffer(gl);
        gl.BindFramebuffer(Leitura, _fboLer);
        gl.FramebufferTexture2D(Leitura, Cor0, Textura2D, _cor, 0);
        ConferirFbo(gl, Leitura);
        gl.BindFramebuffer(Escrita, _fboEscrever);
        gl.FramebufferTexture2D(Escrita, Cor0, Textura2D, textura, 0);
        try
        {
            ConferirFbo(gl, Escrita);
            var scissor = gl.IsEnabled(Scissor) != 0;
            var srgb = gl.IsEnabled(Srgb) != 0;
            gl.Disable(Scissor);
            gl.Disable(Srgb);
            try
            {
                var embaixo = _pedido.OrigemEmbaixo != 0;
                gl.BlitFramebuffer(0, embaixo ? altura : 0, largura, embaixo ? 0 : altura,
                    0, 0, largura, altura, CorBit, Nearest);
                Sinalizar(gl, ref _copiaPronta);
            }
            finally
            {
                if (scissor) gl.Enable(Scissor);
                if (srgb) gl.Enable(Srgb);
            }
        }
        finally
        {
            gl.FramebufferTexture2D(Escrita, Cor0, Textura2D, 0, 0);
        }
    }

    public void LimitarMipmaps(SDL_Texture* textura)
    {
        // Alguns presets usam amostradores com mipmaps. Estas texturas SDL só têm o nível 0.
        var id = IdTextura(textura);
        var anterior = _glRender.Inteiro(TextureBinding);
        _glRender.BindTexture(Textura2D, id);
        _glRender.TexParameteri(Textura2D, TextureMaxLevel, 0);
        _glRender.BindTexture(Textura2D, (uint)anterior);
    }

    public static uint IdTextura(SDL_Texture* textura)
    {
        var id = SDL_GetNumberProperty(SDL_GetTextureProperties(textura), SDL_PROP_TEXTURE_OPENGL_TEXTURE_NUMBER, 0);
        return id > 0 ? (uint)id : throw new FalhaMidiaException("A textura SDL não tem um nome OpenGL.");
    }

    /// <summary>Miniatura, captura bruta e diagnóstico pedem pixels XRGB8888 de cima para baixo.</summary>
    public void LerQuadro(Span<byte> destino, int largura, int altura)
    {
        var anterior = SDL_GL_GetCurrentContext();
        UsarNucleo();
        try
        {
            var gl = _glNucleo;
            using var fbo = new RestaurarFramebuffer(gl);
            gl.BindFramebuffer(Leitura, _fboNucleo);
            var pontoLeitura = gl.Inteiro(ReadBuffer);
            gl.ReadBuffer(Cor0);
            var buffer = gl.Inteiro(PackBufferBinding);
            var alinhamento = gl.Inteiro(PackAlignment);
            var linha = gl.Inteiro(PackRowLength);
            var pularLinhas = gl.Inteiro(PackSkipRows);
            var pularPixels = gl.Inteiro(PackSkipPixels);
            gl.BindBuffer(PackBuffer, 0);
            gl.PixelStorei(PackAlignment, 1);
            gl.PixelStorei(PackRowLength, 0);
            gl.PixelStorei(PackSkipRows, 0);
            gl.PixelStorei(PackSkipPixels, 0);
            try
            {
                fixed (byte* pixels = destino)
                {
                    gl.ReadPixels(0, 0, largura, altura, Bgra, ByteSemSinal, pixels);
                }
            }
            finally
            {
                gl.PixelStorei(PackAlignment, alinhamento);
                gl.PixelStorei(PackRowLength, linha);
                gl.PixelStorei(PackSkipRows, pularLinhas);
                gl.PixelStorei(PackSkipPixels, pularPixels);
                gl.BindBuffer(PackBuffer, (uint)buffer);
                gl.ReadBuffer((uint)pontoLeitura);
            }
        }
        finally
        {
            MudarContexto(anterior);
        }
        if (_pedido.OrigemEmbaixo != 0)
        {
            var passo = largura * 4;
            for (var y = 0; y < altura / 2; y++)
            {
                var a = destino.Slice(y * passo, passo);
                var b = destino.Slice((altura - 1 - y) * passo, passo);
                for (var x = 0; x < passo; x++)
                {
                    (a[x], b[x]) = (b[x], a[x]);
                }
            }
        }
    }

    private static void Excluir(ref uint id, delegate* unmanaged<int, uint*, void> excluir)
    {
        if (id != 0)
        {
            var nome = id;
            excluir(1, &nome);
            id = 0;
        }
    }

    public void Dispose()
    {
        UsarRenderer();
        if (_filtro != null)
        {
            SDL_GL_DestroyContext(_filtro);
            _filtro = null;
        }
        LiberarSinal(_glRender, ref _quadroPronto);
        LiberarSinal(_glRender, ref _copiaPronta);
        Excluir(ref _fboLer, _glRender.DeleteFramebuffers);
        Excluir(ref _fboEscrever, _glRender.DeleteFramebuffers);
        if (_nucleo != null)
        {
            Excluir(ref _cor, _glRender.DeleteTextures);
            // Renderbuffers também são compartilhados e sobrevivem à destruição de um contexto.
            Excluir(ref _profundidade, _glRender.DeleteRenderbuffers);
            SDL_GL_DestroyContext(_nucleo);
            _nucleo = null;
        }
    }

    private readonly ref struct RestaurarFramebuffer(Gl gl)
    {
        private readonly int _leitura = gl.Inteiro(BindingLeitura);
        private readonly int _escrita = gl.Inteiro(BindingEscrita);

        public void Dispose()
        {
            gl.BindFramebuffer(Leitura, (uint)_leitura);
            gl.BindFramebuffer(Escrita, (uint)_escrita);
        }
    }

    private sealed class Gl
    {
        public readonly delegate* unmanaged<uint, int*, void> GetIntegerv = (delegate* unmanaged<uint, int*, void>)Carregar("glGetIntegerv");
        public readonly delegate* unmanaged<uint, nint> GetString = (delegate* unmanaged<uint, nint>)Carregar("glGetString");
        public readonly delegate* unmanaged<int, uint*, void> GenTextures = (delegate* unmanaged<int, uint*, void>)Carregar("glGenTextures");
        public readonly delegate* unmanaged<int, uint*, void> DeleteTextures = (delegate* unmanaged<int, uint*, void>)Carregar("glDeleteTextures");
        public readonly delegate* unmanaged<uint, uint, int, void> TexParameteri =
            (delegate* unmanaged<uint, uint, int, void>)Carregar("glTexParameteri");
        public readonly delegate* unmanaged<uint, uint, void> BindTexture = (delegate* unmanaged<uint, uint, void>)Carregar("glBindTexture");
        public readonly delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void> TexImage2D =
            (delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void>)Carregar("glTexImage2D");
        public readonly delegate* unmanaged<int, uint*, void> GenFramebuffers = (delegate* unmanaged<int, uint*, void>)Carregar("glGenFramebuffers");
        public readonly delegate* unmanaged<int, uint*, void> DeleteFramebuffers = (delegate* unmanaged<int, uint*, void>)Carregar("glDeleteFramebuffers");
        public readonly delegate* unmanaged<uint, uint, void> BindFramebuffer = (delegate* unmanaged<uint, uint, void>)Carregar("glBindFramebuffer");
        public readonly delegate* unmanaged<uint, uint, uint, uint, int, void> FramebufferTexture2D =
            (delegate* unmanaged<uint, uint, uint, uint, int, void>)Carregar("glFramebufferTexture2D");
        public readonly delegate* unmanaged<uint, uint> CheckFramebufferStatus = (delegate* unmanaged<uint, uint>)Carregar("glCheckFramebufferStatus");
        public readonly delegate* unmanaged<int, uint*, void> GenRenderbuffers = (delegate* unmanaged<int, uint*, void>)Carregar("glGenRenderbuffers");
        public readonly delegate* unmanaged<int, uint*, void> DeleteRenderbuffers = (delegate* unmanaged<int, uint*, void>)Carregar("glDeleteRenderbuffers");
        public readonly delegate* unmanaged<uint, uint, void> BindRenderbuffer = (delegate* unmanaged<uint, uint, void>)Carregar("glBindRenderbuffer");
        public readonly delegate* unmanaged<uint, uint, int, int, void> RenderbufferStorage =
            (delegate* unmanaged<uint, uint, int, int, void>)Carregar("glRenderbufferStorage");
        public readonly delegate* unmanaged<uint, uint, uint, uint, void> FramebufferRenderbuffer =
            (delegate* unmanaged<uint, uint, uint, uint, void>)Carregar("glFramebufferRenderbuffer");
        public readonly delegate* unmanaged<int, int, int, int, int, int, int, int, uint, uint, void> BlitFramebuffer =
            (delegate* unmanaged<int, int, int, int, int, int, int, int, uint, uint, void>)Carregar("glBlitFramebuffer");
        public readonly delegate* unmanaged<uint, int, void> PixelStorei = (delegate* unmanaged<uint, int, void>)Carregar("glPixelStorei");
        public readonly delegate* unmanaged<uint, uint, void> BindBuffer = (delegate* unmanaged<uint, uint, void>)Carregar("glBindBuffer");
        public readonly delegate* unmanaged<int, int, int, int, uint, uint, void*, void> ReadPixels =
            (delegate* unmanaged<int, int, int, int, uint, uint, void*, void>)Carregar("glReadPixels");
        public readonly delegate* unmanaged<uint, byte> IsEnabled = (delegate* unmanaged<uint, byte>)Carregar("glIsEnabled");
        public readonly delegate* unmanaged<uint, void> Enable = (delegate* unmanaged<uint, void>)Carregar("glEnable");
        public readonly delegate* unmanaged<uint, void> Disable = (delegate* unmanaged<uint, void>)Carregar("glDisable");
        public readonly delegate* unmanaged<uint, void> ReadBuffer = (delegate* unmanaged<uint, void>)Carregar("glReadBuffer");
        public readonly delegate* unmanaged<uint, uint, nint> FenceSync = (delegate* unmanaged<uint, uint, nint>)SDL_GL_GetProcAddress("glFenceSync");
        public readonly delegate* unmanaged<nint, uint, ulong, void> WaitSync = (delegate* unmanaged<nint, uint, ulong, void>)SDL_GL_GetProcAddress("glWaitSync");
        public readonly delegate* unmanaged<nint, void> DeleteSync = (delegate* unmanaged<nint, void>)SDL_GL_GetProcAddress("glDeleteSync");
        public readonly delegate* unmanaged<void> Flush = (delegate* unmanaged<void>)Carregar("glFlush");
        public bool TemSincronizacao => FenceSync != null && WaitSync != null && DeleteSync != null;

        public readonly delegate* unmanaged<void> Finish = (delegate* unmanaged<void>)Carregar("glFinish");

        public int Inteiro(uint nome)
        {
            int valor = 0;
            GetIntegerv(nome, &valor);
            return valor;
        }

        private static nint Carregar(string nome) => SDL_GL_GetProcAddress(nome) is var p && p != 0
            ? p
            : throw new FalhaMidiaException($"O driver OpenGL não disponibiliza {nome}.");
    }
}

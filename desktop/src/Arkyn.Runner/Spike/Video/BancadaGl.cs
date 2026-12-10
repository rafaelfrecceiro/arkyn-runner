// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using System.Runtime.InteropServices;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Video;
using SDL;
using static SDL.SDL3;

namespace Arkyn.Runner.Spike.Video;

/// <summary>
/// (T-193, item 5) O caminho OpenGL da 0.6 (HW render do N64 e do PSP): um contexto <c>SDL_GL</c> 3.3 core numa janela
/// escondida, o quadro cru numa textura, a cadeia OpenGL da mesma librashader gravando numa textura-alvo com FBO,
/// tempo de GPU por <c>GL_TIME_ELAPSED</c> e a leitura do alvo comparada com a captura do D3D11 do mesmo filtro.
/// Também diz se o driver tem o <c>WGL_NV_DX_interop2</c> (a outra saída: textura do GL dentro do D3D11).
/// </summary>
internal static unsafe class BancadaGl
{
    private const uint Texture2D = 0x0DE1, Rgba8 = 0x8058, Bgra = 0x80E1, UnsignedByte = 0x1401;
    private const uint MinFilter = 0x2801, MagFilter = 0x2800, Nearest = 0x2600, WrapS = 0x2802, WrapT = 0x2803, ClampToEdge = 0x812F;
    private const uint Framebuffer = 0x8D40, ColorAttachment0 = 0x8CE0, FramebufferComplete = 0x8CD5, PackAlignment = 0x0D05;
    private const uint PixelPackBuffer = 0x88EB, MaxLevel = 0x813D;
    private const uint TimeElapsed = 0x88BF, QueryResult = 0x8866, Version = 0x1F02, Renderer = 0x1F01;

    private const uint Vendor = 0x1F00, Extensions = 0x1F03, NumExtensions = 0x821D;

    /// <summary>
    /// (T-199, P-16) A lista de extensões do OpenGL e do WGL do aparelho, para a 0.6 (ADR-020 item 10: o renderer OpenGL
    /// da SDL nas sessões de HW render; o <c>WGL_NV_DX_interop2</c> é o plano B). Contexto 3.3 core numa janela
    /// escondida; grava <c>extensoes-gl.txt</c> no <c>--saida</c> e a linha no <c>--resultado</c>.
    /// </summary>
    public static int Extensoes(Argumentos a)
    {
        SDL_SetHint(SDL_HINT_WINDOW_ACTIVATE_WHEN_SHOWN, "0");
        if (!SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO))
        {
            Log.Erro("SDL_Init: " + SDL_GetError());
            return 14;
        }
        try
        {
            SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_CONTEXT_MAJOR_VERSION, 3);
            SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_CONTEXT_MINOR_VERSION, 3);
            SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_CONTEXT_PROFILE_MASK, (int)SDL_GLProfile.SDL_GL_CONTEXT_PROFILE_CORE);
            var janela = SDL_CreateWindow("Arkyn · bancada (extensões do OpenGL)", 64, 64, SDL_WindowFlags.SDL_WINDOW_OPENGL | SDL_WindowFlags.SDL_WINDOW_HIDDEN);
            var contexto = janela == null ? null : SDL_GL_CreateContext(janela);
            if (contexto == null)
            {
                Log.Erro("SDL_GL_CreateContext: " + SDL_GetError());
                BancadaVideo.Gravar(a, new { modo = "extensoes-gl", erro = SDL_GetError() });
                return 14;
            }
            SDL_GL_MakeCurrent(janela, contexto);
            var getString = (delegate* unmanaged<uint, nint>)SDL_GL_GetProcAddress("glGetString");
            var getStringi = (delegate* unmanaged<uint, uint, nint>)SDL_GL_GetProcAddress("glGetStringi");
            var getIntegerv = (delegate* unmanaged<uint, int*, void>)SDL_GL_GetProcAddress("glGetIntegerv");
            string Texto(uint nome) => Marshal.PtrToStringAnsi(getString(nome)) ?? "";
            int n;
            getIntegerv(NumExtensions, &n);
            var gl = new List<string>();
            for (var i = 0u; i < (uint)n; i++)
            {
                gl.Add(Marshal.PtrToStringAnsi(getStringi(Extensions, i)) ?? "");
            }
            var wgl = ExtensoesWgl(janela);
            var r = new
            {
                modo = "extensoes-gl",
                vendor = Texto(Vendor),
                renderer = Texto(Renderer),
                versao = Texto(Version),
                interopDx2 = wgl.Contains("WGL_NV_DX_interop2"),
                interopDx = wgl.Contains("WGL_NV_DX_interop"),
                gl = gl.Order(StringComparer.Ordinal).ToArray(),
                wgl = wgl.Order(StringComparer.Ordinal).ToArray(),
            };
            BancadaVideo.Gravar(a, r);
            if (a.Texto("saida") is { } pasta)
            {
                var linhas = new List<string>
                {
                    $"GL_VENDOR   {r.vendor}",
                    $"GL_RENDERER {r.renderer}",
                    $"GL_VERSION  {r.versao}",
                    $"WGL_NV_DX_interop2 {(r.interopDx2 ? "sim" : "não")}",
                    "",
                    $"# Extensões do WGL ({r.wgl.Length})",
                };
                linhas.AddRange(r.wgl);
                linhas.Add("");
                linhas.Add($"# Extensões do GL ({r.gl.Length})");
                linhas.AddRange(r.gl);
                File.WriteAllLines(Path.Combine(Directory.CreateDirectory(pasta).FullName, "extensoes-gl.txt"), linhas);
            }
            Log.Info($"[bancada] OpenGL: {r.renderer} · {r.versao} · {gl.Count} extensões do GL, {wgl.Count} do WGL · WGL_NV_DX_interop2 {(r.interopDx2 ? "sim" : "não")}");
            SDL_GL_DestroyContext(contexto);
            SDL_DestroyWindow(janela);
            return 0;
        }
        finally
        {
            SDL_Quit();
        }
    }

    /// <summary>A lista do <c>wglGetExtensionsStringARB</c> (o <c>WGL_NV_DX_interop2</c> não aparece no GL_EXTENSIONS).</summary>
    private static List<string> ExtensoesWgl(SDL_Window* janela)
    {
        var f = (delegate* unmanaged<nint, nint>)SDL_GL_GetProcAddress("wglGetExtensionsStringARB");
        if (f == null)
        {
            return [];
        }
        var hwnd = SDL_GetPointerProperty(SDL_GetWindowProperties(janela), SDL_PROP_WINDOW_WIN32_HWND_POINTER, 0);
        var hdc = GetDC(hwnd);
        var lista = Marshal.PtrToStringAnsi(f(hdc)) ?? "";
        ReleaseDC(hwnd, hdc);
        return [.. lista.Split(' ', StringSplitOptions.RemoveEmptyEntries)];
    }

    public static int Rodar(Argumentos a)
    {
        var saida = Directory.CreateDirectory(BancadaVideo.Obrigatorio(a, "saida")).FullName;
        var sistema = a.Texto("sistema") ?? "jogo";
        var id = BancadaVideo.Obrigatorio(a, "filtro");
        var candidato = Candidatos.Achar(id) ?? throw new InvalidOperationException("Candidato desconhecido: " + id);
        if (!SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO))
        {
            Log.Erro("SDL_Init: " + SDL_GetError());
            return 14;
        }
        try
        {
            using var nucleo = BancadaVideo.AbrirJogo(a, out _);
            for (var i = 0; i < (a.Inteiro("quadros") ?? 600); i++)
            {
                nucleo.Rodar();
                nucleo.DescartarAudio();
            }
            var (wq, hq) = (nucleo.LarguraQuadro, nucleo.AlturaQuadro);
            var cru = new byte[wq * hq * 4];
            QuadroCru.Converter(nucleo.Quadro, wq, hq, nucleo.Formato, cru);
            var aspecto = nucleo.Av.Geometry.AspectRatio > 0 ? nucleo.Av.Geometry.AspectRatio : (float)wq / hq;
            var area = EtapaVideoBancada.Arredondar(EtapaVideoBancada.Encaixar(1920, 1080, aspecto));
            var (wa, ha) = ((int)area.w, (int)area.h);

            SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_CONTEXT_MAJOR_VERSION, 3);
            SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_CONTEXT_MINOR_VERSION, 3);
            SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_CONTEXT_PROFILE_MASK, (int)SDL_GLProfile.SDL_GL_CONTEXT_PROFILE_CORE);
            var janela = SDL_CreateWindow("Arkyn · bancada (OpenGL)", 640, 480, SDL_WindowFlags.SDL_WINDOW_OPENGL | SDL_WindowFlags.SDL_WINDOW_HIDDEN);
            var contexto = SDL_GL_CreateContext(janela);
            if (contexto == null)
            {
                Log.Erro("SDL_GL_CreateContext: " + SDL_GetError());
                return 14;
            }
            SDL_GL_MakeCurrent(janela, contexto);
            var gl = new Gl();
            var versao = Marshal.PtrToStringUTF8(gl.GetString(Version)) ?? "?";
            var placa = Marshal.PtrToStringUTF8(gl.GetString(Renderer)) ?? "?";
            var interop = TemInteropDx(janela);
            Log.Info($"[bancada] OpenGL {versao} · {placa} · WGL_NV_DX_interop2: {(interop ? "sim" : "não")}");

            // Entrada (o quadro cru, BGRA) e alvo do tamanho da área, com um FBO para ler de volta.
            uint entrada = gl.Textura(), alvo = gl.Textura();
            fixed (byte* p = cru)
            {
                gl.BindTexture(Texture2D, entrada);
                gl.TexImage2D(Texture2D, 0, (int)Rgba8, wq, hq, 0, Bgra, UnsignedByte, p);
            }
            gl.BindTexture(Texture2D, alvo);
            gl.TexImage2D(Texture2D, 0, (int)Rgba8, wa, ha, 0, Bgra, UnsignedByte, null);
            gl.BindTexture(Texture2D, 0);
            uint fbo;
            gl.GenFramebuffers(1, &fbo);
            gl.BindFramebuffer(Framebuffer, fbo);
            gl.FramebufferTexture2D(Framebuffer, ColorAttachment0, Texture2D, alvo, 0);
            var completo = gl.CheckFramebufferStatus(Framebuffer) == FramebufferComplete;
            gl.BindFramebuffer(Framebuffer, 0);

            using var libra = Librashader.Carregar(BancadaVideo.Obrigatorio(a, "librashader"));
            var sw = Stopwatch.StartNew();
            var preset = libra.CriarPreset(Path.Combine(BancadaVideo.Obrigatorio(a, "shaders"), candidato.Preset), candidato.Parametros);
            var carregador = NativeLibrary.GetExport(NativeLibrary.Load("SDL3", typeof(SDL3).Assembly, null), "SDL_GL_GetProcAddress");
            var cadeia = libra.CriarCadeiaGl(ref preset, carregador, 330); // invalida o preset (não liberar depois)
            var cargaMs = sw.Elapsed.TotalMilliseconds;

            var imgEntrada = new ImagemGl { Textura = entrada, Formato = Rgba8, Largura = (uint)wq, Altura = (uint)hq };
            var imgAlvo = new ImagemGl { Textura = alvo, Formato = Rgba8, Largura = (uint)wa, Altura = (uint)ha };
            uint consulta;
            gl.GenQueries(1, &consulta);
            var gpu = new Amostras();
            for (var q = 0UL; q < 124; q++)
            {
                if (q >= 4)
                {
                    gl.BeginQuery(TimeElapsed, consulta);
                }
                libra.QuadroGl(ref cadeia, q, imgEntrada, imgAlvo);
                if (q >= 4)
                {
                    gl.EndQuery(TimeElapsed);
                    ulong ns;
                    gl.GetQueryObjectui64v(consulta, QueryResult, &ns); // espera a GPU (uma de cada vez, como no D3D11)
                    gpu.Add(ns / 1e6);
                }
            }
            gl.Finish();
            var erroGl = gl.GetError();

            // Leitura: o GL guarda a linha 0 embaixo. As duas orientações são comparadas com a captura do D3D11.
            var lido = new byte[wa * ha * 4];
            gl.BindFramebuffer(Framebuffer, fbo);
            gl.BindBuffer(PixelPackBuffer, 0); // por garantia: com um PBO ligado, o ReadPixels escreveria nele
            gl.PixelStorei(PackAlignment, 1);
            fixed (byte* p = lido)
            {
                gl.ReadPixels(0, 0, wa, ha, Bgra, UnsignedByte, p);
            }
            gl.BindFramebuffer(Framebuffer, 0);
            var invertido = Inverter(lido, wa, ha);
            object? comparacao = null;
            var direito = invertido;
            if (a.Texto("comparar") is { } png && File.Exists(png))
            {
                var (ref3d, wr, hr) = Png.Ler(png);
                if (wr == wa && hr == ha)
                {
                    var comoLido = Comparar(lido, ref3d);
                    var comoInvertido = Comparar(invertido, ref3d);
                    direito = comoLido.Media <= comoInvertido.Media ? lido : invertido;
                    comparacao = new
                    {
                        referencia = Path.GetFileName(png),
                        lido_media = Math.Round(comoLido.Media, 3),
                        lido_acima16 = Math.Round(comoLido.Acima16, 4),
                        invertido_media = Math.Round(comoInvertido.Media, 3),
                        invertido_acima16 = Math.Round(comoInvertido.Acima16, 4),
                    };
                }
            }
            var arquivo = Path.Combine(saida, $"{sistema}--{id}--gl.png");
            Png.Gravar(arquivo, Opaco(direito), wa, ha);

            libra.LiberarCadeiaGl(ref cadeia);
            BancadaVideo.Gravar(a, new
            {
                modo = "gl",
                sistema,
                filtro = id,
                gl = versao,
                placa,
                interop_dx = interop,
                fbo_completo = completo,
                erro_gl = erroGl,
                area = $"{wa}x{ha}",
                carga_ms = Math.Round(cargaMs, 1),
                gpu_ms = BancadaVideo.Resumo(gpu),
                comparacao,
                arquivo = Path.GetFileName(arquivo),
            });
            SDL_GL_DestroyContext(contexto);
            SDL_DestroyWindow(janela);
            return 0;
        }
        finally
        {
            SDL_Quit();
        }
    }

    /// <summary>Diferença média por canal (0–255) e fração de pixels com algum canal diferindo mais que 16.</summary>
    internal static (double Media, double Acima16) Comparar(byte[] x, byte[] y)
    {
        long soma = 0, acima = 0;
        var n = Math.Min(x.Length, y.Length) / 4;
        for (var i = 0; i < n; i++)
        {
            int db = Math.Abs(x[i * 4] - y[i * 4]), dg = Math.Abs(x[(i * 4) + 1] - y[(i * 4) + 1]), dr = Math.Abs(x[(i * 4) + 2] - y[(i * 4) + 2]);
            soma += db + dg + dr;
            if (Math.Max(db, Math.Max(dg, dr)) > 16)
            {
                acima++;
            }
        }
        return (n == 0 ? 0 : soma / (3.0 * n), n == 0 ? 0 : (double)acima / n);
    }

    internal static byte[] Inverter(byte[] bgra, int w, int h)
    {
        var r = new byte[bgra.Length];
        for (var y = 0; y < h; y++)
        {
            bgra.AsSpan(y * w * 4, w * 4).CopyTo(r.AsSpan((h - 1 - y) * w * 4));
        }
        return r;
    }

    private static byte[] Opaco(byte[] bgra)
    {
        for (var i = 3; i < bgra.Length; i += 4)
        {
            bgra[i] = 255;
        }
        return bgra;
    }

    /// <summary>O <c>WGL_NV_DX_interop2</c> na lista do <c>wglGetExtensionsStringARB</c> (não aparece no GL_EXTENSIONS).</summary>
    private static bool TemInteropDx(SDL_Window* janela) => ExtensoesWgl(janela).Contains("WGL_NV_DX_interop2");

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint hwnd, nint hdc);

    /// <summary>As funções do GL que a bancada usa, pelo <c>SDL_GL_GetProcAddress</c> (contexto corrente).</summary>
    private sealed class Gl
    {
        public readonly delegate* unmanaged<uint, nint> GetString = (delegate* unmanaged<uint, nint>)P("glGetString");
        public readonly delegate* unmanaged<int, uint*, void> GenTextures = (delegate* unmanaged<int, uint*, void>)P("glGenTextures");
        public readonly delegate* unmanaged<uint, uint, void> BindTexture = (delegate* unmanaged<uint, uint, void>)P("glBindTexture");
        public readonly delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void> TexImage2D = (delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void>)P("glTexImage2D");
        public readonly delegate* unmanaged<uint, uint, int, void> TexParameteri = (delegate* unmanaged<uint, uint, int, void>)P("glTexParameteri");
        public readonly delegate* unmanaged<int, uint*, void> GenFramebuffers = (delegate* unmanaged<int, uint*, void>)P("glGenFramebuffers");
        public readonly delegate* unmanaged<uint, uint, void> BindFramebuffer = (delegate* unmanaged<uint, uint, void>)P("glBindFramebuffer");
        public readonly delegate* unmanaged<uint, uint, uint, uint, int, void> FramebufferTexture2D = (delegate* unmanaged<uint, uint, uint, uint, int, void>)P("glFramebufferTexture2D");
        public readonly delegate* unmanaged<uint, uint> CheckFramebufferStatus = (delegate* unmanaged<uint, uint>)P("glCheckFramebufferStatus");
        public readonly delegate* unmanaged<uint, int, void> PixelStorei = (delegate* unmanaged<uint, int, void>)P("glPixelStorei");
        public readonly delegate* unmanaged<int, int, int, int, uint, uint, void*, void> ReadPixels = (delegate* unmanaged<int, int, int, int, uint, uint, void*, void>)P("glReadPixels");
        public readonly delegate* unmanaged<void> Finish = (delegate* unmanaged<void>)P("glFinish");
        public readonly delegate* unmanaged<uint, uint, void> BindBuffer = (delegate* unmanaged<uint, uint, void>)P("glBindBuffer");
        public readonly delegate* unmanaged<uint> GetError = (delegate* unmanaged<uint>)P("glGetError");
        public readonly delegate* unmanaged<int, uint*, void> GenQueries = (delegate* unmanaged<int, uint*, void>)P("glGenQueries");
        public readonly delegate* unmanaged<uint, uint, void> BeginQuery = (delegate* unmanaged<uint, uint, void>)P("glBeginQuery");
        public readonly delegate* unmanaged<uint, void> EndQuery = (delegate* unmanaged<uint, void>)P("glEndQuery");
        public readonly delegate* unmanaged<uint, uint, ulong*, void> GetQueryObjectui64v = (delegate* unmanaged<uint, uint, ulong*, void>)P("glGetQueryObjectui64v");

        /// <summary>Textura 2D com nearest e borda presa (como a textura do quadro do Runner).</summary>
        public uint Textura()
        {
            uint t;
            GenTextures(1, &t);
            BindTexture(Texture2D, t);
            TexParameteri(Texture2D, MinFilter, (int)Nearest);
            TexParameteri(Texture2D, MagFilter, (int)Nearest);
            TexParameteri(Texture2D, WrapS, (int)ClampToEdge);
            TexParameteri(Texture2D, WrapT, (int)ClampToEdge);
            TexParameteri(Texture2D, MaxLevel, 0); // sem isto a cadeia lê preto: o amostrador dela pede mipmap, e a textura sem os níveis fica incompleta
            return t;
        }

        private static nint P(string nome) =>
            SDL_GL_GetProcAddress(nome) is var f && f != 0 ? f : throw new InvalidOperationException("Sem " + nome + " no contexto OpenGL.");
    }
}

// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Runner.Libretro;
using Arkyn.Runner.Video;
using SDL;
using Xunit.Abstractions;
using static SDL.SDL3;

namespace Arkyn.Runner.Tests;

/// <summary>
/// T-199 (ADR-020, DU-39b): os presets embutidos, a DLL fixada e o estágio de filtro do <see cref="VideoSdl"/> com a
/// librashader de verdade. Os testes com GPU abrem a SDL de vídeo neste processo, numa janela escondida (sem roubar o
/// foco), e por isso ficam fora do paralelismo.
/// </summary>
[Collection(nameof(FiltrosTests))]
public sealed unsafe class FiltrosTests(ITestOutputHelper saida)
{
    /// <summary>O SHA-256 da DLL da librashader 0.12.0 (ADR-020, item 8; o mesmo do <c>Arkyn.Runner.csproj</c>).</summary>
    private const string ShaDll = "1890f647c7fbe52d4cc591526db24367caca284996855c4565c6003c7e46f8cc";

    /// <summary>Blob git de cada <c>.slang</c> no <c>libretro/slang-shaders@04d615b</c> (tabela do <c>Filtros/LEIA-ME.md</c>).</summary>
    private static readonly Dictionary<string, string> Blobs = new()
    {
        ["crt/crt-easymode.slang"] = "c4deef66a3158d850b6276f698d86b92472049e9",
        ["crt-curvo/zfast_crt_curvature.slang"] = "9bb89c3c52c6355f77e17522e5d6f46bc7a5cca0",
        ["lcd/zfast_lcd.slang"] = "29088d10d84d79bed096f758b2aff4bd7f77fd3f",
        ["suave/linearize.slang"] = "a892e372f53c54d12d3b0928c5c416663904d228",
        ["suave/xbr-lv2-pass0.slang"] = "5409abc5083d6c0bf69a6c2f2ce07e1d15733c48",
        ["suave/xbr-lv2-pass1.slang"] = "a187fa41cdec4e20501da9ef969b45c52fa4ed9c",
        ["suave/b-spline-x.slang"] = "fd34157b425c917f8cc2ec74b0f9c252b3156861",
        ["suave/b-spline-y.slang"] = "a59c112fec15c941b9c370490b4504db02f6c7ce",
        ["suave/delinearize.slang"] = "583a975325349ce9dc2852656ab5d189ad16b315",
    };

    /// <summary>Os parâmetros da curadoria (T-200, <c>design/filtros/escolha.md</c>) que o preset tem de entregar.</summary>
    public static TheoryData<FiltroId, string, float> Parametros => new()
    {
        { FiltroId.Crt, "SCANLINE_STRENGTH", 1.0f },
        { FiltroId.Crt, "MASK_STRENGTH", 0.3f },
        { FiltroId.Crt, "BRIGHT_BOOST", 1.2f },
        { FiltroId.CrtCurvo, "CURVE", 0.03f },
        { FiltroId.CrtCurvo, "CORNER", 0.3f },
        { FiltroId.CrtCurvo, "MASK_DARK", 0.25f },
        { FiltroId.Lcd, "BORDERMULT", 14.0f },
        { FiltroId.Lcd, "GBAGAMMA", 0.0f }, // o preset de origem vem com 1.0
        { FiltroId.Suave, "SMALL_DETAILS", 1.0f },
        { FiltroId.Suave, "WP4", 0.8f },
        { FiltroId.Suave, "KA", 0.35f },
    };

    [Fact]
    public void Pastas_dos_filtros_sao_os_ids_do_contrato_e_so_o_Nitido_fica_sem_preset()
    {
        foreach (var (id, pasta) in CatalogoFiltros.Pastas)
        {
            Assert.Equal($"\"{pasta}\"", JsonSerializer.Serialize(id));
        }
        Assert.Equal(Filtros.Todos.Where(f => f != FiltroId.Nitido), CatalogoFiltros.Pastas.Keys.Order());
        Assert.Throws<ArgumentException>(() => CatalogoFiltros.Preset("x", FiltroId.Nitido));
    }

    [Fact]
    public void Shaders_sao_copias_sem_mudanca_do_commit_fixado()
    {
        var pasta = CatalogoFiltros.PastaPadrao;
        var achados = Directory.GetFiles(pasta, "*.slang", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(pasta, f).Replace('\\', '/')).Order().ToArray();
        Assert.Equal(Blobs.Keys.Order(), achados);
        foreach (var (rel, blob) in Blobs)
        {
            var dados = File.ReadAllBytes(Path.Combine(pasta, rel));
            var cabecalho = Encoding.ASCII.GetBytes($"blob {dados.Length}\0");
            Assert.Equal(blob, Convert.ToHexStringLower(SHA1.HashData([.. cabecalho, .. dados])));
        }
        foreach (var id in CatalogoFiltros.Pastas.Keys)
        {
            Assert.True(File.Exists(CatalogoFiltros.Preset(pasta, id)), id.ToString());
        }
        Assert.True(File.Exists(Path.Combine(pasta, "LICENSE-GPL-2.0.txt")));
        Assert.True(File.Exists(Path.Combine(pasta, "LICENSE-librashader-MPL-2.0.md")));
    }

    [Fact]
    public void DLL_da_saida_e_a_0_12_0_fixada_com_ABI_2_e_API_5()
    {
        var dll = Path.Combine(AppContext.BaseDirectory, "librashader.dll");
        Assert.Equal(ShaDll, Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(dll))));
        using var libra = Librashader.CarregarConferida(dll);
        Assert.Equal((nuint)2, libra.Abi);
        Assert.True(libra.Api >= 5);
    }

    [Fact]
    public void DLL_ausente_ou_preset_ausente_vira_falha_com_a_causa()
    {
        var falta = Assert.Throws<FalhaLibrashaderException>(() => Librashader.CarregarConferida(Path.Combine(Path.GetTempPath(), "nao-existe", "librashader.dll")));
        Assert.Contains("não existe", falta.Message);
        var naoDll = Path.Combine(Path.GetTempPath(), $"arkyn-t199-{Guid.NewGuid():N}.dll");
        File.WriteAllText(naoDll, "não é uma DLL");
        try
        {
            Assert.Throws<FalhaLibrashaderException>(() => Librashader.CarregarConferida(naoDll));
        }
        finally
        {
            File.Delete(naoDll);
        }
        using var libra = Librashader.CarregarConferida(CatalogoFiltros.DllPadrao);
        var erro = Assert.Throws<FalhaLibrashaderException>(() => libra.CriarPreset(Path.Combine(Path.GetTempPath(), "nao-existe.slangp")));
        Assert.Contains("libra_preset_create", erro.Message);
    }

    [Theory]
    [MemberData(nameof(Parametros))]
    public void Preset_embutido_entrega_os_parametros_da_curadoria(FiltroId filtro, string nome, float valor)
    {
        using var libra = Librashader.CarregarConferida(CatalogoFiltros.DllPadrao);
        var preset = libra.CriarPreset(CatalogoFiltros.Preset(CatalogoFiltros.PastaPadrao, filtro));
        try
        {
            Assert.Equal(valor, libra.ParametroPreset(ref preset, nome), 4);
        }
        finally
        {
            libra.LiberarPreset(ref preset);
        }
    }

    /// <summary>
    /// Um quadro cinza (128) por cada filtro: todos desenham; o LCD com <c>GBAGAMMA = 0</c> guarda a cor (o miolo do
    /// pixel sai 128) e, com o 1.0 do preset de origem, escurece o meio-tom (128 × (0,6 + 0,4 × 0,5) ≈ 103).
    /// </summary>
    [Fact]
    public void Cada_filtro_desenha_na_GPU_e_o_LCD_guarda_a_cor()
    {
        using var gpu = Gpu.Abrir(saida);
        if (gpu is null)
        {
            return;
        }
        using var libra = Librashader.CarregarConferida(CatalogoFiltros.DllPadrao);
        var entrada = gpu.TexturaCinza(16, 16, 0x80);
        var alvo = SDL_CreateTexture(gpu.Renderer, SDL_PixelFormat.SDL_PIXELFORMAT_ARGB8888, SDL_TextureAccess.SDL_TEXTUREACCESS_TARGET, 64, 64);
        try
        {
            foreach (var id in CatalogoFiltros.Pastas.Keys)
            {
                using var cadeia = CadeiaLibrashader.Criar(gpu.Renderer, libra, CatalogoFiltros.Preset(CatalogoFiltros.PastaPadrao, id));
                cadeia.Aplicar(entrada, alvo, 0);
                var maximo = ConferenciaFiltros.MaiorCanal(gpu.Renderer, alvo);
                saida.WriteLine($"{id}: máximo {maximo}, carga {cadeia.CargaMs:0.0} ms");
                Assert.True(maximo > 64, $"{id} desenhou preto ({maximo})");
                if (id == FiltroId.Lcd)
                {
                    Assert.Equal(0f, cadeia.Parametro("GBAGAMMA"));
                    Assert.InRange(maximo, 126, 130);
                    cadeia.DefinirParametro("GBAGAMMA", 1f);
                    cadeia.Aplicar(entrada, alvo, 1);
                    Assert.InRange(ConferenciaFiltros.MaiorCanal(gpu.Renderer, alvo), 98, 108);
                }
            }
        }
        finally
        {
            SDL_DestroyTexture(alvo);
            SDL_DestroyTexture(entrada);
        }
    }

    /// <summary>
    /// O caminho do jogo: o <see cref="VideoSdl"/> troca os 5 filtros pelo <c>DefinirAjustes</c> (o comando
    /// <c>imagem</c>) sem reiniciar, e o quadro "como na tela" de cada um sai desenhado. Prova também que a SDL continua
    /// desenhando depois da librashader (sem o estado de contexto próprio, tudo depois do 1º filtro saía preto).
    /// </summary>
    [Fact]
    public void Video_troca_os_cinco_filtros_sem_reiniciar_e_a_SDL_desenha_depois_da_librashader()
    {
        using var gpu = Gpu.Abrir(saida, criarRenderer: false);
        if (gpu is null)
        {
            return;
        }
        using var video = new VideoSdl(telaCheia: false, 640, 480, escondida: true, altaDensidade: false);
        var quadro = new QuadroSintetico(160, 144);
        var imagens = new Dictionary<FiltroId, byte[]>();
        foreach (var id in Filtros.Todos.Concat(Filtros.Todos.Reverse()))
        {
            var t0 = Stopwatch.GetTimestamp();
            video.DefinirAjustes(AjustesImagem.Padrao with { Filtro = id });
            Assert.Equal(id, video.FiltroAtivo);
            quadro.QuadroNovo = true;
            video.Apresentar(quadro);
            var bgra = video.CopiarComoNaTela(out var w, out var h);
            var ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            Assert.NotNull(bgra);
            Assert.Equal(480, h); // 160×144 com a proporção do núcleo (10:9) a 480 linhas: 533,3 de largura
            Assert.InRange(w, 533, 534);
            var maximo = MaiorCanal(bgra);
            saida.WriteLine($"{id}: {ms:0.0} ms, máximo {maximo}");
            Assert.True(maximo > 200, $"{id} saiu escuro depois da troca ({maximo})");
            Assert.True(ms < 1500, $"trocar para {id} levou {ms:0} ms (prazo do Shell: 2 s)");
            imagens[id] = bgra;
        }
        Assert.All(CatalogoFiltros.Pastas.Keys, id => Assert.False(imagens[id].AsSpan().SequenceEqual(imagens[FiltroId.Nitido]), $"{id} saiu igual ao Nítido"));
    }

    [Fact]
    public void Sem_a_DLL_ou_sem_o_preset_o_video_fica_no_Nitido_e_desenha()
    {
        using var gpu = Gpu.Abrir(saida, criarRenderer: false);
        if (gpu is null)
        {
            return;
        }
        var quadro = new QuadroSintetico(160, 144);
        using (var semDll = new VideoSdl(false, 320, 240, escondida: true, altaDensidade: false) { DllLibrashader = Path.Combine(Path.GetTempPath(), "nao-existe", "librashader.dll") })
        {
            semDll.DefinirAjustes(AjustesImagem.Padrao with { Filtro = FiltroId.Crt });
            Assert.Equal(FiltroId.Nitido, semDll.FiltroAtivo);
            semDll.DefinirAjustes(AjustesImagem.Padrao with { Filtro = FiltroId.Lcd }); // a falha da DLL fica lembrada
            Assert.Equal(FiltroId.Nitido, semDll.FiltroAtivo);
            quadro.QuadroNovo = true;
            semDll.Apresentar(quadro);
            Assert.True(MaiorCanal(semDll.CopiarComoNaTela(out _, out _)!) > 200);
        }
        using var semPreset = new VideoSdl(false, 320, 240, escondida: true, altaDensidade: false) { PastaFiltros = Path.Combine(Path.GetTempPath(), "nao-existe") };
        semPreset.DefinirAjustes(AjustesImagem.Padrao with { Filtro = FiltroId.Suave });
        Assert.Equal(FiltroId.Nitido, semPreset.FiltroAtivo);
        semPreset.DefinirAjustes(AjustesImagem.Padrao with { Filtro = FiltroId.Nitido });
        Assert.Equal(FiltroId.Nitido, semPreset.FiltroAtivo);
    }

    [Theory]
    [InlineData(SistemaId.Snes, 1320, 990)]
    [InlineData(SistemaId.Arcade, 720, 960)]
    [InlineData(SistemaId.Mame, 720, 960)]
    public void Moldura_embutida_muda_a_janela_do_jogo_e_preserva_o_quadro(SistemaId sistema, int largura, int altura)
    {
        using var gpu = Gpu.Abrir(saida, criarRenderer: false);
        if (gpu is null)
        {
            return;
        }
        var vertical = largura < altura;
        using var video = new VideoSdl(false, 1920, 1080, escondida: true, altaDensidade: false) { Sistema = sistema };
        var quadro = vertical ? new QuadroSintetico(240, 320, 3f / 4) : new QuadroSintetico(320, 240, 4f / 3);
        var padrao = AjustesImagem.Padrao;
        quadro.QuadroNovo = true;
        video.DefinirAjustes(padrao);
        video.Apresentar(quadro);
        var areaSemMoldura = video.Area;

        video.DefinirAjustes(padrao with { Moldura = true });
        video.Apresentar(quadro);
        Assert.Equal(new Area((1920 - largura) / 2, (1080 - altura) / 2, largura, altura), video.Area);
        var pixels = video.CopiarComoNaTela(out var w, out var h);
        Assert.Equal((largura, altura), (w, h));
        Assert.True(MaiorCanal(pixels!) > 200);

        video.DefinirAjustes(padrao);
        video.Apresentar(quadro);
        Assert.Equal(areaSemMoldura, video.Area);
    }

    private static int MaiorCanal(byte[] bgra)
    {
        var m = 0;
        for (var i = 0; i < bgra.Length; i += 4)
        {
            m = Math.Max(m, Math.Max(bgra[i], Math.Max(bgra[i + 1], bgra[i + 2])));
        }
        return m;
    }

    /// <summary>Um quadro de 160×144 em XRGB8888: listras brancas e vermelhas de 8 px (contornos para o Suave e o CRT).</summary>
    private sealed class QuadroSintetico : IQuadroNucleo
    {
        private readonly byte[] _px;

        public QuadroSintetico(int w, int h, float aspecto = 10f / 9)
        {
            (LarguraQuadro, AlturaQuadro, Aspecto) = (w, h, aspecto);
            _px = new byte[w * h * 4];
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    var i = ((y * w) + x) * 4;
                    var branco = ((x / 8) + (y / 8)) % 2 == 0;
                    (_px[i], _px[i + 1], _px[i + 2]) = branco ? ((byte)255, (byte)255, (byte)255) : ((byte)40, (byte)40, (byte)220);
                }
            }
        }

        public bool QuadroNovo { get; set; }

        public int LarguraQuadro { get; }

        public int AlturaQuadro { get; }

        public int BytesPorPixel => 4;

        public FormatoPixel Formato => FormatoPixel.Xrgb8888;

        public ReadOnlySpan<byte> Quadro => _px;

        public float Aspecto { get; }
    }

    /// <summary>A SDL de vídeo neste processo, com um renderer D3D11 numa janela escondida; nulo (e o motivo na saída) sem D3D11.</summary>
    private sealed class Gpu : IDisposable
    {
        private SDL_Window* _janela;

        private Gpu()
        {
        }

        public SDL_Renderer* Renderer { get; private set; }

        public static Gpu? Abrir(ITestOutputHelper saida, bool criarRenderer = true)
        {
            SDL_SetHint(SDL_HINT_WINDOW_ACTIVATE_WHEN_SHOWN, "0");
            Assert.True(SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO), SDL_GetError());
            var g = new Gpu();
            g._janela = SDL_CreateWindow("Arkyn · teste dos filtros", 64, 64, SDL_WindowFlags.SDL_WINDOW_HIDDEN);
            g.Renderer = SDL_CreateRenderer(g._janela, "direct3d11");
            if (g.Renderer == null)
            {
                saida.WriteLine("Sem renderer D3D11 nesta máquina: o teste não tem o que conferir. " + SDL_GetError());
                g.Dispose();
                return null;
            }
            if (!criarRenderer)
            {
                SDL_DestroyRenderer(g.Renderer);
                SDL_DestroyWindow(g._janela);
                g.Renderer = null;
                g._janela = null;
            }
            return g;
        }

        public SDL_Texture* TexturaCinza(int w, int h, byte nivel)
        {
            var t = SDL_CreateTexture(Renderer, SDL_PixelFormat.SDL_PIXELFORMAT_XRGB8888, SDL_TextureAccess.SDL_TEXTUREACCESS_STREAMING, w, h);
            var px = new uint[w * h];
            Array.Fill(px, 0xFF000000u | ((uint)nivel << 16) | ((uint)nivel << 8) | nivel);
            fixed (uint* p = px)
            {
                SDL_UpdateTexture(t, null, (nint)p, w * 4);
            }
            return t;
        }

        public void Dispose()
        {
            if (Renderer != null)
            {
                SDL_DestroyRenderer(Renderer);
            }
            if (_janela != null)
            {
                SDL_DestroyWindow(_janela);
            }
            SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO);
        }
    }
}

[CollectionDefinition(nameof(FiltrosTests), DisableParallelization = true)]
public sealed class ColecaoFiltros;

// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using System.Text.Json;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Entrada;
using Arkyn.Runner.Laco;
using Arkyn.Runner.Libretro;
using Arkyn.Runner.Video;
using SDL;
using static SDL.SDL3;

namespace Arkyn.Runner.Spike.Video;

/// <summary>
/// (T-193, spike R-10) Bancada do pipeline de vídeo v2, fora do caminho de produção: só existe no Debug e na
/// configuração Bancada (<c>BANCADA_VIDEO</c>; o Release a recusa). Modos:
/// <code>
/// Arkyn.Runner --bancada-video medir    --nucleo X --rom Y --filtro &lt;id|nitido&gt; [--segundos 30] [--tela-cheia]
/// Arkyn.Runner --bancada-video capturas --nucleo X --rom Y --sistema id --saida pasta [--filtros todos] [--quadros 600]
///              [--medir-gravacao]
/// Arkyn.Runner --bancada-video gl       --nucleo X --rom Y --filtro id --saida pasta [--comparar captura.png]
/// Arkyn.Runner --bancada-video extensoes-gl [--saida pasta]   (T-199: GL_VENDOR, as extensões do GL e do WGL, para a 0.6)
/// Arkyn.Runner --amostras-filtros --nucleo X --rom Y --sistema id --saida pasta [--quadros 600]   (T-199, para a T-208)
/// comuns: [--librashader librashader.dll] [--shaders pasta-do-slang-shaders] [--opcoes "a=b;c=d"] [--resultado x.jsonl] [--log x]
/// </code>
/// Cada modo grava uma linha JSON no <c>--resultado</c> (as tabelas do <c>docs/spikes/video-v2.md</c> saem daí).
/// (T-199) <c>--filtro</c> aceita os 4 filtros do catálogo (<c>crt</c>, <c>crt-curvo</c>, <c>lcd</c>, <c>suave</c>): o preset
/// embutido de <c>filtros\</c>, o mesmo do jogo; os candidatos da T-193 pedem o <c>--shaders</c>. Sem <c>--librashader</c>, a
/// DLL ao lado do exe.
/// </summary>
internal static unsafe class BancadaVideo
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public static int Rodar(Argumentos a)
    {
        var modo = a.Texto("bancada-video");
        try
        {
            return modo switch
            {
                "medir" => Medir(a),
                "capturas" => Capturas(a),
                "gl" => BancadaGl.Rodar(a),
                "extensoes-gl" => BancadaGl.Extensoes(a),
                "amostras" => AmostrasFiltros.Rodar(a),
                _ => Uso(),
            };
        }
        catch (Exception ex) when (ex is FalhaLibrashaderException or InvalidOperationException or DllNotFoundException or EntryPointNotFoundException or FileNotFoundException)
        {
            Log.Erro("[bancada] " + ex.Message);
            return 3;
        }
    }

    private static int Uso()
    {
        Log.Erro("Uso: --bancada-video medir|capturas|gl --nucleo X --rom Y ... (ver Spike/Video/BancadaVideo.cs)");
        return Program.CodigoUso;
    }

    /// <summary>
    /// (Itens 1, 3 e 6) O jogo rodando numa janela com vsync, o filtro no estágio de filtro do <see cref="PassoQuadro"/>
    /// real e o quadro cru nos observadores. Mede GPU (timestamps), CPU do filtro, intervalo entre presents e vsyncs
    /// perdidos, depois de 3 s de aquecimento.
    /// </summary>
    private static int Medir(Argumentos a)
    {
        var segundos = a.Inteiro("segundos") ?? 30;
        SDL_SetHint(SDL_HINT_WINDOW_ACTIVATE_WHEN_SHOWN, "0"); // não rouba o foco de quem está usando o PC
        if (!SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO))
        {
            Log.Erro("SDL_Init: " + SDL_GetError());
            return 14;
        }
        try
        {
            using var nucleo = AbrirJogo(a, out _);
            var (w, h) = Tamanho(a.Texto("janela"), 1440, 1080);
            var telaCheia = a.Tem("tela-cheia");
            var janela = SDL_CreateWindow("Arkyn · bancada de vídeo", w, h, telaCheia ? SDL_WindowFlags.SDL_WINDOW_FULLSCREEN : 0);
            var renderer = SDL_CreateRenderer(janela, "direct3d11");
            if (renderer == null)
            {
                Log.Erro("Renderer D3D11: " + SDL_GetError());
                return 14;
            }
            SDL_SetRenderVSync(renderer, 1);
            var modoTela = SDL_GetCurrentDisplayMode(SDL_GetDisplayForWindow(janela));
            var hz = modoTela != null ? modoTela->refresh_rate : 60;
            using var libra = a.Texto("filtro") == "nitido" ? null : CarregarLibrashader(a);
            using var filtro = CriarFiltro(a.Texto("filtro") ?? "nitido", renderer, libra, a.Texto("shaders"));
            var dispositivo = FiltroLibrashader.DispositivoD3D11(renderer);
            var ctx = D3D11.ContextoImediato(dispositivo);
            using var crono = new CronometroGpu(dispositivo, ctx);
            using var etapa = new EtapaVideoBancada(renderer, nucleo, filtro, crono, hz);
            var cru = new ObservadorQuadroCru(nucleo);
            var sair = new EntradaBancada();
            var passo = new PassoQuadro(sair, new RitmoBancada(), new NucleoNoPasso(nucleo), new AudioMudo(), etapa) { Observadores = [cru] };
            crono.Gravando = false;
            cru.Gravando = false;
            Log.Info($"[bancada] medir {filtro.Nome} · {Path.GetFileName(a.Texto("rom"))} · janela {w}x{h}{(telaCheia ? " (tela cheia)" : "")} a {hz:0.##} Hz · {segundos} s");

            var relogio = Stopwatch.StartNew();
            var cruAntes = 0L;
            var gravarACada = a.Inteiro("gravar-a-cada") ?? 0; // item 4 com o jogo rodando (o painel lê o alvo no meio do jogo)
            LeitorAlvo? leitor = null;
            var gravacao = new GravacaoMedida();
            var volta = 0L;
            while (!sair.Sair && relogio.Elapsed.TotalSeconds < segundos + 3)
            {
                if (!etapa.Medindo && relogio.Elapsed.TotalSeconds >= 3)
                {
                    etapa.Medindo = true;
                    crono.Gravando = true;
                    cru.Gravando = true;
                    cruAntes = cru.Quadros;
                }
                passo.Executar();
                if (gravarACada > 0 && etapa.Medindo && ++volta % gravarACada == 0)
                {
                    leitor ??= new LeitorAlvo(renderer, dispositivo, ctx, etapa.Alvo);
                    gravacao.Medir(leitor.Ler(), leitor.Largura, leitor.Altura);
                }
            }
            SDL_FlushRenderer(renderer);
            Thread.Sleep(50);
            crono.Colher();
            var r = new
            {
                modo = "medir",
                filtro = filtro.Nome,
                rom = Path.GetFileName(a.Texto("rom")),
                quadroNativo = $"{nucleo.LarguraQuadro}x{nucleo.AlturaQuadro}",
                area = $"{(int)etapa.Area.w}x{(int)etapa.Area.h}",
                telaCheia,
                hz = Math.Round(hz, 3),
                segundos,
                carga_ms = filtro is FiltroLibrashader fl ? Math.Round(fl.CargaMs, 1) : 0,
                gpu_ms = Resumo(crono.Ms),
                gpu_disjuntos = crono.Disjuntos,
                gpu_perdidas = crono.Perdidas,
                cpu_filtro_ms = Resumo(etapa.CpuFiltroMs),
                intervalo_ms = Resumo(etapa.IntervaloMs),
                presents = etapa.Presents,
                quadros_filtrados = etapa.QuadrosFiltrados,
                vsyncs_perdidos = etapa.VsyncsPerdidos,
                cru = new { quadros = cru.Quadros - cruAntes, formato = cru.Formato.ToString(), conversao_ms = Resumo(cru.ConversaoMs) },
                leitura = leitor is null ? null : new { espera_gpu_ms = Resumo(leitor.EsperaGpuMs), copia_ms = Resumo(leitor.CopiaMs), total_ms = Resumo(leitor.TotalMs) },
                gravacao = leitor is null ? null : gravacao.Resumo(),
            };
            leitor?.Dispose();
            D3D11.Liberar(ref ctx);
            Gravar(a, r);
            return 0; // janela e renderer saem no SDL_Quit, depois dos using (texturas e cadeia antes do renderer)
        }
        finally
        {
            SDL_Quit();
        }
    }

    /// <summary>
    /// (Itens 4 e 7) Com a janela escondida: roda o jogo N quadros com o roteiro, depois passa o mesmo quadro cru por
    /// cada candidato e grava "como na tela" (a textura-alvo a 1080p) em PNG, mais o tempo de GPU de 120 aplicações
    /// seguidas. Com <c>--medir-gravacao</c>, mede ler o alvo e gravar em PNG, BMP e JPEG (40 vezes cada).
    /// </summary>
    private static int Capturas(Argumentos a)
    {
        var saida = Directory.CreateDirectory(Obrigatorio(a, "saida")).FullName;
        var sistema = Obrigatorio(a, "sistema");
        var quadros = a.Inteiro("quadros") ?? 600;
        if (!SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO))
        {
            Log.Erro("SDL_Init: " + SDL_GetError());
            return 14;
        }
        try
        {
            using var nucleo = AbrirJogo(a, out _);
            for (var i = 0; i < quadros; i++)
            {
                nucleo.Rodar();
                nucleo.DescartarAudio();
            }
            var janela = SDL_CreateWindow("Arkyn · bancada (capturas)", 1920, 1080, SDL_WindowFlags.SDL_WINDOW_HIDDEN);
            var renderer = SDL_CreateRenderer(janela, "direct3d11");
            if (renderer == null)
            {
                Log.Erro("Renderer D3D11: " + SDL_GetError());
                return 14;
            }
            int wSaida, hSaida;
            SDL_GetRenderOutputSize(renderer, &wSaida, &hSaida);
            var dispositivo = FiltroLibrashader.DispositivoD3D11(renderer);
            var ctx = D3D11.ContextoImediato(dispositivo);
            using var libra = CarregarLibrashader(a);
            Log.Info($"[bancada] librashader ABI {libra.Abi}, API {libra.Api}");

            // O quadro cru, na resolução nativa (a fonte da miniatura, ADR-020 item 2).
            var cru = new byte[nucleo.LarguraQuadro * nucleo.AlturaQuadro * 4];
            QuadroCru.Converter(nucleo.Quadro, nucleo.LarguraQuadro, nucleo.AlturaQuadro, nucleo.Formato, cru);
            Png.Gravar(Path.Combine(saida, $"{sistema}--cru.png"), cru, nucleo.LarguraQuadro, nucleo.AlturaQuadro);

            var ids = new List<string> { "nitido" };
            ids.AddRange(Candidatos.Escolher(a.Texto("filtros")).Select(c => c.Id));
            foreach (var id in ids)
            {
                nucleo.QuadroNovo = true;
                IFiltroBancada filtro;
                try
                {
                    filtro = CriarFiltro(id, renderer, libra, a.Texto("shaders"));
                }
                catch (FalhaLibrashaderException ex)
                {
                    Log.Erro($"[bancada] {id} não carregou: {ex.Message}");
                    Gravar(a, new { modo = "capturas", sistema, filtro = id, erro = ex.Message });
                    continue;
                }
                using (filtro)
                using (var crono = new CronometroGpu(dispositivo, ctx))
                using (var etapa = new EtapaVideoBancada(renderer, nucleo, filtro, crono, 60))
                {
                    etapa.Subir(wSaida, hSaida);
                    var quadro = 0UL;
                    for (var i = 0; i < 4; i++)
                    {
                        filtro.Aplicar(QuadroDaEtapa(etapa), etapa.Alvo, quadro++); // histórico e feedback dos presets
                    }
                    for (var i = 0; i < 120; i++)
                    {
                        crono.Comecar();
                        filtro.Aplicar(QuadroDaEtapa(etapa), etapa.Alvo, quadro++);
                        crono.Terminar();
                        crono.EsperarTodas(); // uma de cada vez: a GPU parada entre elas, como no jogo a 60 Hz
                    }
                    var arquivo = Path.Combine(saida, $"{sistema}--{id}.png");
                    var (lw, lh) = LerAlvo(renderer, etapa.Alvo, out var bgra);
                    Png.Gravar(arquivo, bgra, lw, lh);
                    if (a.Texto("recortes") is { } pastaRecortes)
                    {
                        // 1:1 do centro da área (a máscara e as linhas sem reamostrar), para o relatório.
                        var (rw, rh) = Tamanho(a.Texto("recorte"), 480, 360);
                        Png.Gravar(Path.Combine(Directory.CreateDirectory(pastaRecortes).FullName, $"{sistema}--{id}.png"),
                            Recortar(bgra, lw, lh, rw, rh), Math.Min(rw, lw), Math.Min(rh, lh));
                    }
                    if (a.Tem("medir-gravacao") && id == (a.Texto("gravacao-filtro") ?? "crt-lottes"))
                    {
                        MedirGravacao(a, renderer, etapa.Alvo, dispositivo, ctx, sistema, id);
                    }
                    var candidato = Candidatos.Achar(id);
                    Gravar(a, new
                    {
                        modo = "capturas",
                        sistema,
                        filtro = id,
                        categoria = candidato?.Filtro ?? "nitido",
                        passes = candidato?.Passes ?? 2,
                        rom = Path.GetFileName(a.Texto("rom")),
                        quadroNativo = $"{nucleo.LarguraQuadro}x{nucleo.AlturaQuadro}",
                        aspecto = Math.Round(nucleo.Av.Geometry.AspectRatio, 4),
                        area = $"{lw}x{lh}",
                        carga_ms = filtro is FiltroLibrashader fl ? Math.Round(fl.CargaMs, 1) : 0,
                        gpu_ms_seguido = Resumo(crono.Ms),
                        gpu_disjuntos = crono.Disjuntos,
                        arquivo = Path.GetFileName(arquivo),
                        bytes = new FileInfo(arquivo).Length,
                    });
                }
            }
            D3D11.Liberar(ref ctx);
            SDL_DestroyRenderer(renderer);
            SDL_DestroyWindow(janela);
            return 0;
        }
        finally
        {
            SDL_Quit();
        }
    }

    /// <summary>
    /// (Item 4) O quadro "como na tela" do painel e da saída: ler o alvo (<see cref="LeitorAlvo"/>) e gravar em cada
    /// formato, 40 vezes. A leitura pela SDL (<c>SDL_RenderReadPixels</c>) entra 5 vezes, para comparar.
    /// </summary>
    private static void MedirGravacao(Argumentos a, SDL_Renderer* renderer, SDL_Texture* alvo, nint dispositivo, nint ctx, string sistema, string id)
    {
        var leituraSdl = new Amostras();
        for (var i = 0; i < 5; i++)
        {
            var t0 = Stopwatch.GetTimestamp();
            LerAlvo(renderer, alvo, out _);
            leituraSdl.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
        }
        using var leitor = new LeitorAlvo(renderer, dispositivo, ctx, alvo);
        var gravacao = new GravacaoMedida();
        for (var i = 0; i < 40; i++)
        {
            gravacao.Medir(leitor.Ler(), leitor.Largura, leitor.Altura);
        }
        Gravar(a, new
        {
            modo = "gravacao",
            sistema,
            filtro = id,
            leitura_sdl_ms = Resumo(leituraSdl),
            leitura_espera_gpu_ms = Resumo(leitor.EsperaGpuMs),
            leitura_copia_ms = Resumo(leitor.CopiaMs),
            leitura_ms = Resumo(leitor.TotalMs),
            formatos = gravacao.Resumo(),
        });
    }

    private static SDL_Texture* QuadroDaEtapa(EtapaVideoBancada etapa) => etapa.TexturaQuadro;

    /// <summary>O retângulo central <paramref name="rw"/>×<paramref name="rh"/> (BGRA).</summary>
    internal static byte[] Recortar(byte[] bgra, int w, int h, int rw, int rh)
    {
        (rw, rh) = (Math.Min(rw, w), Math.Min(rh, h));
        var (x0, y0) = ((w - rw) / 2, (h - rh) / 2);
        var r = new byte[rw * rh * 4];
        for (var y = 0; y < rh; y++)
        {
            bgra.AsSpan((((y0 + y) * w) + x0) * 4, rw * 4).CopyTo(r.AsSpan(y * rw * 4));
        }
        return r;
    }

    /// <summary>Lê a textura-alvo (BGRA, linhas contíguas).</summary>
    internal static (int Largura, int Altura) LerAlvo(SDL_Renderer* renderer, SDL_Texture* alvo, out byte[] bgra)
    {
        SDL_SetRenderTarget(renderer, alvo);
        var lida = SDL_RenderReadPixels(renderer, null);
        SDL_SetRenderTarget(renderer, null);
        if (lida == null)
        {
            throw new InvalidOperationException("SDL_RenderReadPixels: " + SDL_GetError());
        }
        var argb = SDL_ConvertSurface(lida, SDL_PixelFormat.SDL_PIXELFORMAT_ARGB8888);
        SDL_DestroySurface(lida);
        try
        {
            var linha = argb->w * 4;
            bgra = new byte[linha * argb->h];
            for (var y = 0; y < argb->h; y++)
            {
                new ReadOnlySpan<byte>((byte*)argb->pixels + (y * argb->pitch), linha).CopyTo(bgra.AsSpan(y * linha));
            }
            return (argb->w, argb->h);
        }
        finally
        {
            SDL_DestroySurface(argb);
        }
    }

    /// <summary>A DLL do <c>--librashader</c> ou a do lado do exe, com ABI e API conferidas (como o Runner de produção).</summary>
    internal static Librashader CarregarLibrashader(Argumentos a) => Librashader.CarregarConferida(a.Texto("librashader") ?? CatalogoFiltros.DllPadrao);

    /// <summary>O filtro do catálogo pelo texto do contrato (<c>crt-curvo</c>...), ou nulo.</summary>
    internal static FiltroId? FiltroDoCatalogo(string id) =>
        CatalogoFiltros.Pastas.FirstOrDefault(p => p.Value == id) is { Value: not null } par ? par.Key : null;

    internal static IFiltroBancada CriarFiltro(string id, SDL_Renderer* renderer, Librashader? libra, string? pastaShaders)
    {
        if (id == "nitido")
        {
            return new FiltroNitido(renderer);
        }
        if (libra is null)
        {
            throw new InvalidOperationException("--librashader é obrigatório para " + id);
        }
        if (FiltroDoCatalogo(id) is { } doCatalogo)
        {
            // T-199: o preset embutido (filtros\<id>\), com os parâmetros escritos nele: o mesmo que o jogo usa.
            var embutido = new FiltroLibrashader(renderer, libra, id, CatalogoFiltros.Preset(CatalogoFiltros.PastaPadrao, doCatalogo), null);
            Log.Info($"[bancada] {id}: preset embutido carregado e cadeia criada em {embutido.CargaMs:0.0} ms");
            return embutido;
        }
        var c = Candidatos.Achar(id) ?? throw new InvalidOperationException($"Candidato desconhecido: {id}");
        if (pastaShaders is null)
        {
            throw new InvalidOperationException("--shaders é obrigatório para o candidato " + id);
        }
        var f = new FiltroLibrashader(renderer, libra, c.Id, Path.Combine(pastaShaders, c.Preset), c.Parametros);
        Log.Info($"[bancada] {c.Id}: preset carregado e cadeia criada em {f.CargaMs:0.0} ms");
        return f;
    }

    /// <summary>Núcleo e jogo com o roteiro de entrada (Start aos 30 e 90 quadros, depois um botão a cada 20).</summary>
    internal static Nucleo AbrirJogo(Argumentos a, out EntradaRoteiro entrada)
    {
        var raiz = Path.Combine(Path.GetTempPath(), "Arkyn", "spike-video");
        var sistema = Directory.CreateDirectory(Path.Combine(raiz, "sistema")).FullName;
        var saves = Directory.CreateDirectory(Path.Combine(raiz, "saves")).FullName;
        var nucleo = Nucleo.Carregar(Obrigatorio(a, "nucleo"), new ConfigNucleo(sistema, saves, a.Opcoes("opcoes"), HzTela: 60));
        try
        {
            if (!nucleo.CarregarJogo(Obrigatorio(a, "rom"), Directory.CreateDirectory(Path.Combine(raiz, "tmp")).FullName))
            {
                throw new InvalidOperationException("O núcleo recusou o jogo.");
            }
            entrada = new EntradaRoteiro();
            nucleo.Entrada = entrada;
            return nucleo;
        }
        catch
        {
            nucleo.Dispose();
            throw;
        }
    }

    internal static string Obrigatorio(Argumentos a, string chave) =>
        a.Texto(chave) ?? throw new InvalidOperationException($"--{chave} é obrigatório.");

    internal static (int, int) Tamanho(string? texto, int w, int h) =>
        texto?.Split('x') is [var l, var al] && int.TryParse(l, out var lw) && int.TryParse(al, out var la) ? (lw, la) : (w, h);

    internal static object Resumo(Amostras s) => new
    {
        n = s.Quantidade,
        p50 = Math.Round(s.P(50), 3),
        p95 = Math.Round(s.P(95), 3),
        p99 = Math.Round(s.P(99), 3),
        max = Math.Round(s.Max, 3),
    };

    internal static void Gravar(Argumentos a, object resultado)
    {
        var linha = JsonSerializer.Serialize(resultado, Json);
        Log.Info("[bancada] resultado " + linha);
        if (a.Texto("resultado") is { } arquivo)
        {
            File.AppendAllText(arquivo, linha + "\n");
        }
    }
}

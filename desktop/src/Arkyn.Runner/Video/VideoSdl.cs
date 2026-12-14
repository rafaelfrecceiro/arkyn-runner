// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Libretro;
using SDL;
using static SDL.SDL3;

namespace Arkyn.Runner.Video;

/// <summary>
/// Janela e apresentação (§6.4): renderer SDL3 D3D11 ou OpenGL com vsync, tela cheia sem borda. O pipeline de
/// vídeo v2 do ADR-020: área (<see cref="AreaJogo"/>) → filtro (<see cref="IFiltroVideo"/>: o <see cref="FiltroNitido"/>,
/// o visual da 0.4.3, ou, desde a T-199, um <see cref="FiltroShader"/> pela librashader) → abertura → HUD → present.
/// </summary>
internal sealed unsafe class VideoSdl : IDisposable
{
    private readonly SDL_Window* _janela;
    private readonly SDL_Renderer* _renderer;
    private SDL_Texture* _texQuadro;
    private bool _gpu;
    private long _numeroQuadroOpenGl;
    private int _wQuadro, _hQuadro;
    private FormatoPixel _formato;

    /// <param name="escondida">(v12, T-194) Com a abertura no pedido: a janela nasce escondida e só aparece no <see cref="Revelar"/>.</param>
    /// <param name="altaDensidade">(T-199) Falso = a janela sem alta densidade (o tamanho pedido em px mesmo com o Windows em
    /// 150%): as amostras dos filtros saem a 1080 linhas em qualquer PC.</param>
    public VideoSdl(bool telaCheia, int larguraJanela, int alturaJanela, bool escondida = false, bool altaDensidade = true, bool openGl = false)
    {
        _filtro = _nitido;
        var flags = (altaDensidade ? SDL_WindowFlags.SDL_WINDOW_HIGH_PIXEL_DENSITY : 0) | (telaCheia ? SDL_WindowFlags.SDL_WINDOW_FULLSCREEN : SDL_WindowFlags.SDL_WINDOW_RESIZABLE);
        if (openGl)
        {
            flags |= SDL_WindowFlags.SDL_WINDOW_OPENGL;
        }
        if (escondida)
        {
            flags |= SDL_WindowFlags.SDL_WINDOW_HIDDEN;
        }
        Escondida = escondida;
        _janela = SDL_CreateWindow("Arkyn", larguraJanela, alturaJanela, flags);
        if (_janela == null)
        {
            throw new FalhaMidiaException("SDL_CreateWindow: " + SDL_GetError());
        }
        _renderer = SDL_CreateRenderer(_janela, openGl ? "opengl" : "direct3d11");
        if (_renderer == null && !openGl)
        {
            // D3D11 é o caminho do produto (ADR-003). Sem ele (driver de vídeo offscreen dos testes, máquina sem
            // D3D11), a SDL escolhe outro, em vez de o jogo nem abrir.
            Log.Aviso("SDL_CreateRenderer(direct3d11): " + SDL_GetError() + " · tentando o renderer padrão");
            _renderer = SDL_CreateRenderer(_janela, (string?)null);
        }
        if (_renderer == null)
        {
            var erro = SDL_GetError();
            SDL_DestroyWindow(_janela);
            throw new FalhaMidiaException($"SDL_CreateRenderer{(openGl ? " (OpenGL)" : "")}: {erro}");
        }
        if (!SDL_SetRenderVSync(_renderer, 1))
        {
            Log.Aviso("Vsync não aceito: " + SDL_GetError());
        }
        if (telaCheia)
        {
            SDL_HideCursor();
        }
        var modo = SDL_GetCurrentDisplayMode(SDL_GetDisplayForWindow(_janela));
        HzTela = modo != null ? modo->refresh_rate : 0;
        Log.Info($"Vídeo: renderer {SDL_GetRendererName(_renderer)}, tela {(modo != null ? $"{modo->w}x{modo->h}" : "?")} a {HzTela:0.###} Hz, {(telaCheia ? "tela cheia sem borda" : "janela")}");
    }

    public double HzTela { get; }

    public VideoOpenGl? OpenGl { get; private set; }

    public void LigarOpenGl(Nucleo nucleo, bool openGl43)
    {
        var pedido = nucleo.PedidoOpenGl!.Value;
        if (openGl43 && pedido.Tipo == ContextoHw.OpenGlCore &&
            (pedido.VersaoMaior < 4 || (pedido.VersaoMaior == 4 && pedido.VersaoMenor < 3)))
        {
            pedido.VersaoMaior = 4;
            pedido.VersaoMenor = 3;
        }
        OpenGl = new VideoOpenGl(_janela, pedido, nucleo.Av.Geometry);
        nucleo.LigarOpenGl(OpenGl);
    }

    /// <summary>Rewind segurado (T-030): os quadros novos sobem um pouco dessaturados (<see cref="Dessaturacao"/>).</summary>
    public bool Dessaturado { get; set; }

    /// <summary>Desenhada por cima do jogo antes de cada present (indicadores no jogo, T-033).</summary>
    public ISobreposicao? Sobreposicao { get; set; }

    private byte[] _quadroDessaturado = [];

    /// <summary>HWND da janela do jogo (vai no evento <c>pronto</c> e serve para voltar à frente).</summary>
    public nint Hwnd => SDL_GetPointerProperty(SDL_GetWindowProperties(_janela), SDL_PROP_WINDOW_WIN32_HWND_POINTER, 0);

    /// <summary>
    /// (v12, T-197) Os ajustes de imagem do sistema (do pedido; com o painel aberto, do comando <c>imagem</c>). Valem no
    /// próximo present e no próximo quadro "como na tela".
    /// </summary>
    public AjustesImagem Ajustes { get; private set; } = AjustesImagem.Padrao;

    private readonly FiltroNitido _nitido = new();
    private IFiltroVideo _filtro;
    private FiltroShader? _shader;
    private FiltroId _pedido = FiltroId.Nitido;
    private Librashader? _libra;
    private string? _falhaLibra;
    public SistemaId? Sistema { get; set; }

    private bool _moldurasCarregadas;
    private MolduraVideo? _molduraHorizontal;
    private MolduraVideo? _molduraVertical;
    private MolduraVideo? _molduraAtiva;
    private RetanguloF _areaMoldura;
    private RetanguloF _destino;
    private RetanguloF _destinoPreparado;
    private bool _preparar;
    private float _aspectoNucleo;

    /// <summary>(T-199) O filtro que está desenhando (o pedido, ou o Nítido quando o pedido não carregou).</summary>
    public FiltroId FiltroAtivo => _filtro.Id;

    /// <summary>(T-199) A pasta dos presets (<c>filtros</c> ao lado do exe; os testes trocam).</summary>
    public string PastaFiltros { get; init; } = CatalogoFiltros.PastaPadrao;

    /// <summary>(T-199) A DLL da librashader (ao lado do exe; <c>ARKYN_LIBRASHADER</c> troca).</summary>
    public string DllLibrashader { get; init; } = CatalogoFiltros.DllPadrao;

    /// <summary>
    /// (T-197, T-199) Troca os ajustes. O filtro novo carrega aqui, na thread do laço: na abertura, antes do
    /// <c>carregado</c> (a janela ainda escondida); no <c>imagem</c>, com o painel aberto. Filtro que não carrega (DLL
    /// ausente, versão errada, backend indisponível, preset com erro) = log de erro + Nítido, e o jogo segue (ADR-020 item 5).
    /// </summary>
    public void DefinirAjustes(AjustesImagem ajustes)
    {
        if (ajustes.Filtro != _pedido)
        {
            TrocarFiltro(ajustes.Filtro);
        }
        if (ajustes.Moldura && !_moldurasCarregadas && Sistema is { } sistema)
        {
            CarregarMolduras(sistema);
            _moldurasCarregadas = true;
        }
        Ajustes = ajustes;
        _preparar = true;
    }

    private void CarregarMolduras(SistemaId sistema)
    {
        var pasta = Path.Combine(AppContext.BaseDirectory, "molduras");
        var nome = sistema.ToString().ToLowerInvariant();
        _molduraHorizontal = MolduraVideo.Carregar(_renderer, pasta, nome);
        if (sistema is SistemaId.Arcade or SistemaId.Mame)
        {
            _molduraVertical = MolduraVideo.Carregar(_renderer, pasta, nome + "-vertical");
        }
    }

    private void TrocarFiltro(FiltroId id)
    {
        _pedido = id;
        _shader?.Dispose();
        _shader = null;
        _filtro = _nitido;
        if (id == FiltroId.Nitido)
        {
            Log.Info("Filtro: Nítido");
            return;
        }
        var preset = CatalogoFiltros.Preset(PastaFiltros, id);
        try
        {
            var libra = LibrashaderDaSessao();
            ICadeiaFiltro cadeia = OpenGl is { } gl
                ? CadeiaLibrashaderGl.Criar(gl, _renderer, libra, preset)
                : CadeiaLibrashader.Criar(_renderer, libra, preset);
            _shader = new FiltroShader(id, cadeia);
            _filtro = _shader;
            Log.Info($"Filtro: {id} ({Path.GetFileName(preset)}) carregado em {_shader.CargaMs:0.0} ms");
        }
        catch (FalhaLibrashaderException ex)
        {
            Log.Erro($"Filtro {id} não carregou ({ex.Message}); fica o Nítido.");
        }
    }

    /// <summary>A DLL, carregada uma vez por sessão; se falhou, falha de novo na hora, sem tentar outra vez.</summary>
    private Librashader LibrashaderDaSessao()
    {
        if (_libra is not null)
        {
            return _libra;
        }
        if (_falhaLibra is not null)
        {
            throw new FalhaLibrashaderException(_falhaLibra);
        }
        try
        {
            _libra = Librashader.CarregarConferida(DllLibrashader);
            Log.Info($"librashader: ABI {_libra.Abi}, API {_libra.Api} ({DllLibrashader})");
            return _libra;
        }
        catch (FalhaLibrashaderException ex)
        {
            _falhaLibra = ex.Message;
            throw;
        }
    }

    /// <summary>
    /// O pipeline do ADR-020, em ordem: o quadro novo sobe para a textura; área; filtro (o passo caro só com quadro novo ou
    /// área nova); a abertura por cima do jogo; o HUD; o present (bloqueia no vsync). O efeito do rebobinar (dessaturar)
    /// entra na subida do quadro, antes do filtro; a moldura (0.8) entra entre o filtro e a abertura.
    /// </summary>
    public void Apresentar(IQuadroNucleo nucleo)
    {
        if (nucleo.QuadroNovo && nucleo.LarguraQuadro > 0)
        {
            if (nucleo is Nucleo { UltimoQuadroOpenGl: true } hw && !Dessaturado)
            {
                GarantirTextura(nucleo.LarguraQuadro, nucleo.AlturaQuadro, nucleo.Formato, gpu: true);
                if (_numeroQuadroOpenGl != hw.NumeroQuadroOpenGl)
                {
                    OpenGl!.CopiarPara(_renderer, _texQuadro, nucleo.LarguraQuadro, nucleo.AlturaQuadro);
                    _numeroQuadroOpenGl = hw.NumeroQuadroOpenGl;
                }
            }
            else
            {
                GarantirTextura(nucleo.LarguraQuadro, nucleo.AlturaQuadro, nucleo.Formato, gpu: false);
                SubirPixels(nucleo);
            }
            nucleo.QuadroNovo = false;
            _preparar = true;
        }
        _aspectoNucleo = nucleo.Aspecto;

        SDL_SetRenderDrawColor(_renderer, 0, 0, 0, 255);
        int w, h;
        SDL_GetRenderOutputSize(_renderer, &w, &h);
        var destino = default(SDL_FRect);
        if (_texQuadro != null)
        {
            Preparar(w, h);
            SDL_RenderClear(_renderer);
            _filtro.Desenhar(_renderer, _destino);
            _molduraAtiva?.Desenhar(_renderer, _areaMoldura);
            destino = new SDL_FRect { x = _destino.X, y = _destino.Y, w = _destino.Largura, h = _destino.Altura };
            Area = AreaJogo.ParaArea(_destino);
        }
        else
        {
            SDL_RenderClear(_renderer);
        }
        DesenharAbertura();
        Sobreposicao?.Desenhar(_renderer, w, h, _filtro.Jogo, destino);
        SDL_RenderPresent(_renderer);
    }

    private void SubirPixels(IQuadroNucleo nucleo)
    {
        var quadro = nucleo.Quadro;
        if (Dessaturado)
        {
            if (_quadroDessaturado.Length < quadro.Length)
            {
                _quadroDessaturado = new byte[quadro.Length];
            }
            Dessaturacao.Aplicar(quadro, _quadroDessaturado, nucleo.Formato);
            quadro = _quadroDessaturado.AsSpan(0, quadro.Length);
        }
        fixed (byte* p = quadro)
        {
            SDL_UpdateTexture(_texQuadro, null, (nint)p, nucleo.LarguraQuadro * nucleo.BytesPorPixel);
        }
    }

    /// <summary>Área e filtro: recalcula o destino e roda o passo caro do filtro só se o quadro ou a área mudaram.</summary>
    private void Preparar(int w, int h)
    {
        _molduraAtiva = null;
        _destino = AreaJogo.Calcular(w, h, _wQuadro, _hQuadro, _aspectoNucleo, Ajustes);
        if (Ajustes.Moldura && (_molduraHorizontal is not null || _molduraVertical is not null)
            && Ajustes.Proporcao != Proporcao.Esticar && JanelaMoldura.TelaCompativel(w, h))
        {
            var aspecto = AreaJogo.ProporcaoEfetiva(_wQuadro, _hQuadro, _aspectoNucleo, Ajustes.Proporcao);
            _molduraAtiva = JanelaMoldura.Compativel(aspecto, JanelaMoldura.AspectoHorizontal) ? _molduraHorizontal
                : JanelaMoldura.Compativel(aspecto, JanelaMoldura.AspectoVertical) ? _molduraVertical : null;
            if (_molduraAtiva is { } moldura)
            {
                _areaMoldura = moldura.Janela.AreaArte(w, h);
                _destino = moldura.Janela.Encaixar(_areaMoldura, _wQuadro, _hQuadro, _aspectoNucleo, Ajustes);
            }
        }
        if (_preparar || _destino != _destinoPreparado)
        {
            var escalaInteira = Ajustes.EscalaInteira && Ajustes.Proporcao != Proporcao.Esticar;
            try
            {
                _filtro.Preparar(_renderer, _texQuadro, _wQuadro, _hQuadro, _destino, escalaInteira);
            }
            catch (FalhaLibrashaderException ex) when (_shader is not null && _filtro == _shader)
            {
                // O preset carregou, mas o quadro falhou (dispositivo perdido, alvo que não cria): Nítido até outro
                // filtro ser pedido.
                Log.Erro($"Filtro {_shader.Id} falhou no quadro ({ex.Message}); fica o Nítido.");
                _shader.Dispose();
                _shader = null;
                _filtro = _nitido;
                _filtro.Preparar(_renderer, _texQuadro, _wQuadro, _hQuadro, _destino, escalaInteira);
            }
            _destinoPreparado = _destino;
            _preparar = false;
        }
    }

    /// <summary>(v12) O retângulo do jogo no último present, em px físicos da janela: vai no <c>painel</c> como <c>area</c>.</summary>
    public Area Area { get; private set; } = new(0, 0, 1, 1);

    /// <summary>
    /// (v25, T-197) O quadro "como na tela" (área e filtro, sem HUD nem abertura) em BMP 32 bits. Só com o jogo parado
    /// (painel, <c>imagem</c>, saída), na thread do laço: desenha a área numa textura do tamanho dela, lê de volta e grava.
    /// Devolve a área do quadro gravado, ou nulo antes do 1º quadro ou se a leitura falhar (com o log).
    /// </summary>
    public Area? GravarComoNaTela(string arquivo, out double msLer, out double msGravar)
    {
        var t0 = Stopwatch.GetTimestamp();
        var t1 = t0;
        var area = LerComoNaTela((pixels, w, h, linha) =>
        {
            t1 = Stopwatch.GetTimestamp();
            QuadroBmp.Gravar(arquivo, pixels, w, h, linha);
        });
        msLer = area is null ? 0 : Stopwatch.GetElapsedTime(t0, t1).TotalMilliseconds;
        msGravar = area is null ? 0 : Stopwatch.GetElapsedTime(t1).TotalMilliseconds;
        return area;
    }

    /// <summary>(T-199) O quadro "como na tela" em BGRA, linhas contíguas (as amostras dos filtros da bancada).</summary>
    internal byte[]? CopiarComoNaTela(out int largura, out int altura)
    {
        byte[]? bgra = null;
        int lw = 0, lh = 0;
        LerComoNaTela((pixels, w, h, linha) =>
        {
            (lw, lh) = (w, h);
            bgra = new byte[w * h * 4];
            for (var y = 0; y < h; y++)
            {
                new ReadOnlySpan<byte>(pixels + (y * linha), w * 4).CopyTo(bgra.AsSpan(y * w * 4));
            }
        });
        (largura, altura) = (lw, lh);
        return bgra;
    }

    internal delegate void UsarPixels(byte* pixels, int largura, int altura, int linha);

    /// <summary>Desenha a área numa textura do tamanho dela, lê de volta (ARGB8888 = BGRA na memória) e passa os pixels.</summary>
    private Area? LerComoNaTela(UsarPixels usar)
    {
        if (_texQuadro == null)
        {
            return null;
        }
        int w, h;
        SDL_GetRenderOutputSize(_renderer, &w, &h);
        Preparar(w, h);
        var area = AreaJogo.ParaArea(_destino);
        var alvo = SDL_CreateTexture(_renderer, SDL_PixelFormat.SDL_PIXELFORMAT_ARGB8888, SDL_TextureAccess.SDL_TEXTUREACCESS_TARGET, area.Largura, area.Altura);
        if (alvo == null)
        {
            Log.Erro("Quadro como na tela: SDL_CreateTexture: " + SDL_GetError());
            return null;
        }
        SDL_Surface* lido = null;
        try
        {
            var anterior = SDL_GetRenderTarget(_renderer);
            SDL_SetRenderTarget(_renderer, alvo);
            SDL_SetRenderDrawColor(_renderer, 0, 0, 0, 255);
            SDL_RenderClear(_renderer);
            _filtro.Desenhar(_renderer, _destino with { X = _destino.X - area.X, Y = _destino.Y - area.Y });
            lido = SDL_RenderReadPixels(_renderer, null);
            SDL_SetRenderTarget(_renderer, anterior);
            if (lido == null)
            {
                Log.Erro("Quadro como na tela: SDL_RenderReadPixels: " + SDL_GetError());
                return null;
            }
            if (lido->format != SDL_PixelFormat.SDL_PIXELFORMAT_ARGB8888 && lido->format != SDL_PixelFormat.SDL_PIXELFORMAT_XRGB8888)
            {
                var convertido = SDL_ConvertSurface(lido, SDL_PixelFormat.SDL_PIXELFORMAT_ARGB8888);
                SDL_DestroySurface(lido);
                lido = convertido;
                if (lido == null)
                {
                    Log.Erro("Quadro como na tela: SDL_ConvertSurface: " + SDL_GetError());
                    return null;
                }
            }
            usar((byte*)lido->pixels, lido->w, lido->h, lido->pitch);
            return area;
        }
        finally
        {
            if (lido != null)
            {
                SDL_DestroySurface(lido);
            }
            SDL_DestroyTexture(alvo);
        }
    }

    private void GarantirTextura(int w, int h, FormatoPixel formato, bool gpu)
    {
        if (_texQuadro != null && w == _wQuadro && h == _hQuadro && formato == _formato && gpu == _gpu)
        {
            return;
        }
        if (_texQuadro != null)
        {
            SDL_DestroyTexture(_texQuadro);
        }
        var fmt = formato switch
        {
            FormatoPixel.Xrgb8888 => SDL_PixelFormat.SDL_PIXELFORMAT_XRGB8888,
            FormatoPixel.Rgb565 => SDL_PixelFormat.SDL_PIXELFORMAT_RGB565,
            _ => SDL_PixelFormat.SDL_PIXELFORMAT_XRGB1555,
        };
        _gpu = gpu;
        _numeroQuadroOpenGl = 0;
        _texQuadro = gpu
            ? SDL_CreateTexture(_renderer, SDL_PixelFormat.SDL_PIXELFORMAT_ARGB8888, SDL_TextureAccess.SDL_TEXTUREACCESS_TARGET, w, h)
            : SDL_CreateTexture(_renderer, fmt, SDL_TextureAccess.SDL_TEXTUREACCESS_STREAMING, w, h);
        if (_texQuadro == null)
        {
            throw new FalhaMidiaException("SDL_CreateTexture: " + SDL_GetError());
        }
        OpenGl?.LimitarMipmaps(_texQuadro);
        SDL_SetTextureBlendMode(_texQuadro, SDL_BlendMode.SDL_BLENDMODE_NONE);
        SDL_SetTextureScaleMode(_texQuadro, SDL_ScaleMode.SDL_SCALEMODE_NEAREST);
        _wQuadro = w;
        _hQuadro = h;
        _formato = formato;
        _preparar = true;
        Log.Info($"Textura do quadro: {w}x{h} {fmt}");
    }

    /// <summary>(T-194) A janela ainda não apareceu (abertura esperando o <c>mostrar</c>).</summary>
    public bool Escondida { get; private set; }

    /// <summary>(T-194) Opacidade da imagem da abertura por cima do jogo (0 = só o jogo).</summary>
    public float AlfaAbertura { get; set; }

    private SDL_Texture* _texAbertura;
    private bool _aberturaDoPreto;
    private bool _cloak;

    /// <summary>
    /// (T-194) O que cobre o jogo na fusão: a captura da WebView (decodificada no <see cref="ImagemAbertura"/>) ou, sem ela,
    /// o preto. Opaca: a textura usa o blend comum, com a opacidade pelo alpha mod.
    /// </summary>
    public void DefinirAbertura(ImagemAbertura? imagem)
    {
        SoltarAbertura();
        AlfaAbertura = 1f;
        if (imagem is null)
        {
            _aberturaDoPreto = true;
            return;
        }
        _texAbertura = SDL_CreateTexture(_renderer, SDL_PixelFormat.SDL_PIXELFORMAT_ARGB8888, SDL_TextureAccess.SDL_TEXTUREACCESS_STATIC, imagem.Largura, imagem.Altura);
        if (_texAbertura == null)
        {
            Log.Aviso("Abertura: SDL_CreateTexture da imagem: " + SDL_GetError() + " · a fusão parte do preto.");
            _aberturaDoPreto = true;
            return;
        }
        fixed (byte* p = imagem.Pixels)
        {
            SDL_UpdateTexture(_texAbertura, null, (nint)p, imagem.Largura * 4);
        }
        SDL_SetTextureBlendMode(_texAbertura, SDL_BlendMode.SDL_BLENDMODE_BLEND);
        SDL_SetTextureScaleMode(_texAbertura, SDL_ScaleMode.SDL_SCALEMODE_LINEAR);
    }

    /// <summary>A fusão acabou: solta a textura (~8 MB numa tela de 1080p).</summary>
    public void SoltarAbertura()
    {
        if (_texAbertura != null)
        {
            SDL_DestroyTexture(_texAbertura);
            _texAbertura = null;
        }
        _aberturaDoPreto = false;
        AlfaAbertura = 0f;
    }

    private void DesenharAbertura()
    {
        if (AlfaAbertura <= 0f)
        {
            return;
        }
        if (_texAbertura != null)
        {
            SDL_SetTextureAlphaModFloat(_texAbertura, AlfaAbertura);
            SDL_RenderTexture(_renderer, _texAbertura, null, null); // a captura é da tela inteira: estica na saída
        }
        else if (_aberturaDoPreto)
        {
            SDL_SetRenderDrawBlendMode(_renderer, SDL_BlendMode.SDL_BLENDMODE_BLEND);
            SDL_SetRenderDrawColorFloat(_renderer, 0f, 0f, 0f, AlfaAbertura);
            SDL_RenderFillRect(_renderer, null);
            SDL_SetRenderDrawBlendMode(_renderer, SDL_BlendMode.SDL_BLENDMODE_NONE);
        }
    }

    /// <summary>
    /// (T-194) Mostra a janela escondida em cloak do DWM (B-005): ela existe e ganha o tamanho da tela cheia, mas ninguém a
    /// vê até o <see cref="ConcluirRevelacao"/>, depois do 1º present com a imagem.
    /// </summary>
    public void Revelar()
    {
        if (!Escondida)
        {
            return;
        }
        _cloak = JanelaDwm.Cloak(Hwnd, esconder: true);
        if (!_cloak)
        {
            Log.Aviso("Abertura: o DWM recusou o cloak; a janela aparece sem ele.");
        }
        // Sem ativar ao mostrar: em cloak, o Windows não a trata como tela cheia e a barra de tarefas ficava por cima
        // dela. Quem ativa é o SetForegroundWindow do Mostrado, depois do cloak sair (a barra some como sempre).
        SDL_SetHint(SDL_HINT_WINDOW_ACTIVATE_WHEN_SHOWN, "0");
        SDL_ShowWindow(_janela);
        SDL_PumpEvents(); // a tela cheia aplicada no mostrar já chega ao renderer antes do 1º present
        Escondida = false;
    }

    /// <summary>Depois do 1º present à vista: espera a composição e tira o cloak.</summary>
    public void ConcluirRevelacao()
    {
        if (!_cloak)
        {
            return;
        }
        _cloak = false;
        JanelaDwm.EsperarComposicao();
        JanelaDwm.Cloak(Hwnd, esconder: false);
    }

    public void Mostrar()
    {
        if (Escondida)
        {
            if (!SDL_ShowWindow(_janela))
            {
                throw new FalhaMidiaException("SDL_ShowWindow: " + SDL_GetError());
            }
            Escondida = false;
        }
    }

    public void Dispose()
    {
        SoltarAbertura();
        _shader?.Dispose(); // a cadeia sai antes do renderer (usa o dispositivo dele); a DLL, depois de tudo
        _shader = null;
        _nitido.Dispose();
        _molduraHorizontal?.Dispose();
        _molduraVertical?.Dispose();
        if (_texQuadro != null)
        {
            SDL_DestroyTexture(_texQuadro);
        }
        OpenGl?.Dispose();
        SDL_DestroyRenderer(_renderer);
        SDL_DestroyWindow(_janela);
        _libra?.Dispose();
    }
}

/// <summary>(T-199) O quadro do núcleo como o vídeo o lê (o <see cref="Nucleo"/>; nos testes, um quadro sintético).</summary>
internal interface IQuadroNucleo
{
    /// <summary>Chegou quadro desde o último present (o vídeo baixa depois de subir).</summary>
    bool QuadroNovo { get; set; }

    int LarguraQuadro { get; }

    int AlturaQuadro { get; }

    int BytesPorPixel { get; }

    FormatoPixel Formato { get; }

    ReadOnlySpan<byte> Quadro { get; }

    /// <summary>A proporção que o núcleo informa (<c>aspect_ratio</c> da geometria; 0 = largura/altura).</summary>
    float Aspecto { get; }
}

/// <summary>Falha de vídeo ou áudio da SDL (código de saída 14).</summary>
internal sealed class FalhaMidiaException(string mensagem) : Exception(mensagem);

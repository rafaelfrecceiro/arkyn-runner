// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using System.Globalization;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Laco;
using Arkyn.Runner.Video;
using SDL;
using static SDL.SDL3;
using EntradaAtalho = Arkyn.Core.Contrato.Ponte.Entrada;

namespace Arkyn.Runner.Hud;

/// <summary>
/// Decide quando a pílula precisa ser redesenhada (T-033): só quando o <see cref="EstadoHud"/> muda e há pílula a
/// mostrar. Puro, para o teste contar os redesenhos de um rewind ou de uma aceleração inteiros.
/// </summary>
internal sealed class ControleRedesenho
{
    public EstadoHud Atual { get; private set; } = EstadoHud.Nenhum;

    public int Redesenhos { get; private set; }

    /// <summary>Verdadeiro = o estado mudou para uma pílula visível (redesenhar e reenviar a textura).</summary>
    public bool Mudou(EstadoHud novo)
    {
        if (novo == Atual)
        {
            return false;
        }
        Atual = novo;
        if (novo.Indicador == Indicador.Nenhum)
        {
            return false;
        }
        Redesenhos++;
        return true;
    }
}

/// <summary>
/// Indicadores no jogo (§6.4, T-033): a pílula Voltando (M1), ou (v7, T-096) a de aviso de uma
/// função da central (<see cref="AvisosHud"/>), desenhada pela
/// <see cref="PilulaSkia"/> numa textura SDL e composta por cima do jogo a cada present (<see cref="ISobreposicao"/>).
/// O laço informa o estado com <see cref="Atualizar"/>; o SkiaSharp e o envio da textura só rodam quando o estado
/// muda (<see cref="ControleRedesenho"/>). O desfoque do jogo atrás do vidro é composição na GPU a cada quadro
/// (<see cref="FundoVidro"/>). Se uma textura falhar, o jogo segue sem a pílula (ou sem o desfoque).
/// (T-104) A cola de atalhos (<see cref="RegrasCola"/>, <see cref="ColaSkia"/>, <see cref="TempoCola"/>) vem no alto à
/// direita, por baixo da pílula, com a textura redesenhada só quando a montagem muda e a opacidade e a translação
/// compostas a cada quadro. (v20, T-162) O acelerar ligado aparece no chip de vidro do alto à esquerda
/// (<see cref="IndicadorAcelerarSkia"/>, V1 da T-161), redesenhado só quando a velocidade ou a saída mudam, com a
/// opacidade (<see cref="IndicadorAcelerar"/>) composta a cada quadro na textura e no desfoque. Nada disso entra na
/// captura (F8) nem na miniatura do slot, que usam o quadro do núcleo.
/// </summary>
internal sealed unsafe class HudJogo : ISobreposicao, IDisposable
{
    private readonly PilulaSkia _pilula;
    private readonly ControleRedesenho _controle = new();
    private readonly FotoHud? _foto = FotoHud.DoAmbiente();
    private readonly FundoVidro _fundo = new();
    private readonly Stopwatch _sw = new();
    private readonly Amostras _tempos = new(4096);
    private SDL_Texture* _textura;
    private int _texLargura, _texAltura;
    private ImagemPilula _imagem;
    private bool _desligado;

    private bool _voltando, _acelerando;
    private double _segundosNoAnel, _segundosAlvo;
    private int _velocidade;
    private Aviso? _aviso;
    private long _serieAviso;
    private double? _segundosAteMarca; // T-134
    private bool _podeSoltar; // T-134
    private readonly IReadOnlyList<EntradaAtalho>?[] _comboRebobinar = new IReadOnlyList<EntradaAtalho>?[2]; // T-134, por origem
    private readonly bool[] _comboResolvido = new bool[2];

    // Cola de atalhos (T-104).
    private readonly Stopwatch _relogio = Stopwatch.StartNew();
    private readonly ColaSkia _cola = new();
    private readonly TempoCola _tempoCola = new();
    private readonly FundoVidro _fundoCola = new();
    private TexturaHud _texCola = new("cola");
    private TexturaHud _texColaAnterior = new("cola");
    private (OrigemEntrada Origem, int Velocidade, int Altura) _chaveCola;
    private bool _colaVazia = true, _colaFalhou, _colaNaTela;
    private int _velocidadePainel = 1;
    private bool _controleConectado;

    // Indicador do acelerar (T-162).
    private readonly IndicadorAcelerar _tempoChip = new();
    private readonly IndicadorAcelerarSkia _chip = new();
    private readonly FundoVidro _fundoChip = new();
    private readonly TexturaHud _texChip = new("indicador do acelerar");
    private (int Velocidade, int Altura) _chaveChip;
    private bool _chipFalhou;
    private double _voltaDoPainel = double.NegativeInfinity;

    public HudJogo(VideoSdl video)
    {
        var sw = Stopwatch.StartNew();
        _pilula = new PilulaSkia();
        video.Sobreposicao = this;
        Log.Info(string.Create(CultureInfo.InvariantCulture, $"HUD: pílula pronta (Sora {_pilula.Peso:0}) em {sw.Elapsed.TotalMilliseconds:0.0} ms."));
        // O primeiro desenho do SkiaSharp (JIT, glifos) sai do caminho do primeiro aperto de M1/M2, sem atrasar a abertura.
        _ = Task.Run(Aquecer);
    }

    /// <summary>Redesenhos com o SkiaSharp desde o começo (o teste e o log conferem que não é por quadro).</summary>
    public int Redesenhos => _controle.Redesenhos;

    /// <summary>(v7, T-096) As pílulas de aviso das funções da central; nulo = sem avisos.</summary>
    public AvisosHud? Avisos { get; set; }

    /// <summary>(T-104) Controles e recursos da sessão para a cola de atalhos; nulo = sem cola.</summary>
    public ConfigCola? Cola { get; set; }

    /// <summary>(T-104) A última entrada recebida (o laço avisa a cada tecla ou botão).</summary>
    public OrigemCola Origem { get; } = new();

    /// <summary>(T-104) Montagens da cola desde o começo (o log confere que não é por quadro).</summary>
    public int MontagensCola { get; private set; }

    /// <summary>(T-104) Entrar no jogo (1º quadro mostrado) ou voltar do painel: a cola entra por 5 s.</summary>
    public void MostrarCola() => _tempoCola.Comecar(_relogio.Elapsed.TotalSeconds);

    /// <summary>(T-162) Redesenhos do chip do acelerar desde o começo (o log confere que não é por quadro).</summary>
    public int RedesenhosChip { get; private set; }

    /// <summary>(T-104, T-162) Voltou do painel: a cola entra de novo, e o chip, se o acelerar religou (T-163), acende junto.</summary>
    public void VoltouDoPainel()
    {
        MostrarCola();
        _tempoChip.Esconder();
        _voltaDoPainel = _relogio.Elapsed.TotalSeconds;
    }

    /// <summary>(T-104) O painel abriu: a cola some na hora.</summary>
    public void EsconderCola() => _tempoCola.Esconder();

    /// <summary>Uma vez por volta do laço, antes do present: o que a pílula deve mostrar.</summary>
    /// <param name="velocidadePainel">(T-104) A velocidade do painel ("Acelerar 4×" na cola).</param>
    /// <param name="controleConectado">(T-104) Antes de qualquer entrada, a cola mostra o controle se houver um.</param>
    public void Atualizar(RewindNoLaco? rewind, Aceleracao aceleracao, int velocidadePainel = 1, bool controleConectado = false)
    {
        _velocidadePainel = velocidadePainel;
        _controleConectado = controleConectado;
        _voltando = rewind is { Voltando: true };
        _segundosNoAnel = _voltando ? rewind!.SegundosNoAnel : 0;
        _segundosAlvo = rewind?.SegundosAlvo ?? 0;
        _acelerando = aceleracao.Ativa;
        _velocidade = aceleracao.Velocidade;
        _aviso = Avisos?.Atual;
        _serieAviso = Avisos?.Serie ?? 0;
        _segundosAteMarca = _voltando ? rewind!.SegundosAteMarca : null;
        _podeSoltar = _voltando && rewind!.PassouDaMarca();
    }

    /// <summary>
    /// (T-134) O atalho do rebobinar para o "Segure … para desfazer", na origem da última entrada (os glifos do controle
    /// ou as teclas, como a cola); sem atalho nessa origem, o da outra. Vem do mapa de atalhos da sessão, nunca fixo, e
    /// é resolvido uma vez por origem (a mesma lista: o <see cref="EstadoHud"/> compara por referência). Nulo = sem cola
    /// configurada, sem rewind no sistema ou sem atalho nenhum: a pílula fica só com o texto.
    /// </summary>
    internal IReadOnlyList<EntradaAtalho>? ComboRebobinar(OrigemEntrada origem)
    {
        var i = (int)origem;
        if (!_comboResolvido[i])
        {
            _comboResolvido[i] = true;
            if (Cola is { Recursos.Rewind: true } config)
            {
                var lista = config.Controles.Atalhos(FuncaoControle.Rewind);
                var outra = origem == OrigemEntrada.Teclado ? OrigemEntrada.Controle : OrigemEntrada.Teclado;
                _comboRebobinar[i] = RegrasCola.Escolher(lista, origem) ?? RegrasCola.Escolher(lista, outra);
            }
        }
        return _comboRebobinar[i];
    }

    public void Desenhar(SDL_Renderer* renderer, int largura, int altura, SDL_Texture* jogo, SDL_FRect destinoJogo)
    {
        if (_desligado)
        {
            return;
        }
        var agora = _relogio.Elapsed.TotalSeconds;
        var combo = _aviso is { Desfazer: true } ? ComboRebobinar(Origem.Atual(_controleConectado)) : null;
        var e = EstadoHud.Calcular(_voltando, _segundosNoAnel, _segundosAlvo, altura, _aviso, combo, _segundosAteMarca, _podeSoltar);
        _tempoCola.ObservarPilula(e.Indicador, _serieAviso, agora); // uma pílula nova esconde a cola (T-104)
        var colaParada = DesenharCola(renderer, largura, altura, jogo, destinoJogo, agora);
        var chip = DesenharChip(renderer, altura, jogo, destinoJogo, agora);
        if (DesenharPilula(renderer, largura, jogo, destinoJogo, e))
        {
            _foto?.Talvez(renderer, e.Indicador, largura, altura, TextoFoto(e));
        }
        else if (chip && _tempoChip.EmRepouso(agora))
        {
            _foto?.Nomeada(renderer, "hud-acelerando", largura, altura); // o repouso, como as referências v1-chip/*.png
        }
        else if (chip && _tempoChip.AcesoParado(agora))
        {
            var naVolta = colaParada && agora - _voltaDoPainel < IndicadorAcelerar.SubidaS + IndicadorAcelerar.AcesoS;
            _foto?.Nomeada(renderer, naVolta ? "hud-acelerando-volta-do-painel" : "hud-acelerando-aceso", largura, altura);
        }
        else if (colaParada)
        {
            _foto?.Cola(renderer, _chaveCola.Origem, largura, altura);
        }
    }

    /// <summary>
    /// (T-162) O chip do acelerar no alto à esquerda: a textura sai do SkiaSharp só quando a velocidade ou a altura da
    /// saída mudam; a opacidade do momento modula a textura e o desfoque daquela caixa. Verdadeiro = está na tela.
    /// </summary>
    private bool DesenharChip(SDL_Renderer* renderer, int altura, SDL_Texture* jogo, SDL_FRect destinoJogo, double agora)
    {
        _tempoChip.Observar(_acelerando, _velocidade, agora);
        var q = _tempoChip.Quadro(agora);
        if (!q.Visivel || _chipFalhou || altura <= 0 || q.Velocidade <= 0)
        {
            return false;
        }
        var chave = (q.Velocidade, altura);
        if (chave != _chaveChip || !_texChip.Pronta)
        {
            _sw.Restart();
            if (!_texChip.Enviar(renderer, _chip.Desenhar(q.Velocidade, altura)))
            {
                _chipFalhou = true;
                return false;
            }
            _chaveChip = chave;
            RedesenhosChip++;
            _tempos.Add(_sw.Elapsed.TotalMilliseconds);
        }
        var img = _texChip.Imagem;
        var (x, y) = IndicadorAcelerarSkia.Posicao(altura);
        var op = (float)q.Opacidade;
        var caixa = new SDL_FRect { x = x, y = y, w = img.PilulaLargura, h = img.PilulaAltura };
        _fundoChip.Desenhar(renderer, jogo, destinoJogo, caixa, altura / EstadoHud.AlturaProjeto, op);
        _texChip.Desenhar(renderer, x - img.PilulaX, y - img.PilulaY, op);
        return true;
    }

    /// <summary>
    /// (T-134) O nome da foto do <see cref="FotoHud"/>: o desfazer sai por origem
    /// (<c>hud-aviso-slot-3-carregado-desfazer-controle.png</c>) e a barra com a marca, à parte (<c>hud-voltando-marca.png</c>).
    /// </summary>
    internal static string? TextoFoto(EstadoHud e) => e.Indicador switch
    {
        Indicador.Aviso when e.Combo is { } c => $"{e.Texto} desfazer {(c.All(x => x.Tipo == TipoEntrada.Tecla) ? "teclado" : "controle")}",
        Indicador.Voltando when e.MarcaPx >= 0 => "marca",
        _ => e.Texto,
    };

    private bool DesenharPilula(SDL_Renderer* renderer, int largura, SDL_Texture* jogo, SDL_FRect destinoJogo, EstadoHud e)
    {
        if (_controle.Mudou(e) && !Redesenhar(renderer, e))
        {
            return false;
        }
        if (_controle.Atual.Indicador == Indicador.Nenhum || _textura == null)
        {
            return false;
        }
        var (x, y) = _imagem.Posicao(largura, e.Escala);
        var pilula = new SDL_FRect { x = x + _imagem.PilulaX, y = y + _imagem.PilulaY, w = _imagem.PilulaLargura, h = _imagem.PilulaAltura };
        _fundo.Desenhar(renderer, jogo, destinoJogo, pilula, e.Escala);
        var origem = new SDL_FRect { x = 0, y = 0, w = _imagem.Largura, h = _imagem.Altura };
        var destino = new SDL_FRect { x = x, y = y, w = _imagem.Largura, h = _imagem.Altura };
        SDL_RenderTexture(renderer, _textura, &origem, &destino);
        return true;
    }

    /// <summary>
    /// (T-104) A cola no alto à direita: remonta e redesenha só quando a origem, a velocidade ou a saída mudam; a
    /// troca de origem com a cola na tela faz o fade de 120 ms entre o conteúdo velho e o novo, ancorados à direita.
    /// Devolve verdadeiro quando ela está parada na tela (a hora da foto).
    /// </summary>
    private bool DesenharCola(SDL_Renderer* renderer, int largura, int altura, SDL_Texture* jogo, SDL_FRect destinoJogo, double agora)
    {
        if (Cola is not { } config || _colaFalhou || altura <= 0)
        {
            return false;
        }
        var q = _tempoCola.Quadro(agora);
        if (!q.Visivel)
        {
            _colaNaTela = false;
            return false;
        }
        var k = (float)(altura / EstadoHud.AlturaProjeto);
        var chave = (Origem.Atual(_controleConectado), _velocidadePainel, altura);
        if (chave != _chaveCola)
        {
            var troca = _colaNaTela && !_colaVazia && _texCola.Pronta && _chaveCola.Altura == altura && _chaveCola.Velocidade == _velocidadePainel;
            if (troca)
            {
                (_texCola, _texColaAnterior) = (_texColaAnterior, _texCola);
                _tempoCola.Trocar(agora);
                q = _tempoCola.Quadro(agora);
            }
            _chaveCola = chave;
            var m = RegrasCola.Montar(RegrasCola.Itens(config.Controles, chave.Item1, _velocidadePainel, config.Recursos), _cola.Medir, k);
            MontagensCola++;
            _colaVazia = m.EhVazia;
            if (!_colaVazia && !_texCola.Enviar(renderer, _cola.Desenhar(m, k)))
            {
                _colaFalhou = true;
                return false;
            }
        }
        if (_colaVazia)
        {
            return false;
        }
        var op = (float)q.Opacidade;
        var dy = (float)(q.Y * k);
        var margem = MathF.Round(MedidasCola.MargemD * k);
        var topo = MathF.Round(MedidasCola.Topo * k);
        var img = _texCola.Imagem;
        var caixa = new SDL_FRect { x = largura - margem - img.PilulaLargura, y = topo + dy, w = img.PilulaLargura, h = img.PilulaAltura };
        _fundoCola.Desenhar(renderer, jogo, destinoJogo, caixa, k, op);
        if (q.Troca < 1 && _texColaAnterior.Pronta)
        {
            var velha = _texColaAnterior.Imagem;
            _texColaAnterior.Desenhar(renderer, largura - margem - velha.PilulaLargura - velha.PilulaX, topo + dy - velha.PilulaY, op * (1 - (float)q.Troca));
            _texCola.Desenhar(renderer, caixa.x - img.PilulaX, caixa.y - img.PilulaY, op * (float)q.Troca);
        }
        else
        {
            _texCola.Desenhar(renderer, caixa.x - img.PilulaX, caixa.y - img.PilulaY, op);
        }
        _colaNaTela = true;
        return q.Parada;
    }

    private bool Redesenhar(SDL_Renderer* renderer, EstadoHud e)
    {
        _sw.Restart();
        var img = _pilula.Desenhar(e);
        if (img.Largura > _texLargura || img.Altura > _texAltura)
        {
            if (_textura != null)
            {
                SDL_DestroyTexture(_textura);
            }
            _texLargura = Math.Max(img.Largura, _texLargura);
            _texAltura = Math.Max(img.Altura, _texAltura);
            // BGRA na memória = ARGB8888 da SDL; o SkiaSharp entrega alfa pré-multiplicado.
            _textura = SDL_CreateTexture(renderer, SDL_PixelFormat.SDL_PIXELFORMAT_ARGB8888, SDL_TextureAccess.SDL_TEXTUREACCESS_STREAMING, _texLargura, _texAltura);
            if (_textura == null)
            {
                Log.Aviso("HUD: textura da pílula não criada (" + SDL_GetError() + "); o jogo segue sem os indicadores.");
                _desligado = true;
                return false;
            }
            SDL_SetTextureBlendMode(_textura, SDL_BlendMode.SDL_BLENDMODE_BLEND_PREMULTIPLIED);
            SDL_SetTextureScaleMode(_textura, SDL_ScaleMode.SDL_SCALEMODE_NEAREST); // 1:1 em pixel inteiro
        }
        var area = new SDL_Rect { x = 0, y = 0, w = img.Largura, h = img.Altura };
        SDL_UpdateTexture(_textura, &area, img.Pixels, img.Passo);
        _imagem = img;
        _tempos.Add(_sw.Elapsed.TotalMilliseconds);
        return true;
    }

    private static void Aquecer()
    {
        try
        {
            using var p = new PilulaSkia();
            p.Desenhar(new EstadoHud(Indicador.Voltando, 30, 260, 1080));
            using var chip = new IndicadorAcelerarSkia();
            chip.Desenhar(12, 1080);
        }
        catch (Exception ex)
        {
            Log.Aviso("HUD: aquecimento falhou: " + ex.Message);
        }
    }

    public void Dispose()
    {
        if (MontagensCola > 0)
        {
            Log.Info($"HUD: cola de atalhos montada {MontagensCola} vez(es).");
        }
        if (RedesenhosChip > 0)
        {
            Log.Info($"HUD: indicador do acelerar redesenhado {RedesenhosChip} vez(es).");
        }
        _texChip.Dispose();
        _fundoChip.Dispose();
        _chip.Dispose();
        _texCola.Dispose();
        _texColaAnterior.Dispose();
        _fundoCola.Dispose();
        _cola.Dispose();
        if (_controle.Redesenhos > 0)
        {
            Log.Info($"HUD: {_controle.Redesenhos} redesenho(s) da pílula; tempo por redesenho (SkiaSharp + textura, ms) {_tempos.Resumo("0.00")}");
        }
        if (_textura != null)
        {
            SDL_DestroyTexture(_textura);
            _textura = null;
        }
        _fundo.Dispose();
        _pilula.Dispose();
    }
}

/// <summary>(T-104) Controles da sessão (o pedido, ou o padrão de fábrica) e os recursos do sistema, para a cola.</summary>
internal sealed record ConfigCola(Controles Controles, RecursosCola Recursos);

/// <summary>
/// (T-104) Textura SDL de uma imagem do SkiaSharp (BGRA pré-multiplicado = <c>ARGB8888</c> + blend pré-multiplicado),
/// que só cresce, composta com uma opacidade (cor e alfa multiplicados, como pede o pré-multiplicado).
/// </summary>
internal sealed unsafe class TexturaHud(string nome) : IDisposable
{
    private SDL_Texture* _textura;
    private int _largura, _altura;

    /// <summary>A última imagem enviada (só as medidas valem: os pixels são do buffer do desenhista).</summary>
    public ImagemPilula Imagem { get; private set; }

    public bool Pronta => _textura != null && !Imagem.EhVazia;

    public bool Enviar(SDL_Renderer* renderer, ImagemPilula img)
    {
        if (img.EhVazia)
        {
            Imagem = img;
            return true;
        }
        if (img.Largura > _largura || img.Altura > _altura)
        {
            if (_textura != null)
            {
                SDL_DestroyTexture(_textura);
            }
            _largura = Math.Max(img.Largura, _largura);
            _altura = Math.Max(img.Altura, _altura);
            _textura = SDL_CreateTexture(renderer, SDL_PixelFormat.SDL_PIXELFORMAT_ARGB8888, SDL_TextureAccess.SDL_TEXTUREACCESS_STREAMING, _largura, _altura);
            if (_textura == null)
            {
                Log.Aviso($"HUD: textura da {nome} não criada ({SDL_GetError()}); o jogo segue sem ela.");
                return false;
            }
            SDL_SetTextureBlendMode(_textura, SDL_BlendMode.SDL_BLENDMODE_BLEND_PREMULTIPLIED);
            SDL_SetTextureScaleMode(_textura, SDL_ScaleMode.SDL_SCALEMODE_NEAREST);
        }
        var area = new SDL_Rect { x = 0, y = 0, w = img.Largura, h = img.Altura };
        SDL_UpdateTexture(_textura, &area, img.Pixels, img.Passo);
        Imagem = img;
        return true;
    }

    /// <summary>Compõe a imagem com o canto em (x, y), que pode ser fracionário (a translação da entrada).</summary>
    public void Desenhar(SDL_Renderer* renderer, float x, float y, float opacidade)
    {
        if (!Pronta || opacidade <= 0)
        {
            return;
        }
        var a = Math.Min(1, opacidade);
        SDL_SetTextureColorModFloat(_textura, a, a, a); // pré-multiplicado: a cor escurece junto com o alfa
        SDL_SetTextureAlphaModFloat(_textura, a);
        var origem = new SDL_FRect { x = 0, y = 0, w = Imagem.Largura, h = Imagem.Altura };
        var destino = new SDL_FRect { x = x, y = y, w = Imagem.Largura, h = Imagem.Altura };
        SDL_RenderTexture(renderer, _textura, &origem, &destino);
    }

    public void Dispose()
    {
        if (_textura != null)
        {
            SDL_DestroyTexture(_textura);
            _textura = null;
        }
    }
}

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
/// (T-201) As pílulas entram, saem, trocam e pulsam (<see cref="MovimentoPilula"/>) só pela posição e pela opacidade das
/// texturas prontas: a que sai fica na textura anterior, e o ícone das falhas tem textura própria para o pulso. No salvar
/// e no carregar de um slot, a miniatura do slot vai no lugar do ícone.
/// </summary>
internal sealed unsafe class HudJogo : ISobreposicao, IDisposable
{
    private readonly PilulaSkia _pilula;
    private readonly VinhetaRebobinar _vinheta = new();
    private readonly ControleRedesenho _controle = new();
    private readonly MovimentoPilula _movimento = new();
    private readonly FotoHud? _foto = FotoHud.DoAmbiente();
    private readonly Stopwatch _sw = new();
    private readonly Amostras _tempos = new(4096);
    private PilulaNaTela _atual = new();
    private PilulaNaTela _anterior = new();
    private int _redesenhos;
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
    public int Redesenhos => _redesenhos;

    /// <summary>(T-201) Animações reduzidas: as pílulas entram e saem só por opacidade, sem pulso.</summary>
    public bool AnimacoesReduzidas
    {
        get => _movimento.Reduzidas;
        set => _movimento.Reduzidas = value;
    }

    /// <summary>(T-201, <c>--vitrine-movimento</c>) Um relógio no lugar do de verdade (o HUD e os avisos andam nele).</summary>
    public Func<double>? RelogioDeTeste { get; set; }

    /// <summary>(T-201, <c>--vitrine-movimento</c>) A foto deste quadro no <c>ARKYN_FOTO_HUD</c>, pelo nome (sem extensão).</summary>
    public string? FotoNoQuadro { get; set; }

    /// <summary>Segundos do relógio do HUD: o das animações e o dos avisos (<see cref="AvisosHud"/>).</summary>
    public double Agora() => RelogioDeTeste?.Invoke() ?? _relogio.Elapsed.TotalSeconds;

    /// <summary>(v7, T-096) As pílulas de aviso das funções da central; nulo = sem avisos.</summary>
    public AvisosHud? Avisos { get; set; }

    /// <summary>(T-104) Controles e recursos da sessão para a cola de atalhos; nulo = sem cola.</summary>
    public ConfigCola? Cola { get; set; }

    /// <summary>(T-104) A última entrada recebida (o laço avisa a cada tecla ou botão).</summary>
    public OrigemCola Origem { get; } = new();

    /// <summary>(T-104) Montagens da cola desde o começo (o log confere que não é por quadro).</summary>
    public int MontagensCola { get; private set; }

    /// <summary>(T-104) Entrar no jogo (1º quadro mostrado) ou voltar do painel: a cola entra por 5 s.</summary>
    public void MostrarCola() => _tempoCola.Comecar(Agora());

    /// <summary>(T-162) Redesenhos do chip do acelerar desde o começo (o log confere que não é por quadro).</summary>
    public int RedesenhosChip { get; private set; }

    /// <summary>(T-104, T-162) Voltou do painel: a cola entra de novo, e o chip, se o acelerar religou (T-163), acende junto.</summary>
    public void VoltouDoPainel()
    {
        MostrarCola();
        _tempoChip.Esconder();
        _voltaDoPainel = Agora();
    }

    /// <summary>(T-104) O painel abriu: a cola some na hora. (T-201) As pílulas também, sem a saída.</summary>
    public void EsconderCola()
    {
        _tempoCola.Esconder();
        _movimento.Esconder();
    }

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
        if (_voltando)
        {
            _vinheta.Desenhar(renderer, destinoJogo);
        }
        var agora = Agora();
        var combo = _aviso is { Desfazer: true } ? ComboRebobinar(Origem.Atual(_controleConectado)) : null;
        var e = EstadoHud.Calcular(_voltando, _segundosNoAnel, _segundosAlvo, altura, _aviso, combo, _segundosAteMarca, _podeSoltar);
        _tempoCola.ObservarPilula(e.Indicador, _serieAviso, agora); // uma pílula nova esconde a cola (T-104)
        var colaParada = DesenharCola(renderer, largura, altura, jogo, destinoJogo, agora);
        var chip = DesenharChip(renderer, altura, jogo, destinoJogo, agora);
        if (FotoNoQuadro is { } pedida)
        {
            DesenharPilula(renderer, largura, jogo, destinoJogo, e, agora);
            _foto?.Nomeada(renderer, pedida, largura, altura);
            FotoNoQuadro = null;
        }
        else if (DesenharPilula(renderer, largura, jogo, destinoJogo, e, agora))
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

    /// <summary>
    /// (T-201) A identidade da pílula para o movimento: o mesmo indicador (e, nos avisos, a mesma série) é a mesma pílula,
    /// mesmo que o conteúdo mude (os segundos do Rebobinando, o combo do desfazer); outra identidade é entrada ou troca.
    /// </summary>
    internal static long Chave(EstadoHud e, long serieAviso) => e.Indicador switch
    {
        Indicador.Nenhum => 0,
        Indicador.Aviso => 3 + (4 * serieAviso),
        _ => (long)e.Indicador,
    };

    /// <summary>(T-201) Pulsam as falhas e os alertas (o triângulo); o sucesso, não.</summary>
    internal static bool Pulsa(EstadoHud e) => e.Indicador == Indicador.Aviso && e.Icone is IconeAviso.Falha or IconeAviso.Alerta;

    /// <summary>
    /// A pílula do alto: redesenha só quando o estado muda (ou entra uma nova na textura livre) e compõe, a cada quadro,
    /// a atual e a que sai com a posição e a opacidade do <see cref="MovimentoPilula"/>. Verdadeiro = a atual está parada
    /// na tela, sem outra saindo (a hora da foto).
    /// </summary>
    private bool DesenharPilula(SDL_Renderer* renderer, int largura, SDL_Texture* jogo, SDL_FRect destinoJogo, EstadoHud e, double agora)
    {
        var mudanca = _movimento.Observar(Chave(e, _serieAviso), Pulsa(e), agora);
        if (mudanca is MudancaPilula.Trocou or MudancaPilula.Saiu)
        {
            (_atual, _anterior) = (_anterior, _atual); // a que estava na tela vira a anterior, intacta
        }
        var mudou = _controle.Mudou(e);
        if (e.Indicador != Indicador.Nenhum && (mudou || mudanca is MudancaPilula.Entrou or MudancaPilula.Trocou) && !Redesenhar(renderer, e))
        {
            return false;
        }
        var q = _movimento.Quadro(agora);
        if (q.Anterior.Visivel)
        {
            Compor(renderer, _anterior, q.Anterior, largura, jogo, destinoJogo);
        }
        if (!q.Atual.Visivel || e.Indicador == Indicador.Nenhum)
        {
            return false;
        }
        Compor(renderer, _atual, q.Atual, largura, jogo, destinoJogo);
        return q.Atual == QuadroPilula.Parada && !q.Anterior.Visivel;
    }

    /// <summary>(T-201) Uma pílula pronta, deslocada e esmaecida: o desfoque atrás, a textura e o ícone do pulso por cima.</summary>
    private static void Compor(SDL_Renderer* renderer, PilulaNaTela p, QuadroPilula q, int largura, SDL_Texture* jogo, SDL_FRect destinoJogo)
    {
        if (!p.Pilula.Pronta)
        {
            return;
        }
        var img = p.Pilula.Imagem;
        var (x, y) = img.Posicao(largura, p.Escala);
        var dy = MathF.Round((float)(q.Y * p.Escala)); // pixel inteiro: a textura é composta 1:1
        var op = (float)q.Opacidade;
        var caixa = new SDL_FRect { x = x + img.PilulaX, y = y + img.PilulaY + dy, w = img.PilulaLargura, h = img.PilulaAltura };
        p.Fundo.Desenhar(renderer, jogo, destinoJogo, caixa, p.Escala, op);
        p.Pilula.Desenhar(renderer, x, y + dy, op);
        if (p.IconeAParte)
        {
            p.Icone.DesenharEscalado(renderer, x + p.CentroIcone.X, y + dy + p.CentroIcone.Y, (float)(q.EscalaIcone / MovimentoPilula.PicoPulso), op);
        }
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

    /// <summary>
    /// O SkiaSharp desenha o estado na textura da pílula atual (BGRA pré-multiplicado = ARGB8888 da SDL) e, nas que
    /// pulsam, o ícone na textura própria. Textura que não sai = o jogo segue sem os indicadores.
    /// </summary>
    private bool Redesenhar(SDL_Renderer* renderer, EstadoHud e)
    {
        _sw.Restart();
        var pulsa = Pulsa(e);
        var ok = _atual.Pilula.Enviar(renderer, _pilula.Desenhar(e, semIcone: pulsa));
        _atual.Escala = e.Escala;
        _atual.IconeAParte = pulsa;
        _atual.CentroIcone = _pilula.CentroIcone;
        if (ok && pulsa)
        {
            ok = _atual.Icone.Enviar(renderer, _pilula.DesenharIcone(e));
        }
        if (!ok)
        {
            Log.Aviso("HUD: o jogo segue sem os indicadores do alto.");
            _desligado = true;
            return false;
        }
        _redesenhos++;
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
        if (_redesenhos > 0)
        {
            Log.Info($"HUD: {_redesenhos} redesenho(s) da pílula; tempo por redesenho (SkiaSharp + textura, ms) {_tempos.Resumo("0.00")}");
        }
        _atual.Dispose();
        _anterior.Dispose();
        _pilula.Dispose();
        _vinheta.Dispose();
    }
}

/// <summary>
/// (T-201) Uma pílula composta na tela: a textura dela, o ícone à parte (as que pulsam), o desfoque atrás e a escala em
/// que foi desenhada. Há duas: a atual e a anterior (a que sai ou corta na troca); elas trocam de papel, sem redesenho.
/// </summary>
internal sealed class PilulaNaTela : IDisposable
{
    public TexturaHud Pilula { get; } = new("pílula");

    public TexturaHud Icone { get; } = new("ícone da pílula", linear: true);

    public FundoVidro Fundo { get; } = new();

    public double Escala { get; set; } = 1;

    public bool IconeAParte { get; set; }

    public (float X, float Y) CentroIcone { get; set; }

    public void Dispose()
    {
        Pilula.Dispose();
        Icone.Dispose();
        Fundo.Dispose();
    }
}

/// <summary>(T-104) Controles da sessão (o pedido, ou o padrão de fábrica) e os recursos do sistema, para a cola.</summary>
internal sealed record ConfigCola(Controles Controles, RecursosCola Recursos);

/// <summary>
/// (T-104) Textura SDL de uma imagem do SkiaSharp (BGRA pré-multiplicado = <c>ARGB8888</c> + blend pré-multiplicado),
/// que só cresce, composta com uma opacidade (cor e alfa multiplicados, como pede o pré-multiplicado).
/// </summary>
/// <param name="linear">(T-201) Filtro linear, para a textura composta reduzida (o ícone do pulso); senão, 1:1.</param>
internal sealed unsafe class TexturaHud(string nome, bool linear = false) : IDisposable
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
            SDL_SetTextureScaleMode(_textura, linear ? SDL_ScaleMode.SDL_SCALEMODE_LINEAR : SDL_ScaleMode.SDL_SCALEMODE_NEAREST);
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

    /// <summary>
    /// (T-201) Compõe a imagem centrada em (<paramref name="cx"/>, <paramref name="cy"/>), no <paramref name="fator"/> do
    /// tamanho dela (≤ 1: a imagem já sai no tamanho maior, e reduzir com o filtro linear não borra).
    /// </summary>
    public void DesenharEscalado(SDL_Renderer* renderer, float cx, float cy, float fator, float opacidade)
    {
        if (!Pronta || opacidade <= 0)
        {
            return;
        }
        var a = Math.Min(1, opacidade);
        SDL_SetTextureColorModFloat(_textura, a, a, a);
        SDL_SetTextureAlphaModFloat(_textura, a);
        var w = Imagem.Largura * fator;
        var h = Imagem.Altura * fator;
        var origem = new SDL_FRect { x = 0, y = 0, w = Imagem.Largura, h = Imagem.Altura };
        var destino = new SDL_FRect { x = cx - (w / 2), y = cy - (h / 2), w = w, h = h };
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

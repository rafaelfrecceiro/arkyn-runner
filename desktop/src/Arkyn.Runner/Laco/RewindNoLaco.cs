// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using System.Globalization;
using Arkyn.Core.Rewind;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Libretro;

namespace Arkyn.Runner.Laco;

/// <summary>O que o rewind precisa do núcleo (o <see cref="Nucleo"/> de verdade ou um falso nos testes).</summary>
internal interface INucleoRewind
{
    int TamanhoEstado { get; }
    bool SerializarEm(Span<byte> destino);
    bool Desserializar(ReadOnlySpan<byte> dados);

    /// <summary>Roda 1 quadro sem som (o rewind é mudo, §6.4).</summary>
    void RodarMudo();
}

/// <summary>O núcleo libretro visto pelo rewind.</summary>
internal sealed class NucleoNoRewind(Nucleo nucleo) : INucleoRewind
{
    public int TamanhoEstado => nucleo.TamanhoEstado;
    public bool SerializarEm(Span<byte> destino) => nucleo.SerializarEm(destino);
    public bool Desserializar(ReadOnlySpan<byte> dados) => nucleo.Desserializar(dados);

    public void RodarMudo()
    {
        nucleo.Rodar();
        nucleo.DescartarAudio();
    }
}

/// <summary>Um rewind do aperto ao soltar: quanto tempo segurou e quanto voltou no jogo.</summary>
internal readonly record struct RewindMedido(double SegurouS, double VoltouS, int Capturas)
{
    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"segurou {SegurouS:0.00} s, voltou {VoltouS:0.00} s de jogo ({Capturas} capturas)");
}

/// <summary>
/// O anel de rewind ligado ao laço (§6.4, T-030): captura a cada <c>intervalo</c> quadros de relógio (em qualquer
/// velocidade) e guarda só os últimos <see cref="SegundosAlvo"/> s de relógio (<see cref="AnelRewind.LimiteCapturas"/>),
/// dentro do teto de memória. Segurando o M1, desempilha um estado por <c>intervalo</c> quadros de relógio (1× para
/// trás), carrega e roda 1 quadro mudo para ter imagem; soltar retoma a 1× dali (a história depois do ponto some).
/// Se o anel descartar por memória antes de cobrir o alvo, sobe o intervalo e registra.
/// <para>
/// <see cref="Posicao"/> conta os quadros de jogo da linha do tempo atual e vai como marca em cada captura: ao
/// soltar, a diferença dá os segundos de jogo que voltaram (aceite: segurar 10 s volta 10 s, ±0,5 s).
/// </para>
/// </summary>
internal sealed class RewindNoLaco
{
    private byte[] _estado;
    private readonly double _fpsJogo;
    private readonly Stopwatch _sw = new();
    private readonly Amostras _captura = new(20_000);
    private readonly Amostras _passo = new(4096);
    private AnelRewind _anel;
    private int _contador;
    private int _desempilhados;
    private int _capturasDesdeAjuste;
    private long _descartadasNoAjuste;
    private double _inicio;
    private long _posicaoInicio;
    private bool _noComeco;

    // T-134: o momento de antes do último carregar (a marca da captura forçada) e quantas capturas vieram depois dela.
    private long? _marca;
    private int _depoisDaMarca;
    private long? _chegouNaMarca; // Posicao logo depois de voltar à marca, neste aperto
    private bool _avisarChegada;

    public RewindNoLaco(int tamanhoEstado, int intervalo, int capturasPorChave, long tetoBytes, double segundosAlvo, double fpsJogo)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(fpsJogo);
        SegundosAlvo = segundosAlvo;
        _fpsJogo = fpsJogo;
        _estado = new byte[tamanhoEstado];
        Intervalo = intervalo;
        _anel = NovoAnel(tamanhoEstado, capturasPorChave, tetoBytes);
        Log.Info(string.Create(CultureInfo.InvariantCulture,
            $"Rewind: estado {tamanhoEstado:N0} bytes, captura a cada {intervalo} quadro(s) de relógio, chave a cada {capturasPorChave}, {segundosAlvo:0} s ({_anel.LimiteCapturas} capturas), teto {tetoBytes / 1048576.0:0} MB"));
    }

    public int Intervalo { get; private set; }

    /// <summary>Quanto o anel cobre (<c>rewind.segundos</c> do pedido; 30 s no MVP).</summary>
    public double SegundosAlvo { get; }

    /// <summary>O M1 está segurado.</summary>
    public bool Voltando { get; private set; }

    /// <summary>Quadros de jogo da linha do tempo atual (voltar desce, jogar sobe).</summary>
    public long Posicao { get; private set; }

    /// <summary>Segundos de relógio guardados no anel (a barra de 30 s da pílula, T-033).</summary>
    public double SegundosNoAnel => PoliticaRewind.SegundosCobertos(_anel.Quantidade, Intervalo);

    /// <summary>Segundos de jogo voltados desde o aperto (a pílula Voltando, T-033).</summary>
    public double SegundosVoltados => Voltando ? (_posicaoInicio - Posicao) / _fpsJogo : 0;

    /// <summary>
    /// (T-134) Segundos de relógio do anel até o momento de antes do último carregar (a marca branca na barra do
    /// "Rebobinando"), ou nulo: sem carregar, já voltou até ele, ou ele já saiu do anel (jogou mais que a janela).
    /// </summary>
    public double? SegundosAteMarca => _marca is not null && _anel.Quantidade > _depoisDaMarca
        ? PoliticaRewind.SegundosCobertos(_anel.Quantidade - _depoisDaMarca, Intervalo)
        : null;

    /// <summary>
    /// (T-134, "pode soltar") Neste aperto, o rebobinar já voltou ao momento de antes do carregar e não passou dele mais
    /// que <paramref name="folgaS"/> segundos de jogo.
    /// </summary>
    public bool PassouDaMarca(double folgaS = 2) =>
        Voltando && _chegouNaMarca is { } p && p - Posicao <= folgaS * _fpsJogo;

    /// <summary>Maior <see cref="AnelRewind.BytesUsados"/> da sessão (nunca passa do teto).</summary>
    public long PicoBytes { get; private set; }

    public long BytesUsados => _anel.BytesUsados;
    public long TetoBytes => _anel.TetoBytes;
    public int Quantidade => _anel.Quantidade;

    /// <summary>
    /// Primeira chamada do LZ4 (compressão e descompressão, ~7 ms) antes de o jogo aparecer (§6.4): empilha o estado
    /// atual como chave e como delta, desempilha os dois e esvazia o anel.
    /// </summary>
    public void Aquecer(INucleoRewind nucleo)
    {
        _sw.Restart();
        if (!nucleo.SerializarEm(_estado))
        {
            return;
        }
        _anel.Empilhar(_estado);
        _anel.Empilhar(_estado);
        _anel.Desempilhar(_estado);
        _anel.Desempilhar(_estado);
        _anel.Limpar();
        Log.Info(string.Create(CultureInfo.InvariantCulture, $"Rewind: anel aquecido em {_sw.Elapsed.TotalMilliseconds:0.0} ms."));
    }

    /// <summary>Um quadro de relógio jogando, em que rodaram <paramref name="quadrosJogo"/> quadros (a velocidade).</summary>
    public void QuadroDeRelogio(INucleoRewind nucleo, int quadrosJogo)
    {
        Posicao += quadrosJogo;
        if (++_contador < Intervalo)
        {
            return;
        }
        _contador = 0;
        var tamanho = nucleo.TamanhoEstado;
        if (tamanho != _anel.TamanhoEstado)
        {
            Log.Aviso($"Rewind: o estado mudou de {_anel.TamanhoEstado} para {tamanho} bytes; o anel recomeça.");
            _anel = NovoAnel(tamanho, _anel.CapturasPorChave, _anel.TetoBytes);
            _estado = new byte[tamanho];
            _marca = null;
        }
        _sw.Restart();
        Capturar(nucleo);
        _captura.Add(_sw.Elapsed.TotalMilliseconds);

        // Só julga quando o anel inteiro já foi capturado no intervalo atual (senão a cobertura mistura intervalos).
        if (++_capturasDesdeAjuste < _anel.Quantidade)
        {
            return;
        }
        var novo = PoliticaRewind.Ajustar(Intervalo, _anel, _descartadasNoAjuste, SegundosAlvo);
        if (novo != Intervalo)
        {
            Log.Aviso($"Rewind: o teto de {_anel.TetoBytes / 1048576} MB não cobre {SegundosAlvo:0} s ({SegundosNoAnel:0.0} s no anel); intervalo {Intervalo} → {novo}.");
            Intervalo = novo;
            _anel.LimiteCapturas = PoliticaRewind.LimiteCapturas(SegundosAlvo, Intervalo);
            _capturasDesdeAjuste = 0;
            _descartadasNoAjuste = _anel.Descartadas;
        }
    }

    /// <summary>
    /// (T-134) Logo antes de carregar um slot (painel ou atalho): captura o estado de agora fora do intervalo, para o
    /// rebobinar voltar exatamente a este quadro, e não à captura regular de até <see cref="Intervalo"/> − 1 quadros
    /// atrás. Falso se o núcleo não serializou (o anel segue como estava).
    /// </summary>
    public bool GuardarAntesDeCarregar(INucleoRewind nucleo)
    {
        if (nucleo.TamanhoEstado != _anel.TamanhoEstado)
        {
            return false; // o anel recomeça na próxima captura regular
        }
        return Capturar(nucleo);
    }

    /// <summary>
    /// (T-134) O carregar deu certo: a captura de <see cref="GuardarAntesDeCarregar"/> é o momento de antes (a posição
    /// não muda no carregar; a linha do tempo segue dali).
    /// </summary>
    public void MarcarCarregou()
    {
        _marca = _anel.Quantidade > 0 && _anel.MarcaMaisNova == Posicao ? Posicao : null;
        _depoisDaMarca = 0;
    }

    /// <summary>(T-134) Verdadeiro uma vez, logo depois que o rebobinar voltou ao momento de antes do carregar.</summary>
    public bool TomarChegadaNaMarca()
    {
        var chegou = _avisarChegada;
        _avisarChegada = false;
        return chegou;
    }

    private bool Capturar(INucleoRewind nucleo)
    {
        if (!nucleo.SerializarEm(_estado))
        {
            return false;
        }
        _anel.Empilhar(_estado, Posicao);
        PicoBytes = Math.Max(PicoBytes, _anel.BytesUsados);
        if (_marca is not null && ++_depoisDaMarca >= _anel.Quantidade)
        {
            _marca = null; // a captura de antes saiu do anel (por tempo ou memória): não dá mais para voltar a ela
        }
        return true;
    }

    /// <summary>Aperto do M1. Falso se já estava voltando.</summary>
    public bool Comecar(double agora)
    {
        if (Voltando)
        {
            return false;
        }
        Voltando = true;
        _inicio = agora;
        _posicaoInicio = Posicao;
        _desempilhados = 0;
        _noComeco = false;
        _contador = Intervalo - 1; // o primeiro passo é já no próximo quadro de relógio
        Log.Info($"Rewind: voltando ({_anel.Quantidade} capturas, {SegundosNoAnel:0.0} s no anel).");
        return true;
    }

    /// <summary>Um quadro de relógio segurando o M1.</summary>
    public void Voltar(INucleoRewind nucleo)
    {
        if (++_contador < Intervalo)
        {
            return;
        }
        _contador = 0;
        _sw.Restart();
        long marca;
        bool ehMarca;
        do
        {
            if (!_anel.Desempilhar(_estado, out marca))
            {
                if (!_noComeco)
                {
                    _noComeco = true;
                    Log.Info("Rewind: chegou ao começo do anel; fica parado no estado mais antigo.");
                }
                return;
            }
            // T-134: as capturas de depois do carregar saem primeiro; a seguinte é a do momento de antes.
            ehMarca = _marca is not null && _depoisDaMarca == 0;
            if (_depoisDaMarca > 0)
            {
                _depoisDaMarca--;
            }
        }
        // A captura do quadro na tela (e a de 1 quadro atrás, que o quadro rodado abaixo traria de volta à tela) não
        // voltaria nada: pula. Nos passos seguintes, Posicao = marca anterior + 1 e nenhuma é pulada. A do momento de
        // antes de carregar nunca é pulada: o carregar trocou o quadro na tela, então ela sempre volta alguma coisa.
        while (marca >= Posicao - 1 && !ehMarca);
        nucleo.Desserializar(_estado);
        nucleo.RodarMudo();
        Posicao = marca + 1;
        if (ehMarca)
        {
            _marca = null;
            _chegouNaMarca = Posicao;
            _avisarChegada = true;
            Log.Info("Rewind: voltou ao momento de antes de carregar.");
        }
        _passo.Add(_sw.Elapsed.TotalMilliseconds);
        _desempilhados++;
    }

    /// <summary>Soltar o M1 (ou o painel abriu): o jogo segue a 1× do ponto atual. Nulo se não estava voltando.</summary>
    public RewindMedido? Terminar(double agora)
    {
        if (!Voltando)
        {
            return null;
        }
        Voltando = false;
        _contador = 0;
        _chegouNaMarca = null;
        var m = new RewindMedido(agora - _inicio, (_posicaoInicio - Posicao) / _fpsJogo, _desempilhados);
        Log.Info($"Rewind: soltou; {m}; restam {_anel.Quantidade} capturas.");
        return m;
    }

    /// <summary>Esvazia o anel (o <c>reiniciar</c> do pipe, T-080).</summary>
    public void Limpar()
    {
        _anel.Limpar();
        _capturasDesdeAjuste = 0;
        _marca = null;
    }

    public string Linha() => string.Create(CultureInfo.InvariantCulture,
        $"rewind={_anel.Quantidade}cap/{SegundosNoAnel:0.0}s/{_anel.BytesUsados / 1048576.0:0.0}MB");

    public void Resumo()
    {
        Log.Info(string.Create(CultureInfo.InvariantCulture,
            $"Rewind: captura (serialize + XOR + LZ4, ms) {_captura.Resumo()} · passo do rewind (ms) {_passo.Resumo()} · anel {_anel.Quantidade} capturas ({SegundosNoAnel:0.0} s) em {_anel.BytesUsados / 1048576.0:0.0} MB, pico {PicoBytes / 1048576.0:0.0} MB de {_anel.TetoBytes / 1048576.0:0} MB · descartadas por memória {_anel.Descartadas}, por tempo {_anel.DescartadasPorTempo} · intervalo final {Intervalo}"));
    }

    private AnelRewind NovoAnel(int tamanho, int capturasPorChave, long teto) =>
        new(tamanho, capturasPorChave, teto) { LimiteCapturas = PoliticaRewind.LimiteCapturas(SegundosAlvo, Intervalo) };
}

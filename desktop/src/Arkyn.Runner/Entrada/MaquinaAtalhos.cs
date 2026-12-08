// SPDX-License-Identifier: GPL-2.0-or-later
using System.Numerics;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Runner.Libretro;
using EntradaControle = Arkyn.Core.Contrato.Ponte.Entrada;

namespace Arkyn.Runner.Entrada;

/// <summary>O que a <see cref="MaquinaAtalhos"/> pede ao laço.</summary>
internal enum AcaoAtalho
{
    AbrirPainel,
    ComecarRewind,
    TerminarRewind,

    /// <summary>(T-126) Liga ou desliga a aceleração: o laço sabe se ela está ligada (o painel, carregar, reiniciar e
    /// sair a desligam por fora).</summary>
    AlternarAceleracao,

    /// <summary>(v7) As funções de aperto da central (§6.4 "Funções da central").</summary>
    SalvarRapido,
    CarregarRapido,
    SlotAnterior,
    SlotProximo,
    Captura,
    Reiniciar,
    SairDoJogo,
}

/// <summary>
/// Atalhos do Runner pelo contrato v7 (§6.4 "Entrada e atalhos" e "Funções da central", ADR-019, T-032/T-096): monta a
/// tabela das 10 funções do <see cref="CatalogoFuncoes"/> (na ordem do catálogo, depois a dos atalhos), recebe o estado
/// do controle (máscara do RetroPad, já sem o Guide e com os gatilhos como botão) e os apertos de tecla e de botão
/// traseiro, e devolve o que chega ao núcleo e as ações (<see cref="AcaoAtalho"/>). Pura: sem SDL, testável com
/// relógio de mentira.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><b>Combo de botões</b> = o 1º segurado (modificador) e o 2º apertado com ele, nessa ordem. Os dois apertados na
/// mesma amostra contam como modificador primeiro. O modificador fica retido desde o aperto; solto sem formar combo, o
/// jogo recebe um toque dele de <see cref="PulsoS"/> no soltar. O 2º botão fica retido até ser solto, mesmo que o
/// modificador seja solto antes. Com dois modificadores segurados, vale o 1º combo da tabela.</item>
/// <item><b>Botão sozinho</b> (v7): reservado, nunca chega ao núcleo e age como a tecla; quando é o 2º de um combo cujo
/// modificador está segurado, o combo tem a vez.</item>
/// <item><b>Combo de teclas</b> (v7): a 1ª segurada e a 2ª apertada com ela; o combo tem a vez sobre o atalho sozinho da
/// 2ª tecla. Sem retenção nem pulso (tecla nunca chega ao núcleo, RN-03).</item>
/// <item><b>Gatilho:</b> <i>aperto</i> = uma vez, no aperto da 2ª entrada ou da entrada sozinha (a repetição da tecla não
/// conta); <i>segurar</i> (rewind) = enquanto o atalho está segurado, e soltar qualquer entrada termina; o
/// atalho sozinho começa aos <see cref="SegurarS"/>, e o toque de até <see cref="ToqueS"/> abre o painel se
/// <c>toqueAbrePainel</c>.</item>
/// <item><i>alternar</i> (acelerar, T-126) = como o <i>aperto</i> no gesto: cada aperto (2ª entrada do combo ou a entrada
/// sozinha) emite <see cref="AcaoAtalho.AlternarAceleracao"/>, e soltar não faz nada. O toque curto do atalho sozinho
/// do acelerar não abre o painel (o toque é o liga/desliga): o <c>toqueAbrePainel</c> vale só para as funções de
/// <i>segurar</i> (o rewind).</item>
/// </list>
/// </remarks>
internal sealed class MaquinaAtalhos
{
    public const double PulsoS = 0.1;
    public const double SegurarS = 0.15;
    public const double ToqueS = 0.25;

    private readonly List<Combo> _combos = [];
    private readonly List<ComboTecla> _combosTecla = [];
    private readonly Dictionary<Fonte, FuncaoControle> _simples = [];
    private readonly bool _toqueAbrePainel;
    private readonly ushort _modificadores;
    private readonly ushort _reservados;
    private readonly HashSet<int> _modsTecla = [];
    private readonly Queue<AcaoAtalho> _acoes = new();
    private readonly double[] _pulsoAte = new double[16];
    private readonly List<Combo> _combosAtivos = [];
    private readonly List<ComboTecla> _combosTeclaAtivos = [];
    private readonly HashSet<int> _teclasApertadas = [];
    private readonly HashSet<int> _teclasDeCombo = [];
    private readonly Dictionary<Fonte, Segurado> _segurados = [];
    private readonly int[] _ativos = new int[CatalogoFuncoes.Todas.Count];

    private ushort _anterior;
    private ushort _retidos;
    private ushort _modsSegurados;
    private ushort _modsSemCombo;
    private ushort _botoesDeCombo;

    /// <param name="controles">Os atalhos do pedido (v7).</param>
    /// <param name="tecla">Nome da tecla na SDL → código usado em <see cref="Tecla"/>; nulo = tecla desconhecida (ignorada).</param>
    public MaquinaAtalhos(Controles controles, Func<string, int?> tecla)
    {
        _toqueAbrePainel = controles.ToqueAbrePainel;
        foreach (var funcao in CatalogoFuncoes.Todas.Select(f => f.Funcao))
        {
            foreach (var atalho in controles.Atalhos(funcao))
            {
                switch (atalho)
                {
                    case [{ Botao: { } mod }, { Botao: { } segundo }] when mod != segundo:
                        _combos.Add(new Combo(Bit(mod), Bit(segundo), funcao));
                        _modificadores |= Bit(mod);
                        break;
                    case [{ Tipo: TipoEntrada.Tecla } a, { Tipo: TipoEntrada.Tecla } b]
                        when tecla(a.Codigo) is { } mod && tecla(b.Codigo) is { } segundo && mod != segundo:
                        _combosTecla.Add(new ComboTecla(mod, segundo, funcao));
                        _modsTecla.Add(mod);
                        break;
                    case [{ Tipo: TipoEntrada.Tecla } e] when tecla(e.Codigo) is { } codigo:
                        _simples.TryAdd(new Fonte(TipoEntrada.Tecla, codigo), funcao);
                        break;
                    case [{ Traseiro: { } p }]:
                        _simples.TryAdd(new Fonte(TipoEntrada.Paddle, (int)p), funcao);
                        break;
                    case [{ Botao: { } b }]:
                        if (_simples.TryAdd(new Fonte(TipoEntrada.Botao, Bit(b)), funcao))
                        {
                            _reservados |= Bit(b);
                        }
                        break;
                    default:
                        Ignorados.Add(atalho);
                        break;
                }
            }
        }
    }

    /// <summary>Atalhos que a máquina não entende (tecla desconhecida, forma fora das regras): o laço avisa no log.</summary>
    public List<IReadOnlyList<EntradaControle>> Ignorados { get; } = [];

    /// <summary>Botões do RetroPad retidos agora (não chegam ao núcleo).</summary>
    public ushort Retidos => _retidos;

    /// <summary>(v7) Botões que são atalho sozinhos: nunca chegam ao núcleo.</summary>
    public ushort Reservados => _reservados;

    /// <summary>Bit do RetroPad de cada botão do contrato (layout Xbox → RetroPad, como o <see cref="MapaRetroPad"/>).</summary>
    public static ushort Bit(BotaoPad b) => (ushort)(1 << (int)(b switch
    {
        BotaoPad.A => Retro.B,
        BotaoPad.B => Retro.A,
        BotaoPad.X => Retro.Y,
        BotaoPad.Y => Retro.X,
        BotaoPad.Back => Retro.Select,
        BotaoPad.Start => Retro.Start,
        BotaoPad.LeftShoulder => Retro.L,
        BotaoPad.RightShoulder => Retro.R,
        BotaoPad.LeftTrigger => Retro.L2,
        BotaoPad.RightTrigger => Retro.R2,
        BotaoPad.LeftStick => Retro.L3,
        BotaoPad.RightStick => Retro.R3,
        BotaoPad.DpUp => Retro.Cima,
        BotaoPad.DpDown => Retro.Baixo,
        BotaoPad.DpLeft => Retro.Esquerda,
        BotaoPad.DpRight => Retro.Direita,
        _ => throw new ArgumentOutOfRangeException(nameof(b)),
    }));

    /// <summary>
    /// Uma amostra do controle: trata os apertos e solturas desde a anterior, conta os tempos dos atalhos sozinhos e
    /// devolve o que chega ao núcleo (o físico sem os retidos e os reservados, mais os toques de 100 ms dos
    /// modificadores soltos sem combo).
    /// </summary>
    /// <param name="fisico">Botões apertados (bit n = RETRO_DEVICE_ID_JOYPAD n), já depois do latch da volta do painel.</param>
    /// <param name="agora">Relógio monotônico, em segundos.</param>
    public ushort Filtrar(ushort fisico, double agora)
    {
        var soltos = (ushort)(_anterior & ~fisico);
        var novos = (ushort)(fisico & ~_anterior);
        _anterior = fisico;
        foreach (var bit in Bits(soltos))
        {
            Soltou(bit, agora);
        }
        // Na mesma amostra, o modificador conta como apertado antes (View e LT juntos = rewind).
        foreach (var bit in Bits((ushort)(novos & _modificadores)))
        {
            Apertou(bit, agora);
        }
        foreach (var bit in Bits((ushort)(novos & ~_modificadores)))
        {
            Apertou(bit, agora);
        }
        Passar(agora);
        ushort pulsos = 0;
        for (var i = 0; i < 16; i++)
        {
            if (agora < _pulsoAte[i])
            {
                pulsos |= (ushort)(1 << i);
            }
        }
        return (ushort)((fisico & ~_retidos & ~_reservados) | pulsos);
    }

    /// <summary>
    /// Aperto ou soltura de tecla (a repetição do teclado é ignorada). Verdadeiro se a tecla é de um atalho (aí ela é só
    /// do Arkyn): sozinha, 1ª ou 2ª de um combo de teclas.
    /// </summary>
    public bool Tecla(int codigo, bool apertada, double agora)
    {
        var fonte = new Fonte(TipoEntrada.Tecla, codigo);
        var doArkyn = _simples.ContainsKey(fonte) || _modsTecla.Contains(codigo) || _combosTecla.Exists(c => c.Segundo == codigo);
        if (apertada)
        {
            if (!_teclasApertadas.Add(codigo))
            {
                return doArkyn; // repetição: nada age de novo
            }
            foreach (var combo in _combosTecla)
            {
                if (combo.Segundo == codigo && _teclasApertadas.Contains(combo.Mod))
                {
                    _combosTeclaAtivos.Add(combo);
                    _teclasDeCombo.Add(codigo);
                    Ativar(combo.Funcao);
                    return true;
                }
            }
            if (_simples.ContainsKey(fonte))
            {
                Simples(fonte, apertada: true, agora);
            }
            return doArkyn;
        }
        _teclasApertadas.Remove(codigo);
        for (var i = _combosTeclaAtivos.Count - 1; i >= 0; i--)
        {
            var c = _combosTeclaAtivos[i];
            if (c.Mod == codigo || c.Segundo == codigo)
            {
                _combosTeclaAtivos.RemoveAt(i);
                Desativar(c.Funcao);
            }
        }
        if (!_teclasDeCombo.Remove(codigo) && _simples.ContainsKey(fonte))
        {
            Simples(fonte, apertada: false, agora);
        }
        return doArkyn;
    }

    /// <summary>Aperto ou soltura de botão traseiro (M1/M2, quando a T-092 os ler).</summary>
    public bool Traseiro(Paddle paddle, bool apertado, double agora)
    {
        var fonte = new Fonte(TipoEntrada.Paddle, (int)paddle);
        if (!_simples.ContainsKey(fonte))
        {
            return false;
        }
        Simples(fonte, apertado, agora);
        return true;
    }

    /// <summary>Conta os 150 ms dos atalhos sozinhos segurados (o laço chama a cada volta, mesmo sem o núcleo rodar).</summary>
    public void Passar(double agora)
    {
        foreach (var s in _segurados.Values)
        {
            if (!s.Comecou && !s.Consumido && Gatilho(s.Funcao) == GatilhoFuncao.Segurar && agora - s.Desde >= SegurarS)
            {
                s.Comecou = true;
                Ativar(s.Funcao);
            }
        }
    }

    /// <summary>As ações desde a última consulta, na ordem.</summary>
    public IEnumerable<AcaoAtalho> TomarAcoes()
    {
        while (_acoes.TryDequeue(out var a))
        {
            yield return a;
        }
    }

    /// <summary>
    /// O painel abriu (e já encerrou rewind e desligou a aceleração): nada do que está segurado agora age de novo até ser solto,
    /// nem o toque curto, nem o toque do modificador.
    /// </summary>
    public void PainelAbriu()
    {
        foreach (var s in _segurados.Values)
        {
            s.Consumido = true;
            s.Comecou = false;
        }
        Array.Clear(_ativos);
        _combosAtivos.Clear();
        _combosTeclaAtivos.Clear();
        _modsSemCombo = 0;
        _acoes.Clear();
    }

    private static GatilhoFuncao Gatilho(FuncaoControle f) => CatalogoFuncoes.De(f).Gatilho;

    /// <summary>Age uma vez no aperto: <i>aperto</i> e <i>alternar</i> (o estado do alternar é do laço).</summary>
    private static bool NoAperto(FuncaoControle f) => Gatilho(f) != GatilhoFuncao.Segurar;

    private void Apertou(ushort bit, double agora)
    {
        foreach (var combo in _combos)
        {
            if (combo.Segundo == bit && (_modsSegurados & combo.Mod) != 0)
            {
                _retidos |= bit;
                _botoesDeCombo |= bit;
                _modsSemCombo &= (ushort)~combo.Mod;
                _combosAtivos.Add(combo);
                Ativar(combo.Funcao);
                return;
            }
        }
        if ((bit & _reservados) != 0)
        {
            Simples(new Fonte(TipoEntrada.Botao, bit), apertada: true, agora);
            return;
        }
        if ((bit & _modificadores) != 0)
        {
            _retidos |= bit;
            _modsSegurados |= bit;
            _modsSemCombo |= bit;
        }
    }

    private void Soltou(ushort bit, double agora)
    {
        for (var i = _combosAtivos.Count - 1; i >= 0; i--)
        {
            var c = _combosAtivos[i];
            if (c.Mod == bit || c.Segundo == bit)
            {
                _combosAtivos.RemoveAt(i);
                Desativar(c.Funcao);
            }
        }
        if ((_modsSegurados & bit) != 0)
        {
            _modsSegurados &= (ushort)~bit;
            if ((_modsSemCombo & bit) != 0)
            {
                _modsSemCombo &= (ushort)~bit;
                _pulsoAte[BitOperations.TrailingZeroCount(bit)] = agora + PulsoS; // o jogo recebe o toque no soltar
            }
        }
        if ((_botoesDeCombo & bit) != 0)
        {
            _botoesDeCombo &= (ushort)~bit; // foi o 2º de um combo: o atalho sozinho dele não age
        }
        else if ((bit & _reservados) != 0)
        {
            Simples(new Fonte(TipoEntrada.Botao, bit), apertada: false, agora);
        }
        _retidos &= (ushort)~bit;
    }

    private void Simples(Fonte fonte, bool apertada, double agora)
    {
        var funcao = _simples[fonte];
        if (apertada)
        {
            if (_segurados.ContainsKey(fonte))
            {
                return; // repetição
            }
            var s = new Segurado(funcao, agora);
            _segurados[fonte] = s;
            if (NoAperto(funcao))
            {
                s.Consumido = true;
                Ativar(funcao);
            }
        }
        else if (_segurados.Remove(fonte, out var s))
        {
            if (s.Comecou)
            {
                Desativar(s.Funcao);
            }
            if (!s.Consumido && _toqueAbrePainel && agora - s.Desde <= ToqueS)
            {
                _acoes.Enqueue(AcaoAtalho.AbrirPainel);
            }
        }
    }

    private void Ativar(FuncaoControle funcao)
    {
        if (NoAperto(funcao))
        {
            _acoes.Enqueue(Acao(funcao));
        }
        else if (_ativos[(int)funcao]++ == 0)
        {
            _acoes.Enqueue(AcaoAtalho.ComecarRewind);
        }
    }

    private void Desativar(FuncaoControle funcao)
    {
        if (Gatilho(funcao) == GatilhoFuncao.Segurar && _ativos[(int)funcao] > 0 && --_ativos[(int)funcao] == 0)
        {
            _acoes.Enqueue(AcaoAtalho.TerminarRewind);
        }
    }

    private static AcaoAtalho Acao(FuncaoControle funcao) => funcao switch
    {
        FuncaoControle.Painel => AcaoAtalho.AbrirPainel,
        FuncaoControle.Acelerar => AcaoAtalho.AlternarAceleracao,
        FuncaoControle.SalvarRapido => AcaoAtalho.SalvarRapido,
        FuncaoControle.CarregarRapido => AcaoAtalho.CarregarRapido,
        FuncaoControle.SlotAnterior => AcaoAtalho.SlotAnterior,
        FuncaoControle.SlotProximo => AcaoAtalho.SlotProximo,
        FuncaoControle.Captura => AcaoAtalho.Captura,
        FuncaoControle.Reiniciar => AcaoAtalho.Reiniciar,
        FuncaoControle.SairDoJogo => AcaoAtalho.SairDoJogo,
        _ => throw new ArgumentOutOfRangeException(nameof(funcao)),
    };

    private static IEnumerable<ushort> Bits(ushort mascara)
    {
        for (var i = 0; i < 16; i++)
        {
            if ((mascara & (1 << i)) != 0)
            {
                yield return (ushort)(1 << i);
            }
        }
    }

    private readonly record struct Combo(ushort Mod, ushort Segundo, FuncaoControle Funcao);

    private readonly record struct ComboTecla(int Mod, int Segundo, FuncaoControle Funcao);

    /// <summary>Uma entrada sozinha: tecla (scancode), paddle (M1/M2) ou botão (bit do RetroPad).</summary>
    private readonly record struct Fonte(TipoEntrada Tipo, int Codigo);

    private sealed class Segurado(FuncaoControle funcao, double desde)
    {
        public FuncaoControle Funcao { get; } = funcao;

        public double Desde { get; } = desde;

        public bool Comecou { get; set; }

        public bool Consumido { get; set; }
    }
}

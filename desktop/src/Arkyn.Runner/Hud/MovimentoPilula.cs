// SPDX-License-Identifier: GPL-2.0-or-later
namespace Arkyn.Runner.Hud;

/// <summary>
/// Uma pílula agora: se aparece, a opacidade, o deslocamento vertical em px de uma tela de 1080 (−16 a 0 na entrada,
/// 0 a −8 na saída) e a escala do ícone (o pulso das falhas; 1 = parado).
/// </summary>
internal readonly record struct QuadroPilula(bool Visivel, double Opacidade, double Y, double EscalaIcone)
{
    public static readonly QuadroPilula Escondida = new(false, 0, 0, 1);

    public static readonly QuadroPilula Parada = new(true, 1, 0, 1);
}

/// <summary>O quadro da pílula atual e o da anterior (a que corta na troca ou sai); a anterior nunca pulsa.</summary>
internal readonly record struct QuadroMovimento(QuadroPilula Atual, QuadroPilula Anterior);

/// <summary>O que mudou na pílula neste quadro, para o HUD trocar as texturas.</summary>
internal enum MudancaPilula
{
    /// <summary>A mesma pílula (ou nenhuma): nada a trocar; um redesenho do conteúdo, se houver, não anima.</summary>
    Nenhuma,

    /// <summary>Uma pílula entrou com a tela vazia: desenhar na textura atual.</summary>
    Entrou,

    /// <summary>Uma pílula nova com outra na tela: a atual vira a anterior (corta em 100 ms) e a nova entra 60 ms depois.</summary>
    Trocou,

    /// <summary>A pílula acabou: a textura atual vira a anterior e faz a saída.</summary>
    Saiu,
}

/// <summary>
/// (T-201, especificação da cola-hud v1.2 §7) O movimento das pílulas do alto, em lógica pura: entrada com fade e y de −16
/// a 0 em 180 ms (<c>ease-suave</c>); saída com fade e y de 0 a −8 em 140 ms (acelerando); troca = a velha corta só por
/// opacidade em 100 ms e a nova entra 60 ms depois; nas falhas, o ícone pulsa uma vez ao fim da entrada (1 → 1,18 em
/// 120 ms pela <c>ease-mola</c> e de volta em 200 ms pela <c>ease-suave</c>). Com animações reduzidas, entrada e saída
/// só por opacidade, sem pulso. O painel abrindo some com tudo na hora. Nada aqui redesenha: o HUD só move e esmaece as
/// texturas prontas.
/// </summary>
internal sealed class MovimentoPilula
{
    public const double EntradaS = 0.18;
    public const double SaidaS = 0.14;
    public const double CorteS = 0.10;
    public const double AtrasoTrocaS = 0.06;
    public const double SubidaPulsoS = 0.12;
    public const double VoltaPulsoS = 0.20;
    public const double PicoPulso = 1.18;
    public const double YEntrada = -16;
    public const double YSaida = -8;

    private long _chave;
    private double? _entrada;
    private bool _pulsa, _reduzidas;
    private Anterior? _anterior;

    /// <summary>A pílula que sai ou corta: de onde parte (opacidade e y no momento) e quando começou.</summary>
    private sealed record Anterior(double Inicio, double Duracao, double Opacidade, double Y, bool Desce);

    /// <summary>Animações reduzidas (do Shell): entrada e saída só por opacidade, sem pulso; vale para a próxima pílula.</summary>
    public bool Reduzidas { get; set; }

    /// <summary>
    /// A cada quadro: a identidade da pílula na tela agora (0 = nenhuma; a mesma identidade com outro conteúdo é a mesma
    /// pílula) e se ela pulsa (falha ou alerta). Devolve o que mudou.
    /// </summary>
    public MudancaPilula Observar(long chave, bool pulsa, double agora)
    {
        if (chave == _chave)
        {
            return MudancaPilula.Nenhuma;
        }
        var antes = Quadro(agora);
        _chave = chave;
        if (chave == 0)
        {
            // Saída a partir de onde a pílula estava (se ela ainda entrava, sai dali).
            var a = antes.Atual;
            _anterior = a.Visivel ? new Anterior(agora, SaidaS, a.Opacidade, a.Y, Desce: !_reduzidas) : null;
            _entrada = null;
            return a.Visivel ? MudancaPilula.Saiu : MudancaPilula.Nenhuma;
        }
        _reduzidas = Reduzidas;
        _pulsa = pulsa && !_reduzidas;
        // Outra na tela (parada, entrando ou saindo): ela corta por opacidade e a nova entra depois do atraso.
        var naTela = antes.Atual.Visivel ? antes.Atual : antes.Anterior;
        var trocou = antes.Atual.Visivel;
        if (naTela.Visivel)
        {
            _anterior = new Anterior(agora, CorteS, naTela.Opacidade, naTela.Y, Desce: false);
            _entrada = agora + AtrasoTrocaS;
        }
        else
        {
            _anterior = null;
            _entrada = agora;
        }
        return trocou ? MudancaPilula.Trocou : MudancaPilula.Entrou;
    }

    /// <summary>O painel abriu: tudo some na hora, sem animação (como a cola); a próxima pílula entra do zero.</summary>
    public void Esconder()
    {
        _entrada = null;
        _anterior = null;
        _chave = 0;
    }

    /// <summary>Verdadeiro enquanto algo se move (entrada, pulso, saída ou corte): o HUD não tira a foto de "parada".</summary>
    public bool EmMovimento(double agora)
    {
        var q = Quadro(agora);
        return q.Anterior.Visivel || (q.Atual.Visivel && q.Atual != QuadroPilula.Parada);
    }

    /// <summary>Milissegundos desde o começo da entrada da pílula atual (negativo no atraso da troca; nulo sem pílula).</summary>
    public double? DesdeEntradaMs(double agora) => _entrada is { } e ? (agora - e) * 1000 : null;

    public QuadroMovimento Quadro(double agora) => new(QuadroAtual(agora), QuadroAnterior(agora));

    private QuadroPilula QuadroAtual(double agora)
    {
        if (_entrada is not { } inicio)
        {
            return QuadroPilula.Escondida;
        }
        var t = agora - inicio;
        if (t < 0)
        {
            return new QuadroPilula(true, 0, _reduzidas ? 0 : YEntrada, 1);
        }
        if (t < EntradaS)
        {
            var e = Curva.Suave(t / EntradaS);
            return new QuadroPilula(true, e, _reduzidas ? 0 : YEntrada * (1 - e), 1);
        }
        return new QuadroPilula(true, 1, 0, _pulsa ? EscalaPulso(t - EntradaS) : 1);
    }

    private QuadroPilula QuadroAnterior(double agora)
    {
        if (_anterior is not { } a)
        {
            return QuadroPilula.Escondida;
        }
        var p = (agora - a.Inicio) / a.Duracao;
        if (p >= 1)
        {
            return QuadroPilula.Escondida;
        }
        var e = Curva.Acelera(Math.Max(0, p));
        return new QuadroPilula(true, a.Opacidade * (1 - e), a.Desce ? a.Y + ((YSaida - a.Y) * e) : a.Y, 1);
    }

    /// <summary>O pulso, a partir do fim da entrada: sobe pela <c>ease-mola</c> (passa um pouco do pico) e volta pela <c>ease-suave</c>.</summary>
    internal static double EscalaPulso(double desdeFimDaEntrada)
    {
        if (desdeFimDaEntrada < 0 || desdeFimDaEntrada >= SubidaPulsoS + VoltaPulsoS)
        {
            return 1;
        }
        if (desdeFimDaEntrada < SubidaPulsoS)
        {
            return 1 + ((PicoPulso - 1) * Curva.Mola(desdeFimDaEntrada / SubidaPulsoS));
        }
        return PicoPulso - ((PicoPulso - 1) * Curva.Suave((desdeFimDaEntrada - SubidaPulsoS) / VoltaPulsoS));
    }
}

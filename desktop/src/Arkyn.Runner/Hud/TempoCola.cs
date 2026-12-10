// SPDX-License-Identifier: GPL-2.0-or-later
namespace Arkyn.Runner.Hud;

/// <summary>
/// O quadro da cola agora: se aparece, a opacidade, o deslocamento vertical em px de uma tela de 1080 (−8 a 0) e o
/// progresso da troca de conteúdo (0 a 1; 1 = sem troca em curso).
/// </summary>
internal readonly record struct QuadroCola(bool Visivel, double Opacidade, double Y, double Troca)
{
    public static readonly QuadroCola Escondida = new(false, 0, 0, 1);

    /// <summary>Parada na tela, sem entrada, saída, corte nem troca (a hora da foto do <c>ARKYN_FOTO_HUD</c>).</summary>
    public bool Parada => Visivel && Opacidade >= 1 && Y == 0 && Troca >= 1;
}

/// <summary>
/// Tempo e movimento da cola (especificação da T-103, §4), em lógica pura: entrada com fade e 8 px em 240 ms
/// (<c>ease-suave</c>), parada até 5 s, saída em 200 ms acelerando; uma pílula de aviso ou um indicador que começa corta
/// a cola em 120 ms (sem translação) e ela não volta até a próxima entrada no jogo ou volta do painel; o painel abrindo
/// some com ela na hora; trocar de origem com a cola na tela faz um fade de 120 ms no conteúdo, sem recomeçar os 5 s.
/// </summary>
internal sealed class TempoCola
{
    public const double EntradaS = 0.24;
    public const double ParadaS = 5.0;
    public const double SaidaS = 0.2;
    public const double CorteS = 0.12;
    public const double TrocaS = 0.12;
    public const double Deslocamento = 8;

    private double? _inicio, _corte, _troca;
    private double _opacidadeNoCorte, _yNoCorte;
    private Indicador _indicador;
    private long _serieAviso;

    /// <summary>Entrar no jogo (1º quadro mostrado) ou voltar do painel: a cola entra de novo, com o relógio dos 5 s do zero.</summary>
    public void Comecar(double agora)
    {
        _inicio = agora;
        _corte = null;
        _troca = null;
    }

    /// <summary>O painel abriu: some na hora, sem animação.</summary>
    public void Esconder()
    {
        _inicio = null;
        _corte = null;
        _troca = null;
    }

    /// <summary>Uma pílula começou: opacidade a 0 em 120 ms, parada onde estava. Não volta até o próximo <see cref="Comecar"/>.</summary>
    public void Cortar(double agora)
    {
        var q = Quadro(agora);
        if (!q.Visivel || _corte is not null)
        {
            return;
        }
        _opacidadeNoCorte = q.Opacidade;
        _yNoCorte = q.Y;
        _corte = agora;
    }

    /// <summary>A origem mudou com a cola na tela: o conteúdo novo entra com fade de 120 ms (o relógio dos 5 s segue).</summary>
    public void Trocar(double agora)
    {
        if (Quadro(agora).Visivel && _corte is null)
        {
            _troca = agora;
        }
    }

    /// <summary>
    /// A cada quadro, o estado da pílula do HUD: o indicador (Voltando ou Aviso; o acelerar tem o chip, T-162) e a série do
    /// aviso (<see cref="AvisosHud.Serie"/>). Uma pílula que começa (do nada para alguma, ou um aviso novo, mesmo com o
    /// mesmo texto) corta a cola. Devolve verdadeiro quando cortou.
    /// </summary>
    public bool ObservarPilula(Indicador indicador, long serieAviso, double agora)
    {
        var comecou = (indicador != Indicador.Nenhum && _indicador == Indicador.Nenhum)
            || (indicador == Indicador.Aviso && serieAviso != _serieAviso)
            || (indicador != Indicador.Nenhum && indicador != _indicador);
        _indicador = indicador;
        _serieAviso = serieAviso;
        if (!comecou || !Quadro(agora).Visivel || _corte is not null)
        {
            return false;
        }
        Cortar(agora);
        return true;
    }

    public QuadroCola Quadro(double agora)
    {
        if (_inicio is not { } inicio)
        {
            return QuadroCola.Escondida;
        }
        if (_corte is { } corte)
        {
            var p = (agora - corte) / CorteS;
            return p >= 1 ? QuadroCola.Escondida : new QuadroCola(true, _opacidadeNoCorte * (1 - Math.Max(0, p)), _yNoCorte, 1);
        }
        var troca = _troca is { } t0 ? Math.Clamp((agora - t0) / TrocaS, 0, 1) : 1;
        var t = Math.Max(0, agora - inicio);
        if (t < EntradaS)
        {
            var e = Curva.Suave(t / EntradaS);
            return new QuadroCola(true, e, -Deslocamento * (1 - e), troca);
        }
        if (t < ParadaS)
        {
            return new QuadroCola(true, 1, 0, troca);
        }
        if (t < ParadaS + SaidaS)
        {
            var e = Curva.Acelera((t - ParadaS) / SaidaS);
            return new QuadroCola(true, 1 - e, -Deslocamento * e, troca);
        }
        return QuadroCola.Escondida;
    }
}

/// <summary>A última entrada recebida decide os glifos; antes de qualquer entrada, controle se houver um conectado.</summary>
internal sealed class OrigemCola
{
    private OrigemEntrada? _ultima;

    public void Recebeu(OrigemEntrada origem) => _ultima = origem;

    public OrigemEntrada Atual(bool controleConectado) => _ultima ?? (controleConectado ? OrigemEntrada.Controle : OrigemEntrada.Teclado);
}

/// <summary>Curvas do <c>design.md</c> (<c>cubic-bezier</c> do CSS), resolvidas em x por Newton com bisseção de reserva.</summary>
internal static class Curva
{
    /// <summary><c>ease-suave</c> = <c>cubic-bezier(.2, .8, .2, 1)</c>.</summary>
    public static double Suave(double x) => Bezier(0.2, 0.8, 0.2, 1, x);

    /// <summary>Saída que acelera = <c>cubic-bezier(.4, 0, 1, 1)</c>.</summary>
    public static double Acelera(double x) => Bezier(0.4, 0, 1, 1, x);

    /// <summary>(T-201) <c>ease-mola</c> = <c>cubic-bezier(.2, .9, .25, 1.15)</c>: passa um pouco do fim antes de assentar.</summary>
    public static double Mola(double x) => Bezier(0.2, 0.9, 0.25, 1.15, x);

    public static double Bezier(double x1, double y1, double x2, double y2, double x)
    {
        if (x <= 0)
        {
            return 0;
        }
        if (x >= 1)
        {
            return 1;
        }
        static double Coord(double a, double b, double t) => (3 * a * t * (1 - t) * (1 - t)) + (3 * b * t * t * (1 - t)) + (t * t * t);
        static double Derivada(double a, double b, double t) => (3 * a * (1 - t) * (1 - t)) + (6 * (b - a) * t * (1 - t)) + (3 * (1 - b) * t * t);
        var s = x;
        for (var i = 0; i < 8; i++)
        {
            var erro = Coord(x1, x2, s) - x;
            if (Math.Abs(erro) < 1e-6)
            {
                return Coord(y1, y2, s);
            }
            var d = Derivada(x1, x2, s);
            if (Math.Abs(d) < 1e-6)
            {
                break;
            }
            s -= erro / d;
        }
        double lo = 0, hi = 1;
        s = x;
        for (var i = 0; i < 40; i++)
        {
            var v = Coord(x1, x2, s);
            if (Math.Abs(v - x) < 1e-7)
            {
                break;
            }
            if (v < x)
            {
                lo = s;
            }
            else
            {
                hi = s;
            }
            s = (lo + hi) / 2;
        }
        return Coord(y1, y2, s);
    }
}

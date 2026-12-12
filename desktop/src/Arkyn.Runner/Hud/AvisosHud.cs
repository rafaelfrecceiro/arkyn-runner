// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using Arkyn.Runner.Diagnostico;

namespace Arkyn.Runner.Hud;

/// <summary>
/// O ícone da pílula de aviso (§6.4 "pílulas de aviso"). (T-102) O triângulo do problema tem duas cores: <see cref="Falha"/>
/// (o que o jogador pediu não foi feito: em <c>erro</c>, 3 s) e <see cref="Alerta"/> (nada se perdeu: em <c>alerta</c>, 1,5 s).
/// </summary>
internal enum IconeAviso { Salvo, Carregado, Slot, Captura, Reiniciado, Falha, Alerta, Conquista }

/// <summary>Um aviso na tela: o texto e o ícone.</summary>
/// <param name="Desfazer">
/// (T-134, 3A) Carregou um slot num sistema com rewind: a pílula ganha "Segure &lt;combo do rebobinar&gt; para desfazer"
/// e fica <see cref="AvisosHud.DuracaoDesfazerS"/>.
/// </param>
/// <param name="Miniatura">(T-201) Salvou ou carregou um slot numerado: o PNG dele (o quadro cru) vai no lugar do ícone.</param>
internal readonly record struct Aviso(string Texto, IconeAviso Icone, bool Desfazer = false, string? Miniatura = null);

/// <summary>
/// Pílulas de aviso das funções da central (§6.4, T-096): uma por vez no alto, e a mais nova substitui a anterior.
/// Ficam <see cref="DuracaoS"/>, e as falhas <see cref="DuracaoFalhaS"/> (T-102). Pode ser chamada de qualquer thread
/// (o salvar responde da thread de saves); o HUD lê a cada quadro. Cada aviso também vai para o log, para os testes e o
/// diagnóstico.
/// </summary>
internal sealed class AvisosHud
{
    public const double DuracaoS = 1.5;

    /// <summary>(T-102) Uma falha que o jogador não esperava fica o dobro, para dar tempo de ler.</summary>
    public const double DuracaoFalhaS = 3;

    private readonly Lock _trava = new();
    private readonly Func<double> _agora;
    private Aviso? _aviso;
    private double _desde;
    private long _serie;

    public AvisosHud(Func<double>? agora = null)
    {
        var relogio = Stopwatch.StartNew();
        _agora = agora ?? (() => relogio.Elapsed.TotalSeconds);
    }

    /// <summary>(T-134) O "Slot N carregado · Segure … para desfazer" fica 8 s: o tempo de perceber o engano e rebobinar.</summary>
    public const double DuracaoDesfazerS = 8;

    /// <summary>Quanto tempo a pílula com esse ícone fica na tela.</summary>
    public static double Duracao(IconeAviso icone) => icone is IconeAviso.Falha or IconeAviso.Conquista ? DuracaoFalhaS : DuracaoS;

    /// <summary>Quanto tempo o aviso fica na tela.</summary>
    public static double Duracao(Aviso a) => a.Desfazer ? DuracaoDesfazerS : Duracao(a.Icone);

    public void Mostrar(string texto, IconeAviso icone, bool desfazer = false, string? miniatura = null)
    {
        lock (_trava)
        {
            _aviso = new Aviso(texto, icone, desfazer, miniatura);
            _desde = _agora();
            _serie++;
        }
        Log.Info(desfazer ? $"Aviso: {texto} · segure o rebobinar para desfazer" : $"Aviso: {texto}");
    }

    /// <summary>
    /// (T-134) O rebobinar começou: o "Segure … para desfazer" já serviu e sai (senão voltaria a aparecer ao soltar,
    /// como se o carregar ainda estivesse valendo).
    /// </summary>
    public void DispensarDesfazer()
    {
        lock (_trava)
        {
            if (_aviso is { Desfazer: true })
            {
                _aviso = null;
            }
        }
    }

    /// <summary>(T-104) Quantos avisos já foram mostrados: um aviso novo com o mesmo texto também esconde a cola de atalhos.</summary>
    public long Serie
    {
        get
        {
            lock (_trava)
            {
                return _serie;
            }
        }
    }

    /// <summary>O aviso na tela agora, ou nulo depois da <see cref="Duracao"/> dele.</summary>
    public Aviso? Atual
    {
        get
        {
            lock (_trava)
            {
                return _aviso is { } a && _agora() - _desde < Duracao(a) ? a : null;
            }
        }
    }
}

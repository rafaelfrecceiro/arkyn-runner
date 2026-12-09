// SPDX-License-Identifier: GPL-2.0-or-later
namespace Arkyn.Runner.Hud;

/// <summary>O indicador do acelerar neste quadro: se aparece, com que opacidade e qual velocidade mostra.</summary>
internal readonly record struct QuadroAcelerar(bool Visivel, double Opacidade, int Velocidade)
{
    public static readonly QuadroAcelerar Escondido = new(false, 0, 0);
}

/// <summary>
/// (v20, DU-37, T-161/T-162; V1 · Chip de vidro, DU-37c) Tempo do indicador do acelerar, em lógica pura
/// (<c>design/indicador-acelerar/especificacao.md</c> §3). Só a opacidade muda, nada se move:
/// <list type="bullet">
/// <item>ligar (atalho ou a volta do painel, T-163): de onde estiver a 100% em 200 ms, aceso 1,2 s e assenta no repouso
/// (72%) em 400 ms, na <c>ease-suave</c>;</item>
/// <item>trocar a velocidade ligado: o número novo de uma vez, a 100% em 120 ms, aceso 1,2 s e assenta em 400 ms;</item>
/// <item>desligar (atalho, carregar, reiniciar, sair ou o painel abrindo): de onde estiver a 0 em 160 ms. Não mostra "1×".</item>
/// </list>
/// O Rebobinando e as pílulas de aviso não mexem nele: o acelerar segue ligado por baixo do rewind.
/// </summary>
internal sealed class IndicadorAcelerar
{
    public const double SubidaS = 0.2;
    public const double SubidaTrocaS = 0.12;
    public const double AcesoS = 1.2;
    public const double AssentarS = 0.4;
    public const double DescidaS = 0.16;
    public const double Repouso = 0.72; // --opacity-hud-repouso
    public const double Aceso = 1.0; // --opacity-hud-aceso

    private bool _ligado;
    private int _velocidade;
    private double? _t0;
    private double _o0;
    private double _subida;

    /// <summary>A velocidade do número na textura (a última mostrada; segue na descida).</summary>
    public int Velocidade => _velocidade;

    /// <summary>
    /// O painel abriu e fechou (o indicador sumiu com o HUD): esquece o que estava na tela. Se o acelerar religou na volta
    /// (T-163), o próximo <see cref="Observar"/> acende do zero, como no ligar; se não, não sobra descida para ver.
    /// </summary>
    public void Esconder()
    {
        _ligado = false;
        _t0 = null;
    }

    /// <summary>Uma vez por quadro, com o estado do laço (<c>Aceleracao.Ativa</c> e <c>Aceleracao.Velocidade</c>).</summary>
    public void Observar(bool ativo, int velocidade, double agora)
    {
        if (ativo && (!_ligado || velocidade != _velocidade))
        {
            var o = Quadro(agora).Opacidade;
            _subida = _ligado ? SubidaTrocaS : SubidaS;
            _ligado = true;
            _velocidade = velocidade;
            _o0 = o;
            _t0 = agora;
        }
        else if (!ativo && _ligado)
        {
            _o0 = Quadro(agora).Opacidade;
            _ligado = false;
            _t0 = agora;
        }
    }

    public QuadroAcelerar Quadro(double agora)
    {
        if (_t0 is not { } t0)
        {
            return QuadroAcelerar.Escondido;
        }
        var t = Math.Max(0, agora - t0);
        if (!_ligado)
        {
            if (t >= DescidaS || _o0 <= 0)
            {
                return QuadroAcelerar.Escondido;
            }
            return new QuadroAcelerar(true, _o0 * (1 - Curva.Suave(t / DescidaS)), _velocidade);
        }
        double o;
        if (t < _subida)
        {
            o = _o0 + ((Aceso - _o0) * Curva.Suave(t / _subida));
        }
        else if (t < _subida + AcesoS)
        {
            o = Aceso;
        }
        else if (t < _subida + AcesoS + AssentarS)
        {
            o = Aceso - ((Aceso - Repouso) * Curva.Suave((t - _subida - AcesoS) / AssentarS));
        }
        else
        {
            o = Repouso;
        }
        return new QuadroAcelerar(true, o, _velocidade);
    }

    /// <summary>Ligado e parado no repouso (a hora da foto <c>hud-acelerando.png</c>).</summary>
    public bool EmRepouso(double agora) => _ligado && _t0 is { } t0 && agora - t0 >= _subida + AcesoS + AssentarS;

    /// <summary>Ligado e parado no aceso (a hora da foto da volta do painel).</summary>
    public bool AcesoParado(double agora) => _ligado && _t0 is { } t0 && agora - t0 >= _subida && agora - t0 < _subida + AcesoS;
}

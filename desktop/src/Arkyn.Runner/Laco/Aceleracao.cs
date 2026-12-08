// SPDX-License-Identifier: GPL-2.0-or-later
using System.Globalization;

namespace Arkyn.Runner.Laco;

/// <summary>Uma aceleração medida (do aperto ao soltar).</summary>
/// <param name="Pedida">Velocidade do painel no aperto (<c>painel.velocidade</c>).</param>
/// <param name="Medida">Quadros de jogo rodados ÷ quadros que o 1× rodaria no mesmo tempo.</param>
/// <param name="PiorSegundo">Menor velocidade numa janela de 1 s (0 se a aceleração durou menos de 1 s).</param>
internal readonly record struct AceleracaoMedida(int Pedida, double Medida, double PiorSegundo, double Segundos, long QuadrosJogo)
{
    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"pedida {Pedida}x, medida {Medida:0.00}x, pior segundo {(PiorSegundo > 0 ? PiorSegundo.ToString("0.00", CultureInfo.InvariantCulture) + "x" : "-")}, {Segundos:0.0} s, {QuadrosJogo} quadros de jogo");
}

/// <summary>
/// Aceleração segurando o M2 (§6.4, T-031): enquanto <see cref="Ativa"/>, o laço roda <see cref="Velocidade"/>
/// <c>retro_run</c> por quadro de relógio, mostra só o último e descarta o áudio. Mede a velocidade real contra o 1× do
/// laço (<paramref name="quadrosPorSegundo1x"/>: o fps efetivo do ritmo, que no modo sincronizado é o da tela, não o do
/// núcleo), no total e no pior segundo, para o aceite "12× sem cair abaixo de 11×". Pura: o relógio vem de fora.
/// </summary>
internal sealed class Aceleracao(double quadrosPorSegundo1x)
{
    private double _inicio;
    private long _quadros;
    private double _inicioJanela;
    private long _quadrosJanela;
    private double _piorJanela;

    public bool Ativa { get; private set; }

    /// <summary>Velocidade desta aceleração (fixada no aperto; o painel só muda a próxima).</summary>
    public int Velocidade { get; private set; } = 1;

    /// <summary>Medição da última aceleração terminada.</summary>
    public AceleracaoMedida? Ultima { get; private set; }

    /// <summary>Aperto do M2. Falso se já estava acelerando.</summary>
    public bool Comecar(int velocidade, double agora)
    {
        if (Ativa)
        {
            return false;
        }
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(velocidade);
        Ativa = true;
        Velocidade = velocidade;
        _inicio = _inicioJanela = agora;
        _quadros = _quadrosJanela = 0;
        _piorJanela = 0;
        return true;
    }

    /// <summary>Quadros de jogo rodados numa volta do laço (só conta enquanto <see cref="Ativa"/>).</summary>
    public void Contar(int quadrosJogo, double agora)
    {
        if (!Ativa)
        {
            return;
        }
        _quadros += quadrosJogo;
        _quadrosJanela += quadrosJogo;
        var janela = agora - _inicioJanela;
        if (janela >= 1.0)
        {
            var v = _quadrosJanela / (janela * quadrosPorSegundo1x);
            _piorJanela = _piorJanela == 0 ? v : Math.Min(_piorJanela, v);
            _inicioJanela = agora;
            _quadrosJanela = 0;
        }
    }

    /// <summary>Soltar o M2 (ou o painel abriu). Nulo se não estava acelerando.</summary>
    public AceleracaoMedida? Terminar(double agora)
    {
        if (!Ativa)
        {
            return null;
        }
        Ativa = false;
        var segundos = agora - _inicio;
        var medida = segundos > 0 ? _quadros / (segundos * quadrosPorSegundo1x) : 0;
        Ultima = new AceleracaoMedida(Velocidade, medida, _piorJanela, segundos, _quadros);
        Velocidade = 1;
        return Ultima;
    }
}

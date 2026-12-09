// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using System.Globalization;
using Arkyn.Core.Contrato.Pipe;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Entrada;
using Arkyn.Runner.Libretro;
using Arkyn.Runner.Pipe;

namespace Arkyn.Runner.Painel;

/// <summary>
/// Abre e fecha o painel do lado do Runner (§6.4, spike T-009): pausa, grava o quadro, dá permissão de primeiro
/// plano ao Shell e emite <c>painel</c>; no <c>retomar</c>, volta à frente e arma o latch.
/// As linhas <c>[janelas]</c> do log levam o relógio de alto desempenho (QPC, o mesmo em todos os processos), que o
/// Shell cruza com os seus tempos para medir cada fase.
/// </summary>
internal sealed class SessaoPainel(CanalPipe canal, nint hwnd, string pastaTmp, EntradaComLatch entrada)
{
    private readonly VoltaAoPrimeiroPlano _volta = new(new JanelaWin32(hwnd));
    private int _n;

    public bool Aberto { get; private set; }

    public void Pronto(string nucleo)
    {
        canal.Enviar(new RunnerPronto(hwnd, nucleo));
        Log.Info(Linha($"pronto hwnd={hwnd} pidShell={canal.PidShell} t={Stopwatch.GetTimestamp()}"));
    }

    /// <param name="qpcEvento">Momento do botão pela SDL, convertido para QPC.</param>
    /// <param name="slots">Os slots do jogo no formato do contrato (vazio nos spikes).</param>
    /// <param name="velocidade">A velocidade do M2 (§7.2 <c>velocidade</c>).</param>
    /// <param name="discos">(v9) Os discos do jogo; nulo num jogo de um disco só.</param>
    public void Abrir(Nucleo nucleo, long qpcEvento, IReadOnlyList<Slot> slots, int velocidade, Discos? discos = null)
    {
        var tratado = Stopwatch.GetTimestamp();
        _volta.Cancelar(); // B-012: painel de novo antes de o jogo conseguir a frente
        Aberto = true;
        _n++;
        var nome = $"quadro-{_n}.png";
        if (nucleo.LarguraQuadro > 0)
        {
            QuadroPng.Gravar(Path.Combine(pastaTmp, nome), nucleo.Quadro, nucleo.LarguraQuadro, nucleo.AlturaQuadro, nucleo.Formato);
        }
        var gravado = Stopwatch.GetTimestamp();
        var permitiu = Foco.PermitirPrimeiroPlano(canal.PidShell);
        canal.Enviar(new RunnerPainel(nome, slots, velocidade, discos));
        var enviado = Stopwatch.GetTimestamp();
        Log.Info(Linha($"painel n={_n} evento={qpcEvento} tratado={tratado} quadroMs={Ms(gravado - tratado)} enviado={enviado} permitiu={permitiu}"));
    }

    /// <param name="agora">Relógio do laço, em segundos (as novas tentativas de primeiro plano contam a partir dele).</param>
    public void Retomar(double agora)
    {
        var recebido = Stopwatch.GetTimestamp();
        var foco = _volta.Comecar(agora);
        var emFoco = Stopwatch.GetTimestamp();
        var presos = entrada.Armar();
        Aberto = false;
        Log.Info(Linha($"retomado n={_n} recebido={recebido} foco={foco} emFoco={emFoco} presos=0x{presos:X4} repeticoesDescartadas={GanchoTeclado.Descartadas}"));
        if (!foco)
        {
            Log.Aviso(Linha($"primeiro plano recusado no retomar n={_n} (outra janela na frente?): o jogo subiu sem ativar e tenta de novo a cada {VoltaAoPrimeiroPlano.IntervaloS * 1000:0} ms"));
        }
    }

    /// <summary>B-012: com o jogo de volta e ainda fora da frente, tenta de novo e, no pior caso, pisca na barra de tarefas.</summary>
    public void Vigiar(double agora)
    {
        switch (_volta.Vigiar(agora))
        {
            case ResultadoVolta.Conseguiu:
                Log.Info(Linha($"primeiro plano n={_n} tentativas={_volta.Tentativas}"));
                break;
            case ResultadoVolta.ComecouAPiscar:
                Log.Aviso(Linha($"primeiro plano ainda recusado n={_n} depois de {VoltaAoPrimeiroPlano.PiscarAposS:0} s: piscando na barra de tarefas"));
                break;
            case ResultadoVolta.Desistiu:
                Log.Aviso(Linha($"primeiro plano recusado n={_n} por {VoltaAoPrimeiroPlano.DesistirAposS:0} s: para de tentar (segue piscando até ganhar o foco)"));
                break;
        }
    }

    /// <summary>O que chega ao núcleo, para provar que o botão que fechou o painel não passou.</summary>
    public static void RegistrarNucleo(ushort botoes) =>
        Log.Info(Linha($"nucleo botoes=0x{botoes:X4} t={Stopwatch.GetTimestamp()}"));

    private static string Ms(long ticks) => (ticks * 1000.0 / Stopwatch.Frequency).ToString("0.00", CultureInfo.InvariantCulture);

    private static string Linha(string texto) => "[janelas] " + texto;
}

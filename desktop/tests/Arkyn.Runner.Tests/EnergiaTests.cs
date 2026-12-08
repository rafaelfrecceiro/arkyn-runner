// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.InteropServices;
using Arkyn.Runner.Energia;

namespace Arkyn.Runner.Tests;

/// <summary>
/// T-034: tradução das mensagens de energia, a regra (grava uma vez na passagem para "parado", retoma quando a tela
/// volta) e a janela escondida recebendo <c>WM_POWERBROADCAST</c> simulados, sem apagar a tela nem suspender o PC.
/// </summary>
public sealed partial class EnergiaTests
{
    [Theory]
    [InlineData(0u, (int)EventoEnergia.TelaApagou)]
    [InlineData(1u, (int)EventoEnergia.TelaAcendeu)]
    [InlineData(2u, (int)EventoEnergia.TelaAcendeu)] // esmaecida: ainda ligada
    public void Estado_da_tela_vira_evento(uint estado, int esperado) =>
        Assert.Equal((EventoEnergia)esperado, TraducaoEnergia.Traduzir(TraducaoEnergia.PbtPowerSettingChange, TraducaoEnergia.AjusteTela(estado)));

    [Fact]
    public void Suspensao_e_volta_viram_evento_e_o_resto_e_ignorado()
    {
        Assert.Equal(EventoEnergia.Suspendendo, TraducaoEnergia.Traduzir(TraducaoEnergia.PbtApmSuspend, []));
        Assert.Equal(EventoEnergia.Retomou, TraducaoEnergia.Traduzir(TraducaoEnergia.PbtApmResumeAutomatic, []));
        Assert.Equal(EventoEnergia.Retomou, TraducaoEnergia.Traduzir(TraducaoEnergia.PbtApmResumeSuspend, []));
        Assert.Null(TraducaoEnergia.Traduzir(0x000A, [])); // PBT_APMPOWERSTATUSCHANGE (bateria)

        var outroGuid = TraducaoEnergia.AjusteTela(0);
        outroGuid[0] ^= 0xFF; // outro ajuste de energia (ex.: plano ativo)
        Assert.Null(TraducaoEnergia.Traduzir(TraducaoEnergia.PbtPowerSettingChange, outroGuid));
        Assert.Null(TraducaoEnergia.Traduzir(TraducaoEnergia.PbtPowerSettingChange, TraducaoEnergia.AjusteTela(0)[..20]));
    }

    [Fact]
    public void Grava_uma_vez_ao_parar_e_retoma_quando_a_tela_volta()
    {
        var p = new PoliticaEnergia();

        Assert.Equal(AcaoEnergia.Nada, p.Tratar(EventoEnergia.TelaAcendeu)); // aviso inicial do registro
        Assert.Equal(AcaoEnergia.GravarEPausar, p.Tratar(EventoEnergia.TelaApagou));
        Assert.True(p.Pausado);
        Assert.Equal(AcaoEnergia.Nada, p.Tratar(EventoEnergia.TelaApagou)); // repetido
        Assert.Equal(AcaoEnergia.Nada, p.Tratar(EventoEnergia.Suspendendo)); // já gravou ao apagar
        Assert.Equal(AcaoEnergia.Retomar, p.Tratar(EventoEnergia.Retomou));
        Assert.False(p.Pausado);

        Assert.Equal(AcaoEnergia.GravarEPausar, p.Tratar(EventoEnergia.Suspendendo)); // suspensão sem a tela apagar antes
        Assert.Equal(AcaoEnergia.Nada, p.Tratar(EventoEnergia.Suspendendo)); // broadcast + registro
        Assert.Equal(AcaoEnergia.Retomar, p.Tratar(EventoEnergia.Retomou));
        Assert.Equal(AcaoEnergia.GravarEPausar, p.Tratar(EventoEnergia.TelaApagou));
        Assert.Equal(AcaoEnergia.Retomar, p.Tratar(EventoEnergia.TelaAcendeu));
    }

    [Fact]
    public void Energia_no_jogo_grava_antes_de_pausar_e_conta_cada_parada()
    {
        var ordem = new List<string>();
        EnergiaNoJogo? e = null;
        e = new EnergiaNoJogo(() =>
        {
            ordem.Add($"gravou (pausado={e!.Pausado})");
            return true;
        }, comJanela: false);

        e.Tratar(EventoEnergia.TelaApagou);
        e.Tratar(EventoEnergia.Suspendendo);
        Assert.True(e.Pausado);
        e.Tratar(EventoEnergia.Retomou);
        e.Tratar(EventoEnergia.Suspendendo);

        Assert.Equal(2, e.Gravacoes);
        Assert.Equal(["gravou (pausado=True)", "gravou (pausado=True)"], ordem);
    }

    /// <summary>
    /// A janela de verdade, na thread do teste: <c>SendMessage</c> chama o procedimento na hora (mesma thread), com um
    /// <c>POWERBROADCAST_SETTING</c> montado aqui, igual ao que o Windows manda ao apagar a tela.
    /// </summary>
    [Fact]
    public unsafe void Janela_recebe_os_avisos_simulados()
    {
        var eventos = new List<EventoEnergia>();
        using var janela = new JanelaEnergia(eventos.Add);
        Assert.True(janela.Registrada);
        eventos.Clear(); // o registro pode mandar o estado atual da tela (ligada)

        foreach (var estado in new uint[] { 0, 1 })
        {
            fixed (byte* ajuste = TraducaoEnergia.AjusteTela(estado))
            {
                Assert.Equal(1, SendMessageW(janela.Hwnd, TraducaoEnergia.WmPowerBroadcast, TraducaoEnergia.PbtPowerSettingChange, (nint)ajuste));
            }
        }
        SendMessageW(janela.Hwnd, TraducaoEnergia.WmPowerBroadcast, TraducaoEnergia.PbtApmSuspend, 0);
        SendMessageW(janela.Hwnd, TraducaoEnergia.WmPowerBroadcast, TraducaoEnergia.PbtApmResumeAutomatic, 0);
        SendMessageW(janela.Hwnd, TraducaoEnergia.WmPowerBroadcast, 0x000A, 0); // ignorado

        Assert.Equal([EventoEnergia.TelaApagou, EventoEnergia.TelaAcendeu, EventoEnergia.Suspendendo, EventoEnergia.Retomou], eventos);
    }

    [LibraryImport("user32.dll")]
    private static partial nint SendMessageW(nint hwnd, uint msg, nint wParam, nint lParam);
}

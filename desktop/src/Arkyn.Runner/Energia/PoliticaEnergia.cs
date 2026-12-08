// SPDX-License-Identifier: GPL-2.0-or-later
using System.Buffers.Binary;

namespace Arkyn.Runner.Energia;

/// <summary>O que o Windows avisou sobre a energia (§6.4, T-034).</summary>
internal enum EventoEnergia
{
    /// <summary><c>GUID_CONSOLE_DISPLAY_STATE</c> = 0: a tela apagou (plano de energia, botão, tampa, Modern Standby).</summary>
    TelaApagou,

    /// <summary><c>GUID_CONSOLE_DISPLAY_STATE</c> = 1 (ligada) ou 2 (esmaecida, mas ligada).</summary>
    TelaAcendeu,

    /// <summary><c>PBT_APMSUSPEND</c>: a máquina vai suspender.</summary>
    Suspendendo,

    /// <summary><c>PBT_APMRESUMEAUTOMATIC</c> ou <c>PBT_APMRESUMESUSPEND</c>: voltou da suspensão.</summary>
    Retomou,
}

/// <summary>O que o laço faz com o aviso.</summary>
internal enum AcaoEnergia
{
    Nada,

    /// <summary>Grava o auto-save (e o <c>.srm</c>) já, de forma síncrona, e pausa o jogo.</summary>
    GravarEPausar,

    /// <summary>Tira a pausa: a tela voltou.</summary>
    Retomar,
}

/// <summary>
/// Tradução das mensagens <c>WM_POWERBROADCAST</c> (puro, para os testes passarem bytes de verdade sem desligar nada).
/// </summary>
internal static class TraducaoEnergia
{
    public const uint WmPowerBroadcast = 0x0218;
    public const nint PbtApmSuspend = 0x0004;
    public const nint PbtApmResumeSuspend = 0x0007;
    public const nint PbtApmResumeAutomatic = 0x0012;
    public const nint PbtPowerSettingChange = 0x8013;

    /// <summary>GUID_CONSOLE_DISPLAY_STATE (winnt.h): estado da tela do console (0 apagada, 1 ligada, 2 esmaecida).</summary>
    public static readonly Guid TelaDoConsole = new("6FE69556-704A-47A0-8F24-C28D936FDA47");

    /// <param name="wParam">O evento (<c>PBT_*</c>).</param>
    /// <param name="ajuste">
    /// Só no <c>PBT_POWERSETTINGCHANGE</c>: os bytes do <c>POWERBROADCAST_SETTING</c> (GUID de 16 bytes, <c>DataLength</c>
    /// de 4 e os dados).
    /// </param>
    public static EventoEnergia? Traduzir(nint wParam, ReadOnlySpan<byte> ajuste)
    {
        switch (wParam)
        {
            case PbtApmSuspend:
                return EventoEnergia.Suspendendo;
            case PbtApmResumeAutomatic or PbtApmResumeSuspend:
                return EventoEnergia.Retomou;
            case PbtPowerSettingChange when ajuste.Length >= 24 && new Guid(ajuste[..16]) == TelaDoConsole
                && BinaryPrimitives.ReadUInt32LittleEndian(ajuste[16..]) >= 4:
                return BinaryPrimitives.ReadUInt32LittleEndian(ajuste[20..]) == 0 ? EventoEnergia.TelaApagou : EventoEnergia.TelaAcendeu;
            default:
                return null;
        }
    }

    /// <summary>Monta um <c>POWERBROADCAST_SETTING</c> do estado da tela (os testes simulam o Windows com ele).</summary>
    public static byte[] AjusteTela(uint estado)
    {
        var b = new byte[24];
        TelaDoConsole.TryWriteBytes(b);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(16), 4);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(20), estado);
        return b;
    }
}

/// <summary>
/// Regra de energia do jogo (§6.4, RN-02): tela apagando ou suspensão pausa o jogo e grava o auto-save uma vez, na
/// passagem de "jogando" para "parado"; avisos repetidos (o broadcast e o registro chegam os dois; tela apagada e
/// depois a suspensão) não gravam de novo. A tela voltando ou a volta da suspensão retomam.
/// </summary>
internal sealed class PoliticaEnergia
{
    private bool _telaApagada;
    private bool _suspenso;

    public bool Pausado => _telaApagada || _suspenso;

    public AcaoEnergia Tratar(EventoEnergia evento)
    {
        var antes = Pausado;
        switch (evento)
        {
            case EventoEnergia.TelaApagou:
                _telaApagada = true;
                break;
            case EventoEnergia.TelaAcendeu:
                _telaApagada = false;
                break;
            case EventoEnergia.Suspendendo:
                _suspenso = true;
                break;
            case EventoEnergia.Retomou:
                // Quem acorda a máquina é o jogador: retoma mesmo se o aviso de tela ligada ainda não chegou (senão
                // um aviso perdido deixaria o jogo pausado para sempre).
                _suspenso = false;
                _telaApagada = false;
                break;
        }
        return (antes, Pausado) switch
        {
            (false, true) => AcaoEnergia.GravarEPausar,
            (true, false) => AcaoEnergia.Retomar,
            _ => AcaoEnergia.Nada,
        };
    }
}

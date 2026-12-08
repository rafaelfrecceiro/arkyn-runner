// SPDX-License-Identifier: GPL-2.0-or-later
namespace Arkyn.Runner.Entrada;

/// <summary>
/// Latch de botões (§6.4, ADR-006): na volta do painel, todo botão que já estava apertado fica preso e é ignorado
/// até ser solto. Assim o B que fechou o painel não chega ao jogo, e um toque novo depois de soltar chega normal.
/// </summary>
internal sealed class Latch
{
    private ushort _presos;

    /// <summary>Botões presos agora (bit n = RETRO_DEVICE_ID_JOYPAD n).</summary>
    public ushort Presos => _presos;

    /// <summary>Prende tudo o que está apertado neste instante.</summary>
    public void Armar(ushort apertados) => _presos = apertados;

    /// <summary>Solta da trava o que já foi solto e devolve o que pode chegar ao jogo.</summary>
    public ushort Filtrar(ushort apertados)
    {
        _presos &= apertados;
        return (ushort)(apertados & ~_presos);
    }
}

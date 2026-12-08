// SPDX-License-Identifier: GPL-2.0-or-later
namespace Arkyn.Runner.Entrada;

/// <summary>Fonte do estado do RetroPad que o núcleo lê em <c>input_state</c>.</summary>
internal interface IEntradaRetroPad
{
    /// <summary>Chamado no <c>input_poll</c>: congela o estado do quadro.</summary>
    void Atualizar();

    /// <summary>Bits dos botões do RetroPad (bit n = RETRO_DEVICE_ID_JOYPAD n) da porta.</summary>
    ushort Botoes(uint porta);

    /// <summary>Eixo analógico (RETRO_DEVICE_ANALOG): índice 0 = esquerdo, 1 = direito; id 0 = X, 1 = Y.</summary>
    short Analogico(uint porta, uint indice, uint id);
}

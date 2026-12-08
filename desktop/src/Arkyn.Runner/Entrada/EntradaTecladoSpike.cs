// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.InteropServices;
using Arkyn.Runner.Libretro;

namespace Arkyn.Runner.Entrada;

/// <summary>
/// SÓ PARA O SPIKE T-009 (<c>--teclado-retropad</c>): teclado como RetroPad, no layout padrão do RetroArch
/// (Z = B, X = A, A = Y, S = X, Q = L, W = R, Enter = Start, Shift direito = Select, setas = direcional).
/// No produto o teclado nunca chega ao núcleo (RN-03). Existe para provar o latch num PC sem controle: lê o estado
/// físico (<c>GetAsyncKeyState</c>), como a SDL lê o gamepad com eventos em segundo plano ligados.
/// </summary>
internal sealed partial class EntradaTecladoSpike : IEntradaRetroPad
{
    private static readonly (int Vk, uint Botao)[] Mapa =
    [
        (0x5A, Retro.B), (0x58, Retro.A), (0x41, Retro.Y), (0x53, Retro.X), (0x51, Retro.L), (0x57, Retro.R),
        (0x0D, Retro.Start), (0xA1, Retro.Select),
        (0x26, Retro.Cima), (0x28, Retro.Baixo), (0x25, Retro.Esquerda), (0x27, Retro.Direita),
    ];

    private ushort _mascara;

    public void Atualizar()
    {
        ushort m = 0;
        foreach (var (vk, botao) in Mapa)
        {
            if ((GetAsyncKeyState(vk) & 0x8000) != 0)
            {
                m |= (ushort)(1 << (int)botao);
            }
        }
        _mascara = m;
    }

    public ushort Botoes(uint porta) => porta == 0 ? _mascara : (ushort)0;

    public short Analogico(uint porta, uint indice, uint id) => 0;

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int vKey);
}

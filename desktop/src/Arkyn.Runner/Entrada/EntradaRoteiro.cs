// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Libretro;

namespace Arkyn.Runner.Entrada;

/// <summary>
/// Entrada determinística por número de quadro, para os testes headless: o mesmo roteiro repetido a partir do
/// mesmo quadro tem que produzir os mesmos quadros de vídeo.
/// Padrão: Start nos quadros 30–35 e 90–95 (sai da tela de título), depois um botão diferente a cada 20 quadros.
/// </summary>
internal sealed class EntradaRoteiro : IEntradaRetroPad
{
    private static readonly uint[] Ciclo = [Retro.A, Retro.Direita, Retro.B, Retro.Esquerda, Retro.Start, Retro.Cima, Retro.A, Retro.Baixo];

    private ushort _atual;

    /// <summary>Quadro corrente (avança a cada <see cref="Atualizar"/>, que o núcleo chama uma vez por quadro).</summary>
    public long Quadro { get; set; }

    public static ushort BotoesNoQuadro(long q)
    {
        if (q is >= 30 and < 36 or >= 90 and < 96)
        {
            return 1 << (int)Retro.Start;
        }
        if (q < 120)
        {
            return 0;
        }
        var fase = q % 20;
        return fase < 6 ? (ushort)(1 << (int)Ciclo[(q / 20) % Ciclo.Length]) : (ushort)0;
    }

    public void Atualizar()
    {
        _atual = BotoesNoQuadro(Quadro);
        Quadro++;
    }

    public ushort Botoes(uint porta) => porta == 0 ? _atual : (ushort)0;

    public short Analogico(uint porta, uint indice, uint id) => 0;
}

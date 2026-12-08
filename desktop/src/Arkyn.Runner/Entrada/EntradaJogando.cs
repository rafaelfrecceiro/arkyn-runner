// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Libretro;

namespace Arkyn.Runner.Entrada;

/// <summary>
/// Roteiro determinístico para medir o rewind com o jogo andando (spike T-006). Até o quadro <c>inicio</c>, sai da
/// tela de título: Start em <c>inicio − 170</c> e <c>inicio − 110</c>, A em <c>inicio − 50</c>. Depois nunca aperta
/// Start (que pausa muitos jogos): segura uma direção por 30 quadros (direita, cima, esquerda, baixo) e toca A e B
/// alternados a cada 8 quadros (tiro, pulo, confirmar).
/// </summary>
internal sealed class EntradaJogando(int inicio = 200) : IEntradaRetroPad
{
    private static readonly uint[] Direcoes = [Retro.Direita, Retro.Cima, Retro.Esquerda, Retro.Baixo];

    private ushort _atual;

    public long Quadro { get; set; }

    public ushort BotoesNoQuadro(long q)
    {
        if (q < inicio)
        {
            var antes = inicio - q;
            return antes switch
            {
                > 164 and <= 170 or > 104 and <= 110 => 1 << (int)Retro.Start,
                > 44 and <= 50 => 1 << (int)Retro.A,
                _ => 0,
            };
        }
        var direcao = 1 << (int)Direcoes[(q / 30) % Direcoes.Length];
        var botao = (q % 8) < 3 ? 1 << (int)((q / 8) % 2 == 0 ? Retro.A : Retro.B) : 0;
        return (ushort)(direcao | botao);
    }

    public void Atualizar()
    {
        _atual = BotoesNoQuadro(Quadro);
        Quadro++;
    }

    public ushort Botoes(uint porta) => porta == 0 ? _atual : (ushort)0;

    public short Analogico(uint porta, uint indice, uint id) => 0;
}

// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using Arkyn.Runner.Libretro;

namespace Arkyn.Runner.Entrada;

/// <summary>
/// Controle de mentira para provar os atalhos com o Runner de verdade e sem controle no PC (<c>--atalhos-roteiro</c>,
/// aceites da T-032 e da T-096): os botões entram pelo mesmo caminho do controle (latch e <see cref="MaquinaAtalhos"/>).
/// Relógio a partir da primeira leitura (a primeira volta do laço, logo antes do <c>pronto</c>):
/// <list type="bullet">
/// <item>1,0–1,4 s View e 1,1–1,4 s Menu: View + Menu abre o painel;</item>
/// <item>(T-126, liga/desliga) 4,0–4,4 s View e 4,1–4,4 s RT: View + RT liga a aceleração; 6,2–6,6 s View e
/// 6,3–6,6 s RT: desliga (~2,2 s acelerando: o chip da T-162 acende, assenta no repouso e a foto <c>hud-acelerando</c>
/// sai);</item>
/// <item>(T-096, padrão v7) 7,0 s View + RB salva no slot atual; 7,8 s View + → vai ao próximo slot; 8,6 s View + LB
/// carrega (o slot novo, em geral vazio); 9,4 s View + ← volta ao slot salvo; 10,2 s View + LB carrega;</item>
/// <item>(T-096, se o pedido mapear) 11,0 s e 11,5 s R3 sozinho (captura) e 12,4 s View + Y (sair do jogo).</item>
/// </list>
/// Com o painel aberto o laço não lê o controle, então os tempos acima contam com o painel fechado logo (o teste
/// responde <c>retomar</c> na hora).
/// </summary>
internal sealed class EntradaRoteiroAtalhos : IEntradaRetroPad
{
    private const ushort View = 1 << (int)Retro.Select, Menu = 1 << (int)Retro.Start, Rt = 1 << (int)Retro.R2;
    private const ushort Rb = 1 << (int)Retro.R, Lb = 1 << (int)Retro.L, Direita = 1 << (int)Retro.Direita, Esquerda = 1 << (int)Retro.Esquerda;
    private const ushort R3 = 1 << (int)Retro.R3, Y = 1 << (int)Retro.X;

    private static readonly (double De, double Ate, ushort Botoes)[] Roteiro =
    [
        (1.0, 1.4, View), (1.1, 1.4, Menu),
        (4.0, 4.4, View), (4.1, 4.4, Rt),
        (6.2, 6.6, View), (6.3, 6.6, Rt),
        (7.0, 7.4, View), (7.1, 7.4, Rb),
        (7.8, 8.2, View), (7.9, 8.2, Direita),
        (8.6, 9.0, View), (8.7, 9.0, Lb),
        (9.4, 9.8, View), (9.5, 9.8, Esquerda),
        (10.2, 10.6, View), (10.3, 10.6, Lb),
        (11.0, 11.2, R3), (11.5, 11.7, R3),
        (12.4, 12.8, View), (12.5, 12.8, Y),
    ];

    private Stopwatch? _relogio;
    private ushort _atual;

    public void Atualizar()
    {
        _relogio ??= Stopwatch.StartNew();
        _atual = BotoesEm(_relogio.Elapsed.TotalSeconds);
    }

    public static ushort BotoesEm(double s)
    {
        ushort m = 0;
        foreach (var (de, ate, botoes) in Roteiro)
        {
            if (s >= de && s < ate)
            {
                m |= botoes;
            }
        }
        return m;
    }

    public ushort Botoes(uint porta) => porta == 0 ? _atual : (ushort)0;

    public short Analogico(uint porta, uint indice, uint id) => 0;
}

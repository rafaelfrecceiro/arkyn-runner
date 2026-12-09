// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Contrato.Ponte;
using EntradaAtalho = Arkyn.Core.Contrato.Ponte.Entrada;

namespace Arkyn.Runner.Hud;

/// <summary>
/// (v21, ADR-025, T-177) Os botões do controle que o núcleo de um sistema usa para o que o controle do Xbox não tem, para a
/// cola do HUD (só com o controle), no máximo <see cref="Maximo"/>. (B-093, design.md v1.12) Formam um bloco próprio
/// depois do divisor, para o bloco de fábrica ficar inteiro com o View escrito uma vez; Salvar e Carregar saem da cola
/// (ficam no painel) e, no corte, as teclas do sistema nunca saem (saem Acelerar e depois Rebobinar).
/// </summary>
/// <remarks>
/// Conferidos nos builds fixados: no <b>Stella</b> 40f6c59 (<c>libretro.cxx</c>, <c>update_input</c>), Select = Select (no
/// Arkyn, chega ao soltar o View), Reset = Start (Menu), Cor = L3, P&amp;B = R3, dificuldade esquerda A/B = L1/L2 e
/// direita A/B = R1/R2; no <b>a5200</b> 40c6f2f, o controle padrão é o "OSD Keypad": L1 mostra e esconde o teclado na
/// tela (←/→ escolhe, A digita), o analógico direito digita 1–9, X/Y = # e *, R1/R2/R3 = 0/1/5, L2/L3 = 3/7, Select =
/// Pausa e Start = Start. Na cola do 2600 vão Reset e Select (os que todo jogo usa); Cor/P&amp;B e as dificuldades ficam em
/// <see cref="ChavesAtari2600"/> para a cola do painel e a ajuda.
/// </remarks>
internal static class ColaSistema
{
    /// <summary>Quantos botões do sistema entram na cola do HUD.</summary>
    public const int Maximo = 2;

    /// <summary>Todas as chaves do console do 2600 no Stella fixado, na ordem de importância.</summary>
    public static IReadOnlyList<ItemCola> ChavesAtari2600 { get; } =
    [
        Item("Reset", BotaoPad.Start, "Menu"),
        Item("Select", BotaoPad.Back, "View"),
        Item("Dificuldade A", BotaoPad.LeftShoulder, "LB"),
        Item("Dificuldade B", BotaoPad.LeftTrigger, "LT"),
        Item("Cor", BotaoPad.LeftStick, "LS"),
        Item("P&B", BotaoPad.RightStick, "RS"),
    ];

    public static IReadOnlyList<ItemCola> Itens(SistemaId? sistema) => sistema switch
    {
        SistemaId.A5200 => [Item("Teclado do 5200", BotaoPad.LeftShoulder, "LB")],
        SistemaId.A2600 => [.. ChavesAtari2600.Take(Maximo)],
        _ => [],
    };

    private static ItemCola Item(string rotulo, BotaoPad botao, string glifo) => new(null, rotulo, [EntradaAtalho.DeBotao(botao, glifo)]);
}

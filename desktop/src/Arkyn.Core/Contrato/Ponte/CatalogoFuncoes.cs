// SPDX-License-Identifier: MIT
namespace Arkyn.Core.Contrato.Ponte;

/// <summary>As 10 funções da central de mapeamento (§7.1 v7), na ordem do catálogo (a da tela e a da tabela do Runner).</summary>
public enum FuncaoControle { Painel, Rewind, Acelerar, SalvarRapido, CarregarRapido, SlotAnterior, SlotProximo, Captura, Reiniciar, SairDoJogo }

/// <summary>
/// <c>Aperto</c> = uma vez, no aperto da 2ª entrada (ou da entrada sozinha); <c>Segurar</c> = enquanto o atalho está
/// segurado; <c>Alternar</c> (T-126) = liga/desliga a cada aperto, como o <c>Aperto</c> no gesto (soltar não faz nada e
/// o toque curto do atalho sozinho não abre o painel), mas com estado: o acelerar.
/// </summary>
public enum GatilhoFuncao { Aperto, Segurar, Alternar }

/// <summary>Uma função do catálogo: o campo do <see cref="Controles"/>, o nome na tela, o grupo, o gatilho e o padrão de fábrica.</summary>
public sealed record FuncaoCatalogo(
    FuncaoControle Funcao, string Campo, string Nome, string Grupo, GatilhoFuncao Gatilho, IReadOnlyList<IReadOnlyList<Entrada>> Padrao);

/// <summary>
/// Catálogo das 10 funções (§7.1 v7 "Catálogo", ADR-019), espelho do <c>FUNCOES</c> da UI
/// (<c>ui/src/ponte/contrato.ts</c>): mesmo campo, nome, grupo, gatilho e padrão, na mesma ordem.
/// </summary>
public static class CatalogoFuncoes
{
    private static readonly Entrada View = Entrada.DeBotao(BotaoPad.Back, "View");

    /// <summary>As funções na ordem do catálogo (<c>Todas[(int)f].Funcao == f</c>).</summary>
    public static IReadOnlyList<FuncaoCatalogo> Todas { get; } =
    [
        new(FuncaoControle.Painel, "painel", "Abrir o painel", "No jogo", GatilhoFuncao.Aperto,
            [[View, Entrada.DeBotao(BotaoPad.Start, "Menu")], [Entrada.DeTecla("F1")]]),
        new(FuncaoControle.Rewind, "rewind", "Rebobinar", "No jogo", GatilhoFuncao.Segurar,
            [[View, Entrada.DeBotao(BotaoPad.LeftTrigger, "LT")], [Entrada.DeTecla("Backspace")]]),
        new(FuncaoControle.Acelerar, "acelerar", "Acelerar", "No jogo", GatilhoFuncao.Alternar,
            [[View, Entrada.DeBotao(BotaoPad.RightTrigger, "RT")], [Entrada.DeTecla("Tab")]]),
        new(FuncaoControle.SalvarRapido, "salvarRapido", "Salvar no slot atual", "Saves rápidos", GatilhoFuncao.Aperto,
            [[View, Entrada.DeBotao(BotaoPad.RightShoulder, "RB")], [Entrada.DeTecla("F2")]]),
        new(FuncaoControle.CarregarRapido, "carregarRapido", "Carregar o slot atual", "Saves rápidos", GatilhoFuncao.Aperto,
            [[View, Entrada.DeBotao(BotaoPad.LeftShoulder, "LB")], [Entrada.DeTecla("F4")]]),
        new(FuncaoControle.SlotAnterior, "slotAnterior", "Slot anterior", "Saves rápidos", GatilhoFuncao.Aperto,
            [[View, Entrada.DeBotao(BotaoPad.DpLeft, "←")], [Entrada.DeTecla("F6")]]),
        new(FuncaoControle.SlotProximo, "slotProximo", "Próximo slot", "Saves rápidos", GatilhoFuncao.Aperto,
            [[View, Entrada.DeBotao(BotaoPad.DpRight, "→")], [Entrada.DeTecla("F7")]]),
        new(FuncaoControle.Captura, "captura", "Tirar captura de tela", "Outros", GatilhoFuncao.Aperto, [[Entrada.DeTecla("F8")]]),
        new(FuncaoControle.Reiniciar, "reiniciar", "Reiniciar o jogo", "Outros", GatilhoFuncao.Aperto, []),
        new(FuncaoControle.SairDoJogo, "sairDoJogo", "Sair do jogo (com auto-save)", "Outros", GatilhoFuncao.Aperto, []),
    ];

    /// <summary>
    /// Padrão de fábrica v7 (<c>CONTROLES_PADRAO</c> da UI; <c>ServicoConfig.Padrao</c> e
    /// <c>OpcoesOrquestrador.ControlesPadrao</c>): o atalho do controle primeiro e a tecla depois, e o toque curto ligado.
    /// </summary>
    public static Controles Padrao { get; } = Controles.De(f => De(f).Padrao, toqueAbrePainel: true);

    public static FuncaoCatalogo De(FuncaoControle funcao) => Todas[(int)funcao];
}

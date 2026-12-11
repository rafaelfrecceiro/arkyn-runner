// SPDX-License-Identifier: MIT
namespace Arkyn.Core.Contrato.Ponte;

/// <summary>Uma entrada física por botão do jogo. Campo ausente usa a tecla padrão ou o botão homônimo.</summary>
public sealed record MapaBotoesJogo(
    IReadOnlyDictionary<BotaoPad, string> Teclado,
    IReadOnlyDictionary<BotaoPad, BotaoPad> Controle)
{
    public static MapaBotoesJogo Padrao { get; } = new(
        new Dictionary<BotaoPad, string>(), new Dictionary<BotaoPad, BotaoPad>());

    private static readonly IReadOnlyDictionary<BotaoPad, string> TeclasPadrao = new Dictionary<BotaoPad, string>
    {
        [BotaoPad.A] = "Z",
        [BotaoPad.B] = "X",
        [BotaoPad.X] = "A",
        [BotaoPad.Y] = "S",
        [BotaoPad.Back] = "Right Shift",
        [BotaoPad.Start] = "Return",
        [BotaoPad.LeftShoulder] = "Q",
        [BotaoPad.RightShoulder] = "W",
        [BotaoPad.LeftTrigger] = "1",
        [BotaoPad.RightTrigger] = "2",
        [BotaoPad.LeftStick] = "3",
        [BotaoPad.RightStick] = "4",
        [BotaoPad.DpUp] = "Up",
        [BotaoPad.DpDown] = "Down",
        [BotaoPad.DpLeft] = "Left",
        [BotaoPad.DpRight] = "Right",
    };

    public string Tecla(BotaoPad destino) => Teclado.GetValueOrDefault(destino) ?? TeclasPadrao[destino];

    public BotaoPad Botao(BotaoPad destino) => Controle.GetValueOrDefault(destino, destino);

    public string? Validar()
    {
        if (Teclado is null || Controle is null
            || Teclado.Any(p => !Enum.IsDefined(p.Key) || p.Value is not { Length: > 0 and <= 40 }
                || p.Value != p.Value.Trim() || p.Value.Any(char.IsControl)
                || p.Value is "Escape" or "F5" or "F8" or "Left GUI" or "Right GUI")
            || Controle.Any(p => !Enum.IsDefined(p.Key) || !Enum.IsDefined(p.Value)))
        {
            return "O mapa de botões do jogo contém uma entrada inválida.";
        }
        var botoes = Enum.GetValues<BotaoPad>();
        return botoes.Select(Tecla).Distinct(StringComparer.OrdinalIgnoreCase).Count() != botoes.Length
            || botoes.Select(Botao).Distinct().Count() != botoes.Length
            ? "Cada tecla ou botão pode comandar uma ação do jogo."
            : null;
    }
}

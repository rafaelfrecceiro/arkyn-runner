// SPDX-License-Identifier: MIT
using System.Text.Json.Serialization;

namespace Arkyn.Core.Contrato.Ponte;

/// <summary>
/// Uma entrada física por botão do jogo. Campo ausente usa a tecla padrão ou o botão homônimo. (v14, F21, ADR-029)
/// <c>Turbo</c> = os botões DO JOGO que repetem enquanto segurados (só <see cref="BotoesTurbo"/>, sem repetidos);
/// ausente ou vazio = sem turbo.
/// </summary>
public sealed record MapaBotoesJogo(
    IReadOnlyDictionary<BotaoPad, string> Teclado,
    IReadOnlyDictionary<BotaoPad, BotaoPad> Controle,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<BotaoPad>? Turbo = null)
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

    /// <summary>
    /// (v14) Os botões de ação, os únicos que aceitam turbo; espelho do <c>BOTOES_TURBO</c> da UI (o teste de espelho
    /// cobre). Direcional, Start, Select, L3 e R3 ficam de fora.
    /// </summary>
    public static IReadOnlyList<BotaoPad> BotoesTurbo { get; } =
    [
        BotaoPad.A, BotaoPad.B, BotaoPad.X, BotaoPad.Y,
        BotaoPad.LeftShoulder, BotaoPad.RightShoulder, BotaoPad.LeftTrigger, BotaoPad.RightTrigger,
    ];

    /// <summary>(v14) Frases do Zod para o <c>turbo</c> fora da regra.</summary>
    public const string FraseTurboSoAcao = "O turbo só vale para os botões de ação.";

    public const string FraseTurboRepetido = "Cada botão aparece uma vez no turbo.";

    /// <summary>(v14, DU-43a = 2) Mapas de jogo guardados no <c>botoesJogoPorJogo</c>, no máximo.</summary>
    public const int MapasDeJogoMaximo = 2000;

    public const string FraseChaveJogo = "O mapa de um jogo está com a chave errada.";

    public const string FraseMapasDeJogoDemais = "Há mapas de jogo demais.";

    /// <summary>
    /// (v14, §7.1 "Resolução no <c>jogo.abrir</c>") O mapa que vale para um jogo: o do jogo, senão o do sistema, senão o
    /// global; nulo = o padrão de fábrica no Runner. O escolhido vai inteiro (turbo incluído), sem herdar de outro nível.
    /// </summary>
    public static MapaBotoesJogo? Resolver(Config? config, string chave, SistemaId sistema) =>
        config?.BotoesJogoPorJogo?.GetValueOrDefault(chave)
        ?? config?.BotoesJogoPorSistema?.GetValueOrDefault(sistema)
        ?? config?.BotoesJogo;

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
        if (Turbo is { } turbo)
        {
            if (turbo.Any(b => !BotoesTurbo.Contains(b)))
            {
                return FraseTurboSoAcao;
            }
            if (turbo.Distinct().Count() != turbo.Count)
            {
                return FraseTurboRepetido;
            }
        }
        var botoes = Enum.GetValues<BotaoPad>();
        return botoes.Select(Tecla).Distinct(StringComparer.OrdinalIgnoreCase).Count() != botoes.Length
            || botoes.Select(Botao).Distinct().Count() != botoes.Length
            ? "Cada tecla ou botão pode comandar uma ação do jogo."
            : null;
    }
}

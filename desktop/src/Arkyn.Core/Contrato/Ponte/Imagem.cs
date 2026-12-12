// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Arkyn.Core.Contrato.Ponte;

// v12 (§7.1 "v12", ADR-020): os ajustes de imagem por sistema e a área do jogo na janela. Espelho de
// Proporcao/FiltroId/AjustesImagem/Area em ui/src/ponte/contrato.ts.

/// <summary>v12: a proporção da área, nesta ordem na tela. No fio: <c>nucleo</c>, <c>4:3</c>, <c>pixel</c> e <c>esticar</c>.</summary>
[JsonConverter(typeof(EnumProporcao))]
public enum Proporcao { Nucleo, QuatroPorTres, Pixel, Esticar }

/// <summary>Estrito como os outros enums; só o <c>4:3</c> não sai de uma política de nomes.</summary>
public sealed class EnumProporcao() : EnumEstrito<Proporcao>(new Politica())
{
    private sealed class Politica : JsonNamingPolicy
    {
        public override string ConvertName(string name) => name == nameof(Proporcao.QuatroPorTres) ? "4:3" : CamelCase.ConvertName(name);
    }
}

/// <summary>
/// v12: o catálogo fechado dos filtros, nesta ordem na tela (<c>contrato/fixtures/filtros.json</c>, fonte única do
/// espelho). <c>nitido</c> é o visual de hoje, sem runtime de shader, e a reserva quando um filtro não carrega.
/// </summary>
[JsonConverter(typeof(EnumKebab<FiltroId>))]
public enum FiltroId { Nitido, Crt, CrtCurvo, Lcd, Suave }

/// <summary>v12: a lista dos filtros na ordem do contrato (conferida contra a <c>filtros.json</c>).</summary>
public static class Filtros
{
    public static IReadOnlyList<FiltroId> Todos { get; } = Enum.GetValues<FiltroId>();
}

/// <summary>
/// v12: os ajustes de imagem de um sistema, os 3 obrigatórios. A "suavização" não é campo: pixel duro = Nítido com
/// escala inteira; suave = o filtro Suave. Com <see cref="Proporcao.Esticar"/>, <c>EscalaInteira</c> é ignorada.
/// </summary>
public sealed record AjustesImagem(Proporcao Proporcao, bool EscalaInteira, FiltroId Filtro,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Moldura = false)
{
    /// <summary>O padrão dos 11 sistemas no catálogo (D-3): o visual de hoje.</summary>
    public static AjustesImagem Padrao { get; } = new(Proporcao.Nucleo, EscalaInteira: false, FiltroId.Nitido);
}

/// <summary>v12: um retângulo em px físicos da janela do jogo (tela cheia = o monitor); largura e altura ≥ 1.</summary>
public sealed record Area(int X, int Y, int Largura, int Altura) : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized()
    {
        if (Largura < 1 || Altura < 1)
        {
            throw new JsonException("area: largura e altura precisam ser ≥ 1.");
        }
    }
}

/// <summary>
/// v12: <c>Sistema.imagem</c>, do <c>sistemas.json</c> (obrigatório em todo sistema). <c>Sugerido</c> é o filtro que a UI
/// mostra como "Recomendado para &lt;sistema&gt;", nunca o <c>nitido</c>.
/// </summary>
public sealed record ImagemSistema(AjustesImagem Padrao, FiltroId Sugerido) : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized()
    {
        if (Sugerido == FiltroId.Nitido)
        {
            throw new JsonException("imagem.sugerido não pode ser o nitido.");
        }
    }
}

/// <summary>v12: <c>painel.imagem</c>.</summary>
public sealed record PainelImagemP(AjustesImagem Ajustes);

/// <summary>v12: o quadro da pausa redesenhado com os ajustes novos (URL <c>tmp.arkyn</c>) e a área dele.</summary>
public sealed record PainelImagemR(string Quadro, Area Area);

// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Arkyn.Core.Contrato.Ponte;

/// <summary>Códigos de erro da ponte (§7.1). <c>INVALIDO</c> e <c>INTERNO</c> podem vir de qualquer método.</summary>
[JsonConverter(typeof(EnumMaiusculo<CodigoErro>))]
public enum CodigoErro
{
    Invalido,
    NaoEncontrado,
    BiosAusente,
    NucleoAusente,
    NucleoFalhou,
    RomAusente,
    RomIlegivel,
    JogoRecusado,
    EmuladorFalhou,
    EmuladorTravou,
    SemInternet,
    DownloadFalhou,
    HashDiferente,
    LoginRecusado,
    CotaEsgotada,
    JogoEmCurso,
    SlotOcupado,
    SaveIncompativel,
    DiscoCheio,
    Interno,
    /// <summary>v9: pasta fora do alcance agora (disco desconectado, OneDrive fora): backup e BIOS.</summary>
    PastaInacessivel,
    /// <summary>v11 (§4.8): só no <c>jogo.abrir</c>, com <c>detalhe</c> = <see cref="ConflitoSync"/>.</summary>
    SaveEmConflito,
    /// <summary>v12 (ADR-027): só no <c>jogo.abrir</c>, quando o <c>jogo.cancelar</c> chegou antes da troca para o jogo.</summary>
    AberturaCancelada,
}

/// <summary>O erro único da ponte: <c>mensagem</c> já em pt-BR, pronta para a tela.</summary>
public sealed record Erro(
    CodigoErro Codigo,
    string Mensagem,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JsonObject? Detalhe = null);

/// <summary>Pedido da UI: <c>{ t: 'req', id, m, p? }</c>.</summary>
public sealed record Req(
    string T,
    string Id,
    string M,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JsonObject? P = null) : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized()
    {
        Exigir(T == "req", "t deve ser 'req'");
        Exigir(Id.Length > 0, "id vazio");
        Exigir(M.Length > 0, "m vazio");
    }

    internal static void Exigir(bool condicao, string motivo)
    {
        if (!condicao)
        {
            throw new JsonException($"Envelope fora do contrato: {motivo}.");
        }
    }
}

/// <summary>
/// Resposta do Shell, discriminada por <c>ok</c> (booleano): <c>{ ok: true, r? }</c> ou <c>{ ok: false, erro }</c>.
/// </summary>
/// <remarks>
/// O polimorfismo do System.Text.Json só aceita discriminador texto ou número, então é um record único,
/// e a coerência entre <c>ok</c>, <c>r</c> e <c>erro</c> é conferida ao desserializar. Para criar, use
/// <see cref="Sucesso"/> e <see cref="Falha"/>.
/// </remarks>
public sealed record Res(
    string T,
    string Id,
    bool Ok,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JsonObject? R = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Erro? Erro = null) : IJsonOnDeserialized
{
    public static Res Sucesso(string id, JsonObject? r = null) => new("res", id, true, r);

    public static Res Falha(string id, Erro erro) => new("res", id, false, Erro: erro);

    void IJsonOnDeserialized.OnDeserialized()
    {
        Req.Exigir(T == "res", "t deve ser 'res'");
        Req.Exigir(Id.Length > 0, "id vazio");
        Req.Exigir(Ok ? Erro is null : Erro is not null && R is null, Ok ? "ok: true não leva erro" : "ok: false leva só erro");
    }
}

/// <summary>Evento do Shell para a UI: <c>{ t: 'evt', e, p? }</c>.</summary>
public sealed record Evt(
    string T,
    string E,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JsonObject? P = null) : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized()
    {
        Req.Exigir(T == "evt", "t deve ser 'evt'");
        Req.Exigir(E.Length > 0, "e vazio");
    }
}

/// <summary>
/// Erro de domínio lançado por quem atende a ponte (Shell, Infra). O despacho o converte no <see cref="Erro"/>
/// da resposta; qualquer outra exceção vira <c>INTERNO</c>.
/// </summary>
public sealed class ErroPonte(CodigoErro codigo, string mensagem, JsonObject? detalhe = null) : Exception(mensagem)
{
    public CodigoErro Codigo { get; } = codigo;

    public JsonObject? Detalhe { get; } = detalhe;

    public Erro ParaErro() => new(Codigo, Message, Detalhe);
}

/// <summary>Marca "o campo não existe no envelope": método sem <c>p</c> ou sem <c>r</c>.</summary>
public sealed record Vazio
{
    public static Vazio Valor { get; } = new();
}

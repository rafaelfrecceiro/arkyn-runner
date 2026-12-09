// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Arkyn.Core.Contrato.Ponte;

/// <summary>
/// Opções de JSON da ponte UI ↔ Shell, estritas como o contrato §7 (os schemas Zod da UI são o espelho).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>camelCase, sem tolerância a maiúsculas e números só como número (nada de <c>"42"</c>);</item>
/// <item>campo desconhecido ou repetido = erro (<see cref="JsonUnmappedMemberHandling.Disallow"/>);</item>
/// <item>parâmetro de construtor sem valor padrão é obrigatório, inclusive os anuláveis (<c>regiao: null</c> precisa vir);</item>
/// <item><c>null</c> só entra em propriedade anulável (<c>RespectNullableAnnotations</c>);</item>
/// <item>campo opcional é omitido: cada record marca os seus com <c>JsonIgnore(WhenWritingNull)</c>, nunca de forma global.</item>
/// </list>
/// </remarks>
public static class JsonPonte
{
    public static JsonSerializerOptions Opcoes { get; } = Criar();

    private static JsonSerializerOptions Criar()
    {
        var opcoes = new JsonSerializerOptions(JsonSerializerDefaults.General)
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = false,
            NumberHandling = JsonNumberHandling.Strict,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
            AllowDuplicateProperties = false,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        };
        opcoes.MakeReadOnly();
        return opcoes;
    }
}

/// <summary>Enum como texto em camelCase (<c>Ps1</c> → <c>"ps1"</c>). Estrito: veja <see cref="EnumEstrito{T}"/>.</summary>
public sealed class EnumCamel<T>() : EnumEstrito<T>(JsonNamingPolicy.CamelCase)
    where T : struct, Enum;

/// <summary>Enum como texto em MAIÚSCULAS_COM_SUBLINHADO (<c>NaoEncontrado</c> → <c>"NAO_ENCONTRADO"</c>). Estrito.</summary>
public sealed class EnumMaiusculo<T>() : EnumEstrito<T>(JsonNamingPolicy.SnakeCaseUpper)
    where T : struct, Enum;

/// <summary>Enum como texto em minúsculas com hífen (<c>AntesDeRestaurar</c> → <c>"antes-de-restaurar"</c>, v9). Estrito.</summary>
public sealed class EnumKebab<T>() : EnumEstrito<T>(JsonNamingPolicy.KebabCaseLower)
    where T : struct, Enum;

/// <summary>Enum como texto em MAIÚSCULAS sem separador (<c>LeftTrigger</c> → <c>"LEFTTRIGGER"</c>, nomes da SDL3). Estrito.</summary>
public sealed class EnumMaiusculoJunto<T>() : EnumEstrito<T>(new PoliticaMaiusculaJunta())
    where T : struct, Enum
{
    private sealed class PoliticaMaiusculaJunta : JsonNamingPolicy
    {
        public override string ConvertName(string name) => name.ToUpperInvariant();
    }
}

/// <summary>
/// <see cref="JsonException"/> com uma frase pronta para a tela: a ponte devolve <c>INVALIDO</c> com ela, em vez da
/// frase genérica de "parâmetros fora do contrato" (v6: o <c>GUIDE</c> num atalho).
/// </summary>
public sealed class JsonForaDoContrato(string frase) : JsonException(frase)
{
    public string Frase { get; } = frase;
}

/// <summary>
/// Leitor de enum do contrato que aceita <b>só</b> o nome exato (o mesmo das fixtures), comparado byte a byte.
/// </summary>
/// <remarks>
/// O <see cref="JsonStringEnumConverter"/> tem duas folgas que o contrato não quer (QA do M1, sprint 1):
/// ignora maiúsculas e aceita combinações com vírgula mesmo sem <c>[Flags]</c>, somando os valores
/// (<c>"snes, md"</c> = 1|2 = <c>Sms</c>, outro sistema válido, sem erro). Aqui qualquer coisa fora da tabela
/// (número, combinação, caixa diferente, espaço) é <see cref="JsonException"/>, que a ponte devolve como <c>INVALIDO</c>.
/// Na escrita, um valor fora do enum (<c>(SistemaId)99</c>) também é erro, para nunca sair um número no fio.
/// </remarks>
public abstract class EnumEstrito<T> : JsonConverter<T>
    where T : struct, Enum
{
    private const int TamanhoNoErro = 40;

    private readonly Dictionary<string, T> _porNome = new(StringComparer.Ordinal);
    private readonly Dictionary<T, JsonEncodedText> _porValor = [];

    protected EnumEstrito(JsonNamingPolicy politica)
    {
        foreach (var valor in Enum.GetValues<T>())
        {
            var nome = politica.ConvertName(valor.ToString());
            if (!_porNome.TryAdd(nome, valor) || !_porValor.TryAdd(valor, JsonEncodedText.Encode(nome)))
            {
                throw new InvalidOperationException($"{typeof(T).Name} tem nome ou valor repetido ('{nome}').");
            }
        }
    }

    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String
            ? Procurar(reader.GetString()!)
            : throw new JsonException($"{typeof(T).Name} precisa vir como texto, não {reader.TokenType}.");

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        writer.WriteStringValue(NomeDe(value));

    public override T ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        Procurar(reader.GetString()!);

    public override void WriteAsPropertyName(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        writer.WritePropertyName(NomeDe(value));

    private T Procurar(string texto) =>
        _porNome.TryGetValue(texto, out var valor)
            ? valor
            : throw new JsonException(
                $"'{(texto.Length > TamanhoNoErro ? texto[..TamanhoNoErro] + "…" : texto)}' não é um valor de {typeof(T).Name} no contrato.");

    private JsonEncodedText NomeDe(T value) =>
        _porValor.TryGetValue(value, out var nome)
            ? nome
            : throw new JsonException($"{value} não é um valor de {typeof(T).Name} no contrato.");
}

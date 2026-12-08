// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Arkyn.Core.Contrato.Ponte;

/// <summary>
/// Frases da validação dos controles (v7), as mesmas do Zod da UI (<c>FRASES_CONTROLES</c> em
/// <c>ui/src/ponte/contrato.ts</c> e a lista do <c>contrato/fixtures/LEIAME.md</c>).
/// </summary>
public static class FrasesControles
{
    public const string Guide = "O botão Xbox é do sistema e não pode ser usado aqui.";
    public const string BotaoDesconhecido = "Esse botão do controle não pode ser usado aqui.";
    public const string Vazio = "O atalho está vazio.";

    /// <summary>Regra 1: B e Esc sozinhos são a volta de toda tela e cancelam a captura.</summary>
    public const string VoltarSozinho = "O B e o Esc sozinhos servem para voltar. Use-os num combo.";

    /// <summary>Regra 2: botão com tecla, paddle em combo ou a mesma entrada duas vezes.</summary>
    public const string Combo = "Um combo são dois botões do controle ou duas teclas.";

    public const string EntradasDemais = "Um atalho tem no máximo dois botões ou duas teclas.";

    /// <summary>Regra 4.</summary>
    public const string AtalhosDemais = "Cada função tem no máximo 2 atalhos.";

    /// <summary>Regra 5.</summary>
    public const string PainelSemControle = "O painel precisa abrir pelo controle.";

    /// <summary>Regra 7.</summary>
    public const string Windows = "Essa tecla ou combinação é do Windows.";

    /// <summary>Forma diferente da v7 (campo faltando, como a v6, a mais ou de outro tipo).</summary>
    public const string Incompleto = "Os controles estão incompletos ou numa versão antiga.";

    /// <summary>Regra 3: o nome da função onde o atalho apareceu antes (ordem do catálogo, depois a dos atalhos).</summary>
    public static string Repetido(string funcao) => $"Esse atalho já está em {funcao}.";

    /// <summary>Regra 6: o rótulo da 1ª entrada do combo.</summary>
    public static string Prefixo(string rotulo) => $"O {rotulo} já é um atalho sozinho e não pode começar um combo.";
}

/// <summary>As regras do §7.1 "Central de mapeamento por função" (v7), o padrão de fábrica e o rótulo de um atalho.</summary>
public static class RegrasControles
{
    /// <summary>Máximo de atalhos por função (regra 4).</summary>
    public const int MaximoAtalhos = 2;

    private const int TamanhoTexto = 40;

    private static readonly HashSet<string> TeclasWindows = new(StringComparer.Ordinal) { "Left GUI", "Right GUI" };
    private static readonly HashSet<string> Alt = new(StringComparer.Ordinal) { "Left Alt", "Right Alt" };
    private static readonly HashSet<string> Ctrl = new(StringComparer.Ordinal) { "Left Ctrl", "Right Ctrl" };
    private static readonly (HashSet<string> Mod, string Tecla)[] CombosWindows = [(Alt, "Tab"), (Alt, "F4"), (Alt, "Escape"), (Ctrl, "Escape")];

    /// <summary>Padrão de fábrica v7 (o do <see cref="CatalogoFuncoes"/>).</summary>
    public static Controles Padrao => CatalogoFuncoes.Padrao;

    /// <summary>
    /// A frase do primeiro problema, na ordem em que o Zod os acusa, ou <c>null</c>: cada função na ordem do catálogo
    /// (a forma de cada atalho, depois o limite de 2); depois, entre funções, o atalho repetido (nos dois sentidos), o
    /// prefixo (regra 6) e o painel sem controle (regra 5).
    /// </summary>
    public static string? Validar(Controles c)
    {
        foreach (var f in CatalogoFuncoes.Todas)
        {
            var atalhos = c.Atalhos(f.Funcao);
            if (atalhos is null)
            {
                return FrasesControles.Incompleto;
            }
            foreach (var atalho in atalhos)
            {
                if (ValidarAtalho(atalho) is { } problema)
                {
                    return problema;
                }
            }
            if (atalhos.Count > MaximoAtalhos)
            {
                return FrasesControles.AtalhosDemais;
            }
        }
        var vistos = new Dictionary<string, string>(StringComparer.Ordinal);
        var sozinhos = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in CatalogoFuncoes.Todas)
        {
            foreach (var atalho in c.Atalhos(f.Funcao))
            {
                var chave = Chave(atalho);
                if (!vistos.TryAdd(chave, f.Nome))
                {
                    return FrasesControles.Repetido(vistos[chave]);
                }
                if (atalho.Count == 1)
                {
                    sozinhos.Add(chave);
                }
            }
        }
        foreach (var f in CatalogoFuncoes.Todas)
        {
            foreach (var atalho in c.Atalhos(f.Funcao))
            {
                if (atalho.Count == 2 && sozinhos.Contains(ChaveEntrada(atalho[0])))
                {
                    return FrasesControles.Prefixo(atalho[0].Rotulo);
                }
            }
        }
        if (!c.Painel.Any(a => a.Any(e => e.Tipo != TipoEntrada.Tecla)))
        {
            return FrasesControles.PainelSemControle;
        }
        var textos = CatalogoFuncoes.Todas.SelectMany(f => c.Atalhos(f.Funcao)).SelectMany(a => a);
        return textos.All(e => e.Codigo.Trim().Length is > 0 and <= TamanhoTexto && e.Rotulo.Trim().Length is > 0 and <= TamanhoTexto)
            ? null
            : FrasesControles.Incompleto;
    }

    /// <summary>
    /// Um atalho sozinho (regras 1, 2 e 7, na ordem do Zod: vazio, entradas demais, Windows, B/Esc sozinhos, combo):
    /// 1 entrada = tecla, paddle ou botão, menos B e Esc; 2 = dois botões diferentes ou duas teclas diferentes.
    /// </summary>
    public static string? ValidarAtalho(IReadOnlyList<Entrada>? atalho)
    {
        if (atalho is null || atalho.Count == 0 || atalho.Any(e => e is null))
        {
            return FrasesControles.Vazio;
        }
        if (atalho.Count > 2)
        {
            return FrasesControles.EntradasDemais;
        }
        if (EhDoWindows(atalho))
        {
            return FrasesControles.Windows;
        }
        if (atalho.Count == 1)
        {
            return EhVolta(atalho[0]) ? FrasesControles.VoltarSozinho : null;
        }
        var (e1, e2) = (atalho[0], atalho[1]);
        return e1.Tipo == e2.Tipo && e1.Tipo != TipoEntrada.Paddle && e1.Codigo != e2.Codigo ? null : FrasesControles.Combo;
    }

    /// <summary>Regra 7: alguma tecla Windows, ou Alt + Tab, Alt + F4, Alt + Esc e Ctrl + Esc, em qualquer lado e sentido.</summary>
    public static bool EhDoWindows(IReadOnlyList<Entrada> atalho)
    {
        if (atalho.Any(e => e.Tipo == TipoEntrada.Tecla && TeclasWindows.Contains(e.Codigo)))
        {
            return true;
        }
        return atalho is [{ Tipo: TipoEntrada.Tecla } a, { Tipo: TipoEntrada.Tecla } b]
            && CombosWindows.Any(c => (c.Mod.Contains(a.Codigo) && b.Codigo == c.Tecla) || (c.Mod.Contains(b.Codigo) && a.Codigo == c.Tecla));
    }

    /// <summary>Regra 1, exceção: o B e o Esc sozinhos ficam para voltar e cancelar.</summary>
    public static bool EhVolta(Entrada e) =>
        (e.Tipo == TipoEntrada.Botao && e.Codigo == "B") || (e.Tipo == TipoEntrada.Tecla && e.Codigo == "Escape");

    /// <summary>
    /// Identidade de um atalho para a regra 3 (v7): as mesmas entradas <b>em qualquer ordem</b> (View + RB = RB + View);
    /// o rótulo não conta.
    /// </summary>
    public static string Chave(IReadOnlyList<Entrada> atalho) =>
        string.Join("+", atalho.Select(ChaveEntrada).Order(StringComparer.Ordinal));

    /// <summary>Identidade de uma entrada (tipo e código, sem o rótulo).</summary>
    public static string ChaveEntrada(Entrada e) => $"{e.Tipo}:{e.Codigo}";

    /// <summary>Rótulo do <c>painel.abrir.atalhos</c>: as entradas do atalho unidas por " + "; <c>""</c> sem atalho.</summary>
    public static string Rotulo(IReadOnlyList<Entrada>? atalho) => atalho is null ? "" : string.Join(" + ", atalho.Select(e => e.Rotulo));
}

/// <summary>
/// Lê e escreve <see cref="Controles"/> como o Zod (<c>z.strictObject</c> com as 10 listas e o interruptor, todos
/// obrigatórios): campo faltando, a mais ou de outro tipo (a forma da v6, por exemplo) sai como
/// <see cref="JsonForaDoContrato"/> com a frase <see cref="FrasesControles.Incompleto"/>. As entradas passam pelo
/// <see cref="ConversorEntrada"/> (o <c>GUIDE</c> sai com a frase dele).
/// </summary>
public sealed class ConversorControles : JsonConverter<Controles>
{
    private const string Toque = "toqueAbrePainel";

    private static readonly Dictionary<string, FuncaoControle> Campos =
        CatalogoFuncoes.Todas.ToDictionary(f => f.Campo, f => f.Funcao, StringComparer.Ordinal);

    public override bool HandleNull => true;

    public override Controles Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonForaDoContrato(FrasesControles.Incompleto);
        }
        var listas = new IReadOnlyList<IReadOnlyList<Entrada>>?[Campos.Count];
        bool? toque = null;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var campo = reader.GetString()!;
            reader.Read();
            if (campo == Toque)
            {
                if (toque is not null)
                {
                    throw new JsonException($"Campo '{campo}' repetido nos controles.");
                }
                toque = reader.TokenType switch
                {
                    JsonTokenType.True => true,
                    JsonTokenType.False => false,
                    _ => throw new JsonForaDoContrato(FrasesControles.Incompleto),
                };
                continue;
            }
            if (!Campos.TryGetValue(campo, out var funcao))
            {
                throw new JsonForaDoContrato(FrasesControles.Incompleto);
            }
            if (listas[(int)funcao] is not null)
            {
                throw new JsonException($"Campo '{campo}' repetido nos controles.");
            }
            if (reader.TokenType != JsonTokenType.StartArray)
            {
                throw new JsonForaDoContrato(FrasesControles.Incompleto);
            }
            var lista = JsonSerializer.Deserialize<List<List<Entrada>>>(ref reader, options) ?? [];
            if (lista.Any(a => a is null))
            {
                throw new JsonException($"Atalho nulo em '{campo}'.");
            }
            listas[(int)funcao] = lista;
        }
        if (toque is null || listas.Any(l => l is null))
        {
            throw new JsonForaDoContrato(FrasesControles.Incompleto);
        }
        return Controles.De(f => listas[(int)f]!, toque.Value);
    }

    public override void Write(Utf8JsonWriter writer, Controles value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            throw new JsonException("Controles não podem ser null.");
        }
        writer.WriteStartObject();
        foreach (var f in CatalogoFuncoes.Todas)
        {
            writer.WritePropertyName(f.Campo);
            JsonSerializer.Serialize(writer, value.Atalhos(f.Funcao) ?? throw new JsonException($"'{f.Campo}' nulo nos controles."), options);
        }
        writer.WriteBoolean(Toque, value.ToqueAbrePainel);
        writer.WriteEndObject();
    }
}

/// <summary>
/// Lê e escreve <see cref="Entrada"/> como o Zod (<c>z.discriminatedUnion('tipo', ...)</c> com objetos estritos): só
/// <c>tipo</c>, <c>codigo</c> e <c>rotulo</c>, cada um uma vez, textos não vazios e o <c>codigo</c> conferido pelo tipo
/// (<see cref="BotaoPad"/> estrito para <c>botao</c>, <c>M1</c>/<c>M2</c> para <c>paddle</c>). O <c>GUIDE</c> e os
/// botões fora do enum saem como <see cref="JsonForaDoContrato"/>, com a frase da UI.
/// </summary>
public sealed class ConversorEntrada : JsonConverter<Entrada>
{
    private static readonly EnumCamel<TipoEntrada> Tipos = new();
    private static readonly Dictionary<string, BotaoPad> Botoes = Enum.GetValues<BotaoPad>()
        .ToDictionary(b => b.ToString().ToUpperInvariant(), b => b, StringComparer.Ordinal);

    public override bool HandleNull => true;

    public static string NomeBotao(BotaoPad botao) => botao.ToString().ToUpperInvariant();

    public static bool TentarBotao(string codigo, out BotaoPad botao) => Botoes.TryGetValue(codigo, out botao);

    public override Entrada Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException("Entrada precisa ser um objeto.");
        }
        TipoEntrada? tipo = null;
        string? codigo = null, rotulo = null;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var campo = reader.GetString();
            reader.Read();
            switch (campo)
            {
                case "tipo" when tipo is null:
                    tipo = Tipos.Read(ref reader, typeof(TipoEntrada), options);
                    break;
                case "codigo" when codigo is null:
                    codigo = Texto(ref reader);
                    break;
                case "rotulo" when rotulo is null:
                    rotulo = Texto(ref reader);
                    break;
                default:
                    throw new JsonException($"Campo '{campo}' fora do contrato (ou repetido) numa Entrada.");
            }
        }
        if (tipo is null || codigo is null || rotulo is null)
        {
            throw new JsonException("Entrada precisa de tipo, codigo e rotulo.");
        }
        var entrada = new Entrada(tipo.Value, codigo, rotulo);
        Conferir(entrada);
        return entrada;
    }

    public override void Write(Utf8JsonWriter writer, Entrada value, JsonSerializerOptions options)
    {
        Conferir(value);
        writer.WriteStartObject();
        writer.WritePropertyName("tipo"u8);
        Tipos.Write(writer, value.Tipo, options);
        writer.WriteString("codigo"u8, value.Codigo);
        writer.WriteString("rotulo"u8, value.Rotulo);
        writer.WriteEndObject();
    }

    private static string Texto(ref Utf8JsonReader reader) =>
        reader.TokenType == JsonTokenType.String && reader.GetString() is { Length: > 0 } texto
            ? texto
            : throw new JsonException("codigo e rotulo de uma Entrada são textos não vazios.");

    private static void Conferir(Entrada e)
    {
        if (e is null)
        {
            throw new JsonException("Entrada não pode ser null.");
        }
        switch (e.Tipo)
        {
            case TipoEntrada.Botao when e.Codigo == "GUIDE":
                throw new JsonForaDoContrato(FrasesControles.Guide);
            case TipoEntrada.Botao when !Botoes.ContainsKey(e.Codigo):
                throw new JsonForaDoContrato(FrasesControles.BotaoDesconhecido);
            case TipoEntrada.Paddle when e.Codigo is not ("M1" or "M2"):
                throw new JsonException($"'{e.Codigo}' não é um botão traseiro do contrato (M1 ou M2).");
            case TipoEntrada.Tecla or TipoEntrada.Botao or TipoEntrada.Paddle:
                if (e.Codigo.Length == 0 || e.Rotulo.Length == 0)
                {
                    throw new JsonException("codigo e rotulo de uma Entrada são textos não vazios.");
                }
                break;
            default:
                throw new JsonException($"{e.Tipo} não é um tipo de Entrada do contrato.");
        }
    }
}

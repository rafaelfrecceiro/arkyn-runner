// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Serialization;
using Arkyn.Core.Identificacao;

namespace Arkyn.Core.Contrato.Ponte;

// Tipos de dados do §7.1. Regras de forma (iguais aos schemas Zod da UI):
// - parâmetro sem valor padrão = campo obrigatório; anulável sem padrão = obrigatório e pode ser null;
// - parâmetro "= null" com JsonIgnore(WhenWritingNull) = campo opcional, omitido quando não há valor;
// - inteiro é int/long (fracionário reprova); só atualizacao.progresso.porcento é double.

[JsonConverter(typeof(EnumCamel<SistemaId>))]
public enum SistemaId { Nes, Snes, Md, Sms, Gb, Gba, Ps1 }

public sealed record Recursos(bool Rewind, IReadOnlyList<int> Velocidades, int Slots);

/// <summary>v8 (§7.1 "v8 e v9"): <c>Nome</c>, <c>Licenca</c> e <c>Fonte</c> (URL HTTPS do código-fonte) vêm do
/// <c>sistemas.json</c> e saem mesmo com o núcleo não instalado.</summary>
public sealed record NucleoSistema(bool Instalado, string Versao, string Nome, string Licenca, string Fonte);

public sealed record ArquivoBios(string Arquivo, bool Ok, bool Obrigatoria);

public sealed record BiosSistema(bool Exigida, bool Ok, IReadOnlyList<ArquivoBios> Arquivos);

/// <summary><c>Cor</c> é o nome do token (<c>sis-snes</c>), como no <c>sistemas.json</c> (§6.3).</summary>
public sealed record Sistema(
    SistemaId Id, string Nome, string Sigla, string Cor, int Total,
    NucleoSistema Nucleo, BiosSistema Bios, Recursos Recursos);

[JsonConverter(typeof(EnumCamel<Identificacao>))]
public enum Identificacao { Dat, Serial, Nome, Manual, Nao }

public sealed record ArteJogo(bool Capa, bool Fundo, bool Logo, int Telas, int Versao);

/// <summary>
/// <c>Cor</c> é o hex dominante da arte, ou null sem arte. v9: <c>Genero</c> é um nome de
/// <see cref="Arkyn.Core.Identificacao.Generos.Todos"/> (o Shell passa pelo <c>Generos.Normalizar</c>) ou null;
/// <c>Jogadores</c> é o máximo de jogadores (≥ 1) ou null sem o dado.
/// </summary>
public sealed record JogoResumo(
    long Id, SistemaId Sistema, string Nome, string Chave, string? Regiao, int? Ano, string? Genero, int? Jogadores, string? Cor,
    ArteJogo Arte, long TempoS, DateTimeOffset? UltimaVez, int Vezes, IReadOnlyList<long> Tags,
    Identificacao Identificacao, bool TemAuto) : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized()
    {
        if (Genero is not null && !Generos.Todos.Contains(Genero, StringComparer.Ordinal))
        {
            throw new JsonException($"'{Genero}' não é um gênero da lista do contrato v9.");
        }
        if (Jogadores is < 1)
        {
            throw new JsonException("jogadores é um inteiro ≥ 1 ou null.");
        }
    }
}

/// <summary>
/// Slot de save: <c>Numero</c> é 1..10 ou <c>'auto'</c>; <c>Miniatura</c> é uma URL em <c>saves.arkyn</c>;
/// <c>TempoS</c> (v3) é o tempo total de jogo na gravação, omitido no vazio e no save antigo sem o campo.
/// </summary>
public sealed record Slot(
    [property: JsonPropertyName("slot")] NumeroSlot Numero,
    bool Vazio,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? CriadoEm = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Miniatura = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? TempoS = null);

/// <summary>Número de slot do contrato: 1..10 ou <c>"auto"</c> (no fio, número ou o texto <c>"auto"</c>).</summary>
[JsonConverter(typeof(ConversorNumeroSlot))]
public readonly record struct NumeroSlot
{
    public const int Minimo = 1;
    public const int Maximo = 10;

    private NumeroSlot(int valor) => Valor = valor;

    /// <summary>0 = auto-save; 1..10 = slot numerado.</summary>
    public int Valor { get; }

    public bool EhAuto => Valor == 0;

    public static NumeroSlot Auto { get; } = new(0);

    public static NumeroSlot De(int numero) =>
        numero is >= Minimo and <= Maximo
            ? new NumeroSlot(numero)
            : throw new ArgumentOutOfRangeException(nameof(numero), numero, $"O slot vai de {Minimo} a {Maximo}.");

    public override string ToString() => EhAuto ? "auto" : Valor.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

public sealed class ConversorNumeroSlot : JsonConverter<NumeroSlot>
{
    public override NumeroSlot Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String && reader.ValueTextEquals("auto"u8))
        {
            return NumeroSlot.Auto;
        }
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var n) && n is >= NumeroSlot.Minimo and <= NumeroSlot.Maximo)
        {
            return NumeroSlot.De(n);
        }
        throw new JsonException($"slot deve ser um inteiro de {NumeroSlot.Minimo} a {NumeroSlot.Maximo} ou \"auto\".");
    }

    public override void Write(Utf8JsonWriter writer, NumeroSlot value, JsonSerializerOptions options)
    {
        if (value.EhAuto)
        {
            writer.WriteStringValue("auto"u8);
        }
        else
        {
            writer.WriteNumberValue(value.Valor);
        }
    }
}

public sealed record Tag(long Id, string Nome, bool Pronta, int Total);

[JsonConverter(typeof(EnumCamel<Servico>))]
public enum Servico { Screenscraper, Retroachievements }

/// <summary><c>Disponivel</c> (v4): falso = este build não conecta o serviço (hoje, só o ScreenScraper sem a credencial de desenvolvedor).</summary>
public sealed record Conta(bool Conectada, string? Usuario, bool Disponivel);

[JsonConverter(typeof(EnumCamel<TipoEntrada>))]
public enum TipoEntrada { Tecla, Botao, Paddle }

/// <summary>
/// v6: botões do controle que podem entrar num atalho, com os nomes da SDL3 em maiúsculas (<c>BACK</c>, <c>DPUP</c>),
/// mais os gatilhos (<c>LEFTTRIGGER</c>/<c>RIGHTTRIGGER</c>, que na SDL são eixos). <b>Sem <c>GUIDE</c></b>: o botão
/// Xbox é do sistema (ADR-006 v9).
/// </summary>
[JsonConverter(typeof(EnumMaiusculoJunto<BotaoPad>))]
public enum BotaoPad
{
    A, B, X, Y, Back, Start, LeftShoulder, RightShoulder, LeftTrigger, RightTrigger, LeftStick, RightStick, DpUp, DpDown, DpLeft, DpRight,
}

/// <summary>v6: botão traseiro (ADR-018), lido pelo Shell/Runner quando houver leitor (T-092).</summary>
[JsonConverter(typeof(EnumMaiusculoJunto<Paddle>))]
public enum Paddle { M1, M2 }

/// <summary>
/// v6 (v7 sem mudança): uma entrada de atalho, discriminada por <see cref="Tipo"/>: <c>botao</c> com o <c>codigo</c> no enum
/// <see cref="BotaoPad"/> (estrito, sem <c>GUIDE</c>), <c>tecla</c> com o nome da tecla na SDL e <c>paddle</c> com
/// <c>M1</c>/<c>M2</c>. O <see cref="ConversorEntrada"/> confere o código pelo tipo na leitura e na escrita.
/// </summary>
[JsonConverter(typeof(ConversorEntrada))]
public sealed record Entrada(TipoEntrada Tipo, string Codigo, string Rotulo)
{
    public static Entrada DeBotao(BotaoPad botao, string rotulo) => new(TipoEntrada.Botao, ConversorEntrada.NomeBotao(botao), rotulo);

    /// <summary>Tecla pelo nome da SDL (com o lado nas modificadoras: <c>Left Shift</c>), com o rótulo de <see cref="RotuloTecla"/>.</summary>
    public static Entrada DeTecla(string nome) => new(TipoEntrada.Tecla, nome, RotuloTecla(nome));

    /// <summary>
    /// Rótulo de uma tecla como o <c>ui/src/ponte/teclas.ts</c>: sem o lado nas modificadoras (<c>Left Shift</c> →
    /// <c>Shift</c>), <c>Escape</c> → <c>Esc</c>, <c>Return</c> → <c>Enter</c> e GUI → <c>Windows</c>.
    /// </summary>
    public static string RotuloTecla(string nome)
    {
        var lado = nome.IndexOf(' ', StringComparison.Ordinal);
        var semLado = lado > 0 && nome[..lado] is "Left" or "Right" && nome[(lado + 1)..] is "Ctrl" or "Shift" or "Alt" or "GUI"
            ? nome[(lado + 1)..]
            : nome;
        return semLado switch
        {
            "Escape" => "Esc",
            "Return" => "Enter",
            "GUI" => "Windows",
            _ => semLado,
        };
    }

    public static Entrada DePaddle(Paddle paddle) => new(TipoEntrada.Paddle, paddle.ToString(), paddle.ToString());

    /// <summary>O botão do controle, se a entrada é um <c>botao</c> do contrato.</summary>
    public BotaoPad? Botao => Tipo == TipoEntrada.Botao && ConversorEntrada.TentarBotao(Codigo, out var b) ? b : null;

    /// <summary>O botão traseiro, se a entrada é um <c>paddle</c> do contrato.</summary>
    public Paddle? Traseiro => Tipo == TipoEntrada.Paddle && Codigo is "M1" or "M2" ? Enum.Parse<Paddle>(Codigo) : null;
}

/// <summary>
/// v7 (§7.1 "Central de mapeamento por função"): uma lista de atalhos para cada função do
/// <see cref="CatalogoFuncoes"/>, todas obrigatórias, e cada atalho é uma lista de entradas (1 = tecla, paddle ou
/// botão; 2 = combo de dois botões ou de duas teclas, o 1º segurado). As regras ficam em <see cref="RegrasControles"/>;
/// a forma, no <see cref="ConversorControles"/>.
/// </summary>
[JsonConverter(typeof(ConversorControles))]
public sealed record Controles(
    IReadOnlyList<IReadOnlyList<Entrada>> Painel,
    IReadOnlyList<IReadOnlyList<Entrada>> Rewind,
    IReadOnlyList<IReadOnlyList<Entrada>> Acelerar,
    IReadOnlyList<IReadOnlyList<Entrada>> SalvarRapido,
    IReadOnlyList<IReadOnlyList<Entrada>> CarregarRapido,
    IReadOnlyList<IReadOnlyList<Entrada>> SlotAnterior,
    IReadOnlyList<IReadOnlyList<Entrada>> SlotProximo,
    IReadOnlyList<IReadOnlyList<Entrada>> Captura,
    IReadOnlyList<IReadOnlyList<Entrada>> Reiniciar,
    IReadOnlyList<IReadOnlyList<Entrada>> SairDoJogo,
    bool ToqueAbrePainel)
{
    /// <summary>Monta os controles função a função (ordem do catálogo).</summary>
    public static Controles De(Func<FuncaoControle, IReadOnlyList<IReadOnlyList<Entrada>>> atalhos, bool toqueAbrePainel) => new(
        atalhos(FuncaoControle.Painel), atalhos(FuncaoControle.Rewind), atalhos(FuncaoControle.Acelerar),
        atalhos(FuncaoControle.SalvarRapido), atalhos(FuncaoControle.CarregarRapido), atalhos(FuncaoControle.SlotAnterior),
        atalhos(FuncaoControle.SlotProximo), atalhos(FuncaoControle.Captura), atalhos(FuncaoControle.Reiniciar),
        atalhos(FuncaoControle.SairDoJogo), toqueAbrePainel);

    /// <summary>Os atalhos de uma função.</summary>
    public IReadOnlyList<IReadOnlyList<Entrada>> Atalhos(FuncaoControle funcao) => funcao switch
    {
        FuncaoControle.Painel => Painel,
        FuncaoControle.Rewind => Rewind,
        FuncaoControle.Acelerar => Acelerar,
        FuncaoControle.SalvarRapido => SalvarRapido,
        FuncaoControle.CarregarRapido => CarregarRapido,
        FuncaoControle.SlotAnterior => SlotAnterior,
        FuncaoControle.SlotProximo => SlotProximo,
        FuncaoControle.Captura => Captura,
        FuncaoControle.Reiniciar => Reiniciar,
        FuncaoControle.SairDoJogo => SairDoJogo,
        _ => throw new ArgumentOutOfRangeException(nameof(funcao)),
    };

    /// <summary>Os mesmos controles com outra lista numa função.</summary>
    public Controles Com(FuncaoControle funcao, IReadOnlyList<IReadOnlyList<Entrada>> atalhos) =>
        De(f => f == funcao ? atalhos : Atalhos(f), ToqueAbrePainel);
}

/// <summary>v9 (V-27): <c>reduzidas</c> = sem deriva do fundo, sem vídeo automático e transições curtas; vale na hora.</summary>
[JsonConverter(typeof(EnumCamel<Animacoes>))]
public enum Animacoes { Completas, Reduzidas }

/// <summary>
/// v9 (§4.6): <c>Pasta</c> nula = backup desligado; <c>Copias</c> de 3 a 30 (a validação é do <c>ServicoConfig</c>).
/// Vale na próxima oportunidade de cópia; vai inteiro no <c>config.gravar</c>.
/// </summary>
public sealed record ConfigBackup(string? Pasta, bool AoSairDoJogo, bool Diario, int Copias);

/// <summary>
/// v9: sem o <c>vpsUrl</c> (A-06): o servidor fica só no <c>config.json</c> e no <c>ARKYN_VPS_URL</c>
/// (<c>IConfigArkyn.VpsUrl</c>, fora da ponte); entram <c>Animacoes</c> e <c>Backup</c>.
/// </summary>
public sealed record Config(
    int VolumeSons, int VolumeMusica, int VolumeJogos, bool SonsLigados, bool MusicaLigada, string PastaBios,
    Animacoes Animacoes, ConfigBackup Backup, Controles Controles);

/// <summary><c>Partial&lt;Config&gt;</c> só no primeiro nível: <c>Controles</c> e <c>Backup</c>, se vierem, vêm inteiros.</summary>
public sealed record ConfigParcial(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? VolumeSons = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? VolumeMusica = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? VolumeJogos = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? SonsLigados = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? MusicaLigada = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PastaBios = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Animacoes? Animacoes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ConfigBackup? Backup = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Controles? Controles = null);

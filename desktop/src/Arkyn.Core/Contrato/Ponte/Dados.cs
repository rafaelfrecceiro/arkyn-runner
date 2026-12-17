// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Serialization;
using Arkyn.Core.Identificacao;

namespace Arkyn.Core.Contrato.Ponte;

// Tipos de dados do §7.1. Regras de forma (iguais aos schemas Zod da UI):
// - parâmetro sem valor padrão = campo obrigatório; anulável sem padrão = obrigatório e pode ser null;
// - parâmetro "= null" com JsonIgnore(WhenWritingNull) = campo opcional, omitido quando não há valor;
// - inteiro é int/long (fracionário reprova); só atualizacao.progresso.porcento é double.

/// <summary>
/// v11 (DU-38): + <c>gg</c>, <c>segacd</c>, <c>a2600</c> e <c>a5200</c>. Os quatro entram no catálogo na 0.4.3 (T-174);
/// até lá só existem no fio, e a UI e o Shell mostram só os sistemas que o catálogo tem.
/// </summary>
[JsonConverter(typeof(EnumCamel<SistemaId>))]
public enum SistemaId { Nes, Snes, Md, Sms, Gb, Gba, Ps1, Gg, Segacd, A2600, A5200, N64, Psp, Arcade, Mame, Ps2 }

public sealed record Recursos(bool Rewind, IReadOnlyList<int> Velocidades, int Slots);

/// <summary>v8 (§7.1 "v8 e v9"): <c>Nome</c>, <c>Licenca</c> e <c>Fonte</c> (URL HTTPS do código-fonte) vêm do
/// <c>sistemas.json</c> e saem mesmo com o núcleo não instalado.</summary>
public sealed record NucleoSistema(bool Instalado, string Versao, string Nome, string Licenca, string Fonte);

public sealed record ArquivoBios(string Arquivo, bool Ok, bool Obrigatoria);

public sealed record BiosSistema(bool Exigida, bool Ok, IReadOnlyList<ArquivoBios> Arquivos);

/// <summary>
/// <c>Cor</c> é o nome do token (<c>sis-snes</c>), como no <c>sistemas.json</c> (§6.3). <c>Imagem</c> (v12) vem do
/// catálogo: o padrão dos ajustes e o filtro sugerido.
/// </summary>
public sealed record Sistema(
    SistemaId Id, string Nome, string Sigla, string Cor, int Total,
    NucleoSistema Nucleo, BiosSistema Bios, Recursos Recursos, ImagemSistema Imagem);

[JsonConverter(typeof(EnumCamel<Identificacao>))]
public enum Identificacao { Dat, Serial, Nome, Manual, Nao }

/// <summary>
/// (v13, §4.9, RN-15) Por que o jogo está marcado como "Não funciona". <c>Rom</c> e <c>Emulador</c> são marcas
/// automáticas (saem sozinhas quando o jogo roda); <c>Manual</c> só o dono tira.
/// </summary>
[JsonConverter(typeof(EnumCamel<CausaNaoFunciona>))]
public enum CausaNaoFunciona { Rom, Emulador, Manual }

/// <summary>(v13, §4.9) A marca "Não funciona" de um jogo. <c>Mensagem</c> = a do erro que marcou; null na manual.</summary>
public sealed record NaoFunciona(CausaNaoFunciona Causa, DateTimeOffset Em, string? Mensagem);

public sealed record ArteJogo(bool Capa, bool Fundo, bool Logo, int Telas, int Versao);

/// <summary>(v13, §4.9, ADR-028) Para onde vão os arquivos de um jogo apagado pela limpeza.</summary>
/// <remarks><c>Definitivo</c> = disco sem Lixeira (DU-41a = 3): só sai com o id em <c>definitivos</c> (a segunda confirmação).</remarks>
[JsonConverter(typeof(EnumCamel<DestinoApagar>))]
public enum DestinoApagar { Lixeira, Definitivo }

/// <summary>(v13, §4.9) As travas do apagar.</summary>
[JsonConverter(typeof(EnumKebab<MotivoBloqueio>))]
public enum MotivoBloqueio { ForaDasPastas, UsadoPorOutro, PastaInacessivel }

/// <summary>(v13) Por que um jogo não pode ser apagado agora, com a frase da tela.</summary>
public sealed record BloqueioApagar(MotivoBloqueio Motivo, string Mensagem);

/// <summary>(v13) Um arquivo do conjunto de um jogo. O caminho absoluto só aparece na confirmação (DU-40), nunca no detalhe (DU-31).</summary>
public sealed record ArquivoApagar(string Caminho, long Bytes);

/// <summary>
/// (v13, <c>limpeza.conferir</c>) O que sairia de um jogo: os arquivos do conjunto (ao menos um), o total, o destino e,
/// se, e só se, o destino é nulo, a trava.
/// </summary>
public sealed record ItemApagar(
    long Id, string Nome, SistemaId Sistema, IReadOnlyList<ArquivoApagar> Arquivos, long Bytes, DestinoApagar? Destino,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] BloqueioApagar? Bloqueio = null) : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized()
    {
        if ((Destino is null) != (Bloqueio is not null) || Arquivos.Count == 0)
        {
            throw new JsonException("ItemApagar: bloqueio vem se, e só se, destino = null, e há ao menos um arquivo.");
        }
    }
}

/// <summary>(v13, <c>limpeza.resumo</c>) 2 ou mais jogos com o mesmo conteúdo; o 1º id é a sugestão de qual fica (§4.9).</summary>
public sealed record GrupoDuplicado(SistemaId Sistema, string Chave, IReadOnlyList<long> Ids) : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized()
    {
        if (Ids.Count < 2)
        {
            throw new JsonException("Um grupo de duplicados tem 2 ou mais jogos.");
        }
    }
}

/// <summary>
/// <c>Cor</c> é o hex dominante da arte, ou null sem arte. v9: <c>Genero</c> é um nome de
/// <see cref="Arkyn.Core.Identificacao.Generos.Todos"/> (o Shell passa pelo <c>Generos.Normalizar</c>) ou null;
/// <c>Jogadores</c> é o máximo de jogadores (≥ 1) ou null sem o dado. v13: <c>NaoFunciona</c> omitido = sem marca.
/// </summary>
public sealed record JogoResumo(
    long Id, SistemaId Sistema, string Nome, string Chave, string? Regiao, int? Ano, string? Genero, int? Jogadores, string? Cor,
    ArteJogo Arte, long TempoS, DateTimeOffset? UltimaVez, int Vezes, IReadOnlyList<long> Tags,
    Identificacao Identificacao, bool TemAuto,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ResumoConquistas? Conquistas = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NaoFunciona? NaoFunciona = null) : IJsonOnDeserialized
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
        if (Conquistas is { } c && (c.Total < 1 || c.Desbloqueadas < 0 || c.Desbloqueadas > c.Total))
        {
            throw new JsonException("Resumo de conquistas fora do intervalo.");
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

/// <summary>v11 (ADR-023): + <c>servidorBios</c>, o servidor de BIOS do dono (Basic auth), sempre disponível.</summary>
[JsonConverter(typeof(EnumCamel<Servico>))]
public enum Servico { Screenscraper, Retroachievements, ServidorBios }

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
/// v11 (§4.8, ADR-024): saves entre aparelhos. <c>Pasta</c> nula = desligado; <c>Aparelho</c> com 1 a 24 caracteres
/// (padrão = nome do computador). Vai inteiro no <c>config.gravar</c> e vale na próxima abertura de jogo; o restaurar
/// mantém o atual (§4.6, item 5). A validação é do <c>ServicoConfig</c>.
/// </summary>
public sealed record ConfigSync(string? Pasta, string Aparelho)
{
    public const int AparelhoMaximo = 24;
}

/// <summary>
/// v9: sem o <c>vpsUrl</c> (A-06): o servidor fica só no <c>config.json</c> e no <c>ARKYN_VPS_URL</c>
/// (<c>IConfigArkyn.VpsUrl</c>, fora da ponte); entram <c>Animacoes</c> e <c>Backup</c>. v11: <c>Sync</c>. v12:
/// <c>Imagem</c>, os ajustes por sistema (parcial: sistema ausente = <c>Sistema.imagem.padrao</c>; padrão <c>{}</c>).
/// v14 (DU-43a = 2): <c>BotoesJogoPorJogo</c>, o 3º nível do mapa de botões, pela <c>chave</c> do jogo (§4.2; até
/// <see cref="MapaBotoesJogo.MapasDeJogoMaximo"/>); a resolução é <see cref="MapaBotoesJogo.Resolver"/>.
/// </summary>
public sealed record Config(
    int VolumeSons, int VolumeMusica, int VolumeJogos, bool SonsLigados, bool MusicaLigada, string PastaBios,
    Animacoes Animacoes, ConfigBackup Backup, Controles Controles, ConfigSync Sync,
    IReadOnlyDictionary<SistemaId, AjustesImagem> Imagem,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MapaBotoesJogo? BotoesJogo = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<SistemaId, MapaBotoesJogo>? BotoesJogoPorSistema = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, MapaBotoesJogo>? BotoesJogoPorJogo = null);

/// <summary>
/// <c>Partial&lt;Config&gt;</c> só no primeiro nível: <c>Controles</c>, <c>Backup</c>, <c>Sync</c> e <c>Imagem</c> (v12), se
/// vierem, vêm inteiros.
/// </summary>
public sealed record ConfigParcial(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? VolumeSons = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? VolumeMusica = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? VolumeJogos = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? SonsLigados = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? MusicaLigada = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PastaBios = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Animacoes? Animacoes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ConfigBackup? Backup = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Controles? Controles = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ConfigSync? Sync = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<SistemaId, AjustesImagem>? Imagem = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MapaBotoesJogo? BotoesJogo = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<SistemaId, MapaBotoesJogo>? BotoesJogoPorSistema = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, MapaBotoesJogo>? BotoesJogoPorJogo = null);

/// <summary>
/// v11 (§4.8): os grupos indivisíveis da sincronização, como saem no fio: <c>sram-auto</c> (o <c>.srm</c> e o auto-save
/// juntos) e <c>slot-01</c> a <c>slot-10</c>.
/// </summary>
public static class GruposSync
{
    public const string SramAuto = "sram-auto";

    /// <summary>Na ordem do contrato.</summary>
    public static IReadOnlyList<string> Todos { get; } =
        [SramAuto, .. Enumerable.Range(1, 10).Select(Slot)];

    /// <summary><c>slot-01</c> a <c>slot-10</c>.</summary>
    public static string Slot(int numero) =>
        numero is >= 1 and <= 10
            ? "slot-" + numero.ToString("D2", System.Globalization.CultureInfo.InvariantCulture)
            : throw new ArgumentOutOfRangeException(nameof(numero));
}

/// <summary>
/// v11: um lado do conflito. <c>Miniatura</c> = URL <c>tmp.arkyn</c> (PNG do auto ou do slot mais novo daquele lado),
/// null sem imagem; <c>TempoS</c> nulo sem o dado; <c>Grupos</c> = os que estão em conflito (ao menos um, sem repetir).
/// </summary>
public sealed record VersaoSync(string Aparelho, DateTimeOffset GravadoEm, long? TempoS, string? Miniatura, IReadOnlyList<string> Grupos)
    : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized()
    {
        if (Aparelho.Length == 0 || Miniatura is { Length: 0 } || TempoS is < 0)
        {
            throw new JsonException("VersaoSync fora do contrato.");
        }
        if (Grupos.Count == 0 || Grupos.Any(g => !GruposSync.Todos.Contains(g, StringComparer.Ordinal)) || Grupos.Distinct(StringComparer.Ordinal).Count() != Grupos.Count)
        {
            throw new JsonException("grupos: ao menos um, de 'sram-auto' e 'slot-01'…'slot-10', sem repetir.");
        }
    }
}

/// <summary>
/// v11 (§4.8): o <c>detalhe</c> do <c>SAVE_EM_CONFLITO</c> no <c>jogo.abrir</c>. <c>Este</c> = o deste aparelho;
/// <c>Outro</c> = o que veio da nuvem.
/// </summary>
public sealed record ConflitoSync(JogoConflito Jogo, VersaoSync Este, VersaoSync Outro);

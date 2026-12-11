// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Arkyn.Core.Contrato.Ponte;

namespace Arkyn.Core.Contrato.Pipe;

/// <summary>
/// Pedido de jogo (§7.2): o arquivo <c>tmp\pedido-&lt;sessao&gt;.json</c> que o Shell grava antes de lançar
/// <c>Arkyn.Runner.exe --pipe arkyn-&lt;sessao&gt; --pedido &lt;arquivo&gt;</c>. Lido com as opções estritas da ponte
/// (<see cref="JsonPonte.Opcoes"/>), inclusive o <see cref="SistemaId"/> (QA do M1, sprint 2).
/// </summary>
/// <remarks>
/// Subiu do Runner para o Core na T-020 (o Shell grava na T-022, o Runner lê). <c>controles</c> (v7) é validado no
/// formato; pedido escrito à mão pode omitir (o Runner usa o padrão de fábrica). <c>imagem</c> (v12, ADR-020) = os
/// ajustes efetivos (<c>Config.imagem[sistema]</c> ou o padrão do catálogo), obrigatório. <c>abertura</c> (v12, ADR-027):
/// com ela, o Runner nasce escondido, manda <c>carregado</c> e espera o <c>mostrar</c>; sem ela (bancada, linha de
/// comando), mostra a janela assim que carrega. O modo efetivo de animações é opcional; ausente vale como completas.
/// </remarks>
public sealed record PedidoJogo(
    JogoPedido Jogo,
    NucleoPedido Nucleo,
    PastasPedido Pastas,
    bool CarregarAuto,
    Recursos Recursos,
    RewindPedido Rewind,
    int Volume,
    EntradaPedido Entrada,
    AjustesImagem Imagem,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Controles? Controles = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AberturaPedido? Abertura = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Animacoes? Animacoes = null);

/// <summary>(v12, ADR-027) A fusão da captura da WebView para o jogo, de 0 a 1.000 ms (o Shell manda 250, ou 200 com animações reduzidas).</summary>
public sealed record AberturaPedido(int FusaoMs)
{
    public const int FusaoMaximaMs = 1000;
}

/// <summary>
/// (v10, T-159; §6.4 "Analógico como direcional") <c>AnalogicoNoDirecional</c> = o <c>sistemas.json</c> diz que o controle
/// emulado não tem analógico (<c>!entrada.analogico</c>): o analógico esquerdo vira direcional e o núcleo não vê eixo.
/// <c>Dispositivo</c> = o tipo de controle pedido ao núcleo na porta 1 (<c>"dualshock"</c> no PS1, DU-37a); ausente = o
/// padrão do núcleo. Obrigatório no pedido: sem ele, código 2.
/// </summary>
public sealed record EntradaPedido(
    bool AnalogicoNoDirecional,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Dispositivo = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MapaBotoesJogo? BotoesJogo = null)
{
    /// <summary>O que o Shell manda para um sistema do catálogo.</summary>
    public static EntradaPedido Do(Arkyn.Core.Catalogo.EntradaCatalogo entrada) => new(!entrada.Analogico, entrada.Dispositivo);
}

/// <summary>
/// <c>Chave</c> segue a §4.2 e dá nome ao <c>.srm</c>; <c>Caminho</c> é absoluto (<c>.cue</c>/<c>.m3u</c> nos discos);
/// <c>TempoS</c> (v3) é o <c>jogo.tempo_jogado_s</c> antes desta sessão (base do <c>tempoS</c> dos slots gravados);
/// <c>Nome</c> (v7) é o nome exibido, só para o arquivo da captura de tela.
/// </summary>
public sealed record JogoPedido(long Id, string Caminho, SistemaId Sistema, string Chave, long TempoS, string Nome);

/// <summary>
/// <c>Versao</c> é a do catálogo (só vai para o log): a compatibilidade dos saves usa a que o núcleo relata. <c>Salvos</c>
/// (v21, T-176) é o <c>nucleo.salvos</c> do catálogo (§6.3): com ele, o Runner dá ao núcleo um diretório de save da sessão
/// e guarda os arquivos com o nome estável na pasta do jogo. Ausente = o núcleo recebe a pasta do jogo.
/// </summary>
public sealed record NucleoPedido(
    string Dll,
    string Versao,
    IReadOnlyDictionary<string, string> Opcoes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<Arkyn.Core.Catalogo.SalvoNucleo>? Salvos = null);

/// <summary>
/// <c>Sistema</c> = pasta da BIOS; <c>Saves</c> = <c>Saved Games\Arkyn\&lt;sistema&gt;\&lt;chave&gt;</c>; <c>Capturas</c> (v7) =
/// <c>Imagens\Arkyn\&lt;sistema&gt;</c>, criada pelo Runner na 1ª captura.
/// </summary>
public sealed record PastasPedido(string Sistema, string Saves, string Tmp, string Capturas);

public sealed record RewindPedido(int Segundos, int IntervaloQuadros, int OrcamentoMb);

/// <summary>Pedido ausente, ilegível ou fora do contrato (o Runner sai com código 2, que o Shell trata como <c>EMULADOR_FALHOU</c>).</summary>
public sealed class PedidoInvalidoException(string mensagem, Exception? interna = null) : Exception(mensagem, interna);

public static partial class LeitorPedido
{
    /// <exception cref="PedidoInvalidoException"/>
    public static PedidoJogo Ler(string caminho)
    {
        string json;
        try
        {
            json = File.ReadAllText(caminho);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new PedidoInvalidoException($"Pedido ilegível ({caminho}): {ex.Message}", ex);
        }
        return Interpretar(json);
    }

    /// <exception cref="PedidoInvalidoException"/>
    public static PedidoJogo Interpretar(string json)
    {
        PedidoJogo? p;
        try
        {
            p = JsonSerializer.Deserialize<PedidoJogo>(json, JsonPonte.Opcoes);
        }
        catch (JsonException ex)
        {
            throw new PedidoInvalidoException("Pedido fora do contrato: " + ex.Message, ex);
        }
        if (p is null)
        {
            throw new PedidoInvalidoException("Pedido vazio.");
        }
        Validar(p);
        return p;
    }

    /// <summary>As regras além do formato; o Shell chama antes de gravar o pedido.</summary>
    /// <exception cref="PedidoInvalidoException"/>
    public static void Validar(PedidoJogo p)
    {
        // A chave dá nome ao .srm e aos slots: o formato de §4.2 impede que ela saia da pasta de saves.
        Exigir(Chave().IsMatch(p.Jogo.Chave), $"jogo.chave fora do formato [a-z0-9-]{{1,80}}: '{p.Jogo.Chave}'");
        Exigir(p.Jogo.Id > 0, "jogo.id precisa ser positivo");
        Exigir(p.Jogo.TempoS >= 0, "jogo.tempoS não pode ser negativo");
        Exigir(Path.IsPathFullyQualified(p.Jogo.Caminho), "jogo.caminho precisa ser absoluto");
        Exigir(Path.IsPathFullyQualified(p.Nucleo.Dll), "nucleo.dll precisa ser absoluto");
        Exigir(Path.IsPathFullyQualified(p.Pastas.Sistema), "pastas.sistema precisa ser absoluto");
        Exigir(Path.IsPathFullyQualified(p.Pastas.Saves), "pastas.saves precisa ser absoluto");
        Exigir(Path.IsPathFullyQualified(p.Pastas.Tmp), "pastas.tmp precisa ser absoluto");
        Exigir(Path.IsPathFullyQualified(p.Pastas.Capturas), "pastas.capturas precisa ser absoluto"); // v7
        Exigir(p.Jogo.Nome.Trim().Length > 0, "jogo.nome não pode ser vazio"); // v7
        Exigir(p.Volume is >= 0 and <= 100, "volume fora de 0..100");
        Exigir(p.Rewind.Segundos > 0, "rewind.segundos precisa ser positivo");
        Exigir(p.Rewind.IntervaloQuadros >= 1, "rewind.intervaloQuadros precisa ser ≥ 1");
        Exigir(p.Rewind.OrcamentoMb > 0, "rewind.orcamentoMb precisa ser positivo");
        Exigir(p.Recursos.Velocidades.Count > 0 && p.Recursos.Velocidades.All(v => v is >= 1 and <= 32),
            "recursos.velocidades precisa ter valores de 1 a 32");
        Exigir(p.Entrada.BotoesJogo?.Validar() is null, "entrada.botoesJogo fora do formato");
        Exigir(p.Entrada.Dispositivo is null || p.Entrada.Dispositivo.Trim().Length > 0, "entrada.dispositivo não pode ser vazio"); // v10
        Exigir(p.Recursos.Slots is >= 0 and <= NumeroSlot.Maximo, $"recursos.slots fora de 0..{NumeroSlot.Maximo} (RN-13)");
        Exigir(p.Abertura is null or { FusaoMs: >= 0 and <= AberturaPedido.FusaoMaximaMs }, $"abertura.fusaoMs fora de 0..{AberturaPedido.FusaoMaximaMs}"); // v12
        // v21 (T-176): os nomes viram arquivos na pasta do jogo e na da sessão; nada de caminho.
        Exigir(p.Nucleo.Salvos is null || p.Nucleo.Salvos.All(s => NomeSimples(s.Nome) && NomeSimples(s.Padrao.Replace("*", "x", StringComparison.Ordinal))
            && s.Padrao.Count(c => c == '*') == 1), "nucleo.salvos com nome ou padrão fora do formato");
    }

    private static bool NomeSimples(string nome) =>
        nome.Trim().Length > 0 && nome == Path.GetFileName(nome) && nome.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && nome is not "." and not "..";

    private static void Exigir(bool condicao, string erro)
    {
        if (!condicao)
        {
            throw new PedidoInvalidoException("Pedido inválido: " + erro);
        }
    }

    [GeneratedRegex("^[a-z0-9-]{1,80}$", RegexOptions.CultureInvariant)]
    private static partial Regex Chave();
}

// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Arkyn.Core.Contrato.Ponte;

// Parâmetros (sufixo P) e respostas (sufixo R) dos métodos do §7.1. O mapa método → tipos fica em ContratoPonte.

/// <summary><c>AtualizadoDe</c> (v4): a versão anterior, só na primeira abertura depois de aplicar uma atualização.</summary>
public sealed record AppEstadoR(
    string Versao,
    bool PrimeiraExecucao,
    bool Online,
    long? JogoEmCurso,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AtualizadoDe = null);

[JsonConverter(typeof(EnumCamel<TipoRaiz>))]
public enum TipoRaiz { Unidade, Atalho }

public sealed record RaizFs(string Caminho, string Rotulo, TipoRaiz Tipo);

public sealed record FsRaizesR(IReadOnlyList<RaizFs> Itens);

/// <summary><c>fs.listar</c> e <c>pastas.adicionar</c>.</summary>
public sealed record CaminhoP(string Caminho);

/// <summary>
/// <c>fs.listar</c>. v9 (T-143): <c>Arquivos</c> = extensões (<c>[".bin"]</c>, minúsculas com o ponto); com elas, a
/// resposta traz também os arquivos dessas extensões. Sem o campo, a resposta é a de antes.
/// </summary>
public sealed record FsListarP(
    string Caminho,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Arquivos = null);

public sealed record PastaFs(string Nome, string Caminho);

/// <summary>v9 (T-143): um arquivo listado pelo <c>fs.listar</c> com <c>arquivos</c>.</summary>
public sealed record ArquivoFs(string Nome, string Caminho, long Bytes);

/// <summary><c>Arquivos</c> (v9) só quando o pedido trouxe <c>arquivos</c>.</summary>
public sealed record FsListarR(
    string Caminho,
    string? Pai,
    IReadOnlyList<PastaFs> Pastas,
    int RomsAqui,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ArquivoFs>? Arquivos = null);

/// <summary>
/// <c>Ausente</c> (v4): a pasta está inacessível agora (HD desconectado, rede fora; conferida com prazo curto).
/// <c>VarridaEm</c> (v9, P3 da T-058): o <c>pasta.ultima_varredura</c>, que só muda quando a pasta é lida até o fim
/// (T-142); null = nunca lida até o fim.
/// </summary>
public sealed record PastaBiblioteca(long Id, string Caminho, int Jogos, bool Ausente, DateTimeOffset? VarridaEm);

public sealed record PastasR(IReadOnlyList<PastaBiblioteca> Pastas);

/// <summary><c>pastas.remover</c>, <c>jogo.detalhe</c> e <c>tags.apagar</c>.</summary>
public sealed record IdP(long Id);

/// <summary><c>biblioteca.varrer</c>, <c>nucleos.instalar</c> e <c>nucleos.reinstalar</c>: falso se já há uma em curso.</summary>
public sealed record IniciadaR(bool Iniciada);

public sealed record BibliotecaListarR(IReadOnlyList<JogoResumo> Jogos, IReadOnlyList<Sistema> Sistemas, IReadOnlyList<Tag> Tags);

public sealed record JogoDetalheR(JogoResumo Jogo, string? Desenvolvedora, IReadOnlyList<Slot> Slots,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    Recursos? Recursos = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    ConquistasJogo? Conquistas = null);

public sealed record JogoCorrigirP(
    long Id,
    string Nome,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SistemaId? Sistema = null);

/// <summary><c>jogo.corrigir</c> e <c>jogo.tags</c>.</summary>
public sealed record JogoR(JogoResumo Jogo);

public sealed record NomeP(string Nome);

public sealed record TagsR(IReadOnlyList<Tag> Tags);

public sealed record JogoTagsP(long Id, IReadOnlyList<long> Tags);

/// <summary>v11: + <c>ServidorBios</c> (sempre <c>disponivel</c>).</summary>
public sealed record ContasEstadoR(Conta Screenscraper, Conta Retroachievements, Conta ServidorBios);

public sealed record ContasConectarP(Servico Servico, string Usuario, string Senha);

public sealed record ServicoP(Servico Servico);

public sealed record ContaR(Conta Conta);

/// <summary>Lista vazia = os sistemas que têm jogos.</summary>
public sealed record NucleosInstalarP(IReadOnlyList<SistemaId> Sistemas);

public sealed record SistemaP(SistemaId Sistema);

/// <summary>
/// v12 (ADR-027): <c>EsperarMs</c> de 0 a 5.000 (omitido = 0): a troca para o jogo só acontece com o Runner carregado
/// <b>e</b> esse tempo passado desde o pedido. Fora da faixa = <c>INVALIDO</c> com a frase da tela.
/// </summary>
public sealed record JogoAbrirP(
    long Id,
    bool Continuar,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? EsperarMs = null) : IJsonOnDeserialized
{
    public const int EsperarMaximoMs = 5000;

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (EsperarMs is < 0 or > EsperarMaximoMs)
        {
            throw new JsonForaDoContrato("O tempo de espera da abertura vai de 0 a 5 segundos.");
        }
    }
}

/// <summary>O Runner está pronto.</summary>
public sealed record JogoAbrirR(long Sessao);

/// <summary><c>Slot</c> é 1..10 (sem auto); o atendente confere a faixa.</summary>
public sealed record PainelSalvarP(int Slot, bool Substituir);

/// <summary><c>painel.salvar</c> e <c>painel.apagar</c>.</summary>
public sealed record SlotsR(IReadOnlyList<Slot> Slots);

public sealed record PainelCarregarP(NumeroSlot Slot);

/// <summary><c>Slot</c> é 1..10 (sem auto); o atendente confere a faixa.</summary>
public sealed record PainelApagarP(int Slot);

/// <summary><c>painel.velocidade</c>, ida e volta: <c>X</c> ∈ <c>recursos.velocidades</c>.</summary>
public sealed record VelocidadeX(int X);

/// <summary><c>controles.capturar</c> (v6): sem <c>p</c>; a <c>entrada</c> é sempre um <c>paddle</c>.</summary>
public sealed record ControlesCapturarR(Entrada Entrada);

public sealed record AtualizacaoVerificarR(
    bool Disponivel,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Versao = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Notas = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? Bytes = null);

/// <summary><c>Confirmar</c> precisa ser <c>"APAGAR"</c>; o atendente confere.</summary>
public sealed record DadosApagarTudoP(string Confirmar);

/// <summary>v9 (O2-E6b): <c>Indice</c> de 0 até <c>discos.total - 1</c>; o atendente confere a faixa.</summary>
public sealed record PainelDiscoP(int Indice);

/// <summary>v9 (U-04, T-143): importa a BIOS de <c>Caminho</c> para a pasta de BIOS, conferida pelo MD5 do catálogo.</summary>
public sealed record BiosImportarP(SistemaId Sistema, string Caminho);

/// <summary>v9: o sistema com o <c>bios</c> atualizado (o mesmo formato do <c>biblioteca.listar.sistemas</c>).</summary>
public sealed record BiosImportarR(Sistema Sistema);

/// <summary>v9 (§4.6): o que gerou a cópia.</summary>
[JsonConverter(typeof(EnumKebab<MotivoCopia>))]
public enum MotivoCopia { Jogo, Diario, Manual, AntesDeRestaurar }

/// <summary>v9 (§4.6): uma cópia de backup; <c>Id</c> = nome do manifesto sem <c>.json</c> (<c>AAAAMMDD-HHmmss-&lt;motivo&gt;</c>).</summary>
public sealed record Copia(string Id, DateTimeOffset CriadoEm, MotivoCopia Motivo, int Arquivos, long Bytes);

/// <summary>v9: o jogo de um conflito.</summary>
public sealed record JogoConflito(long Id, string Nome);

/// <summary>
/// v9 (RN-05): arquivo local mais novo que o da cópia. <c>Arquivo</c> é relativo, como no manifesto; <c>Jogo</c> nulo
/// para o banco e o config.
/// </summary>
public sealed record Conflito(JogoConflito? Jogo, string Arquivo, DateTimeOffset LocalEm, DateTimeOffset CopiaEm);

/// <summary>v9: <c>backup.estado</c>.</summary>
public sealed record BackupEstadoR(Copia? Ultima, bool EmCurso, Erro? UltimoErro);

/// <summary>v9: <c>backup.listar</c>, a mais nova primeiro.</summary>
public sealed record BackupListarR(IReadOnlyList<Copia> Copias);

/// <summary>v9: <c>backup.comparar</c>.</summary>
public sealed record BackupIdP(string Id);

/// <summary>v9: <c>backup.comparar</c>.</summary>
public sealed record BackupCompararR(int Trocar, int Iguais, IReadOnlyList<Conflito> Conflitos);

/// <summary>v9 (RN-05): o que fazer com os arquivos locais mais novos que os da cópia.</summary>
[JsonConverter(typeof(EnumKebab<EscolhaConflitos>))]
public enum EscolhaConflitos { ManterLocal, UsarCopia }

/// <summary>v9: <c>backup.restaurar</c> (faz a cópia <c>antes-de-restaurar</c>, grava o pedido, responde e reinicia).</summary>
public sealed record BackupRestaurarP(string Id, EscolhaConflitos Conflitos);

/// <summary>
/// v11 (ADR-023): baixa do servidor do dono as BIOS que faltam; lista vazia = os sistemas com jogo não ausente. O
/// resultado vem no <c>bios.fim</c>.
/// </summary>
public sealed record BiosBaixarP(IReadOnlyList<SistemaId> Sistemas);

/// <summary>v11 (§4.8): <c>sync.estado</c>. <c>Ligado</c> = há pasta; <c>Pendentes</c> = jogos esperando envio.</summary>
public sealed record SyncEstadoR(bool Ligado, string? Pasta, string Aparelho, int Pendentes, DateTimeOffset? UltimoEnvio, Erro? UltimoErro)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ContaVps { get; init; }
}

public sealed class SyncVpsConectarP
{
    public required string Codigo { get; init; }

    public override string ToString() => "SyncVpsConectarP(***)";
}

/// <summary>v11: o lado do conflito que continua (<c>este</c> = o deste aparelho; <c>outro</c> = o da nuvem).</summary>
[JsonConverter(typeof(EnumCamel<LadoSync>))]
public enum LadoSync { Este, Outro }

/// <summary>v11: <c>sync.resolver</c> (<c>Id</c> do jogo); sem <c>r</c>. A UI chama o <c>jogo.abrir</c> de novo.</summary>
public sealed record SyncResolverP(long Id, LadoSync Usar);

/// <summary>
/// (v11, adendo 1, T-186) <c>sync.pular</c> (<c>Id</c> do jogo); sem <c>r</c> e sem erros: para a espera do puxar daquele
/// jogo como se o teto de 10 s estourasse (o B "Jogar com o save deste PC").
/// </summary>
public sealed record SyncPularP(long Id);

/// <summary>Nível do <c>log.ui</c> (v2): Information, Warning e Error no log do Shell.</summary>
[JsonConverter(typeof(EnumCamel<NivelLogUi>))]
public enum NivelLogUi { Info, Aviso, Erro }

public sealed record LogUiP(NivelLogUi Nivel, string Mensagem);

/// <summary>(v13, §4.9) <c>jogo.naoFunciona</c>: marca ou tira a marca manual (tirar também tira a automática).</summary>
public sealed record JogoNaoFuncionaP(long Id, bool Marcar);

/// <summary>(v13) <c>limpeza.resumo</c>: os ids de cada grupo da tela Limpar biblioteca, sem os jogos ausentes.</summary>
public sealed record LimpezaResumoR(
    IReadOnlyList<long> NaoFuncionam, IReadOnlyList<long> SemCapa, IReadOnlyList<long> NaoIdentificados,
    IReadOnlyList<GrupoDuplicado> Duplicados, int ProcurandoArte);

/// <summary>Regras comuns dos ids do <c>limpeza.conferir</c> e do <c>limpeza.apagar</c>.</summary>
internal static class RegrasIdsLimpeza
{
    public const int Maximo = 5000;

    public static void Validar(IReadOnlyList<long>? ids)
    {
        if (ids is null || ids.Count is 0 or > Maximo || ids.Distinct().Count() != ids.Count)
        {
            throw new JsonForaDoContrato("Escolha de 1 a 5.000 jogos, sem repetir.");
        }
    }
}

/// <summary>(v13) <c>limpeza.conferir</c>: de 1 a 5.000 ids, sem repetir.</summary>
public sealed record LimpezaIdsP(IReadOnlyList<long> Ids) : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized() => RegrasIdsLimpeza.Validar(Ids);
}

/// <summary>(v13) Os itens na ordem do pedido (ids sumidos ficam de fora) e a soma dos que vão (sem bloqueio).</summary>
public sealed record LimpezaConferirR(IReadOnlyList<ItemApagar> Itens, long Bytes);

/// <summary>
/// (v13) <c>limpeza.apagar</c>. <c>Definitivos</c> = a 2ª confirmação de quem vai de vez (DU-41a): contido em <c>Ids</c> e
/// sem repetir; omitido = nenhum.
/// </summary>
public sealed record LimpezaApagarP(
    IReadOnlyList<long> Ids,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<long>? Definitivos = null) : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized()
    {
        RegrasIdsLimpeza.Validar(Ids);
        if (Definitivos is { } d && (d.Distinct().Count() != d.Count || d.Except(Ids).Any()))
        {
            throw new JsonForaDoContrato("Só dá para apagar de vez os jogos que estão no pedido.");
        }
    }
}

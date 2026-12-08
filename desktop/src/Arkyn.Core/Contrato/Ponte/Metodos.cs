// SPDX-License-Identifier: MIT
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

public sealed record PastaFs(string Nome, string Caminho);

public sealed record FsListarR(string Caminho, string? Pai, IReadOnlyList<PastaFs> Pastas, int RomsAqui);

/// <summary><c>Ausente</c> (v4): a pasta está inacessível agora (HD desconectado, rede fora; conferida com prazo curto).</summary>
public sealed record PastaBiblioteca(long Id, string Caminho, int Jogos, bool Ausente);

public sealed record PastasR(IReadOnlyList<PastaBiblioteca> Pastas);

/// <summary><c>pastas.remover</c>, <c>jogo.detalhe</c> e <c>tags.apagar</c>.</summary>
public sealed record IdP(long Id);

/// <summary><c>biblioteca.varrer</c>, <c>nucleos.instalar</c> e <c>nucleos.reinstalar</c>: falso se já há uma em curso.</summary>
public sealed record IniciadaR(bool Iniciada);

public sealed record BibliotecaListarR(IReadOnlyList<JogoResumo> Jogos, IReadOnlyList<Sistema> Sistemas, IReadOnlyList<Tag> Tags);

public sealed record JogoDetalheR(JogoResumo Jogo, string? Desenvolvedora, IReadOnlyList<Slot> Slots);

public sealed record JogoCorrigirP(
    long Id,
    string Nome,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SistemaId? Sistema = null);

/// <summary><c>jogo.corrigir</c> e <c>jogo.tags</c>.</summary>
public sealed record JogoR(JogoResumo Jogo);

public sealed record NomeP(string Nome);

public sealed record TagsR(IReadOnlyList<Tag> Tags);

public sealed record JogoTagsP(long Id, IReadOnlyList<long> Tags);

public sealed record ContasEstadoR(Conta Screenscraper, Conta Retroachievements);

public sealed record ContasConectarP(Servico Servico, string Usuario, string Senha);

public sealed record ServicoP(Servico Servico);

public sealed record ContaR(Conta Conta);

/// <summary>Lista vazia = os sistemas que têm jogos.</summary>
public sealed record NucleosInstalarP(IReadOnlyList<SistemaId> Sistemas);

public sealed record SistemaP(SistemaId Sistema);

public sealed record JogoAbrirP(long Id, bool Continuar);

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

/// <summary>Nível do <c>log.ui</c> (v2): Information, Warning e Error no log do Shell.</summary>
[JsonConverter(typeof(EnumCamel<NivelLogUi>))]
public enum NivelLogUi { Info, Aviso, Erro }

public sealed record LogUiP(NivelLogUi Nivel, string Mensagem);

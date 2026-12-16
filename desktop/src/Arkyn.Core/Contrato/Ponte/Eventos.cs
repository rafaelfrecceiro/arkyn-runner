// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Arkyn.Core.Contrato.Ponte;

// Payloads (p) dos eventos do §7.1. O mapa evento → tipo fica em ContratoPonte.

[JsonConverter(typeof(EnumCamel<FaseVarredura>))]
public enum FaseVarredura { Listando, Identificando }

public sealed record VarreduraProgresso(FaseVarredura Fase, int Feitos, int Total);

/// <summary><c>Erro</c> (v4): só quando a varredura falhou; os contadores são o que ela chegou a fazer.</summary>
public sealed record VarreduraFim(
    int Novos,
    int Alterados,
    int Ausentes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Erro? Erro = null);

/// <summary>Delta da biblioteca, inclusive artes.</summary>
public sealed record JogosAlterados(IReadOnlyList<JogoResumo> Jogos, IReadOnlyList<long> Removidos);

public sealed record ArteProgresso(int Pendentes, int? CotaRestante, DateTimeOffset? PausadaAte);

[JsonConverter(typeof(EnumCamel<FaseNucleo>))]
public enum FaseNucleo { Baixando, Conferindo, Instalando, Pronto }

public sealed record NucleosProgresso(SistemaId Sistema, long Bytes, long Total, FaseNucleo Fase);

public sealed record NucleosErro(SistemaId Sistema, Erro Erro);

public sealed record RedeStatus(bool Online);

public sealed record JogoIniciado(long Id, long Sessao);

public sealed record Atalhos(string Rewind, string Acelerar, string Painel);

/// <summary>
/// v9 (O2-E6b): os discos do jogo aberto, só em jogo de mais de um disco: <c>Total</c> ≥ 2, <c>Atual</c> &lt;
/// <c>Total</c> e um nome por disco (das linhas do <c>.m3u</c>, nome do arquivo limpo).
/// </summary>
public sealed record Discos(int Atual, int Total, IReadOnlyList<string> Nomes) : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized()
    {
        if (Total < 2 || Atual < 0 || Atual >= Total || Nomes.Count != Total)
        {
            throw new JsonException("discos inconsistentes.");
        }
    }
}

/// <summary>
/// <c>Quadro</c> é uma URL em <c>tmp.arkyn</c>; v12: a imagem da <c>Area</c> como estava na tela (desde a T-197, um
/// BMP 32 bits), e <c>Imagem</c> = os ajustes da sessão. <c>Discos</c> (v9) omitido em jogo de um disco só.
/// </summary>
public sealed record PainelAbrir(
    long Id,
    string Quadro,
    Area Area,
    AjustesImagem Imagem,
    IReadOnlyList<Slot> Slots,
    int Velocidade,
    Recursos Recursos,
    Atalhos Atalhos,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Discos? Discos = null);

[JsonConverter(typeof(EnumCamel<MotivoEncerramento>))]
public enum MotivoEncerramento { Saiu, Erro, Travou }

/// <summary>
/// v12: <c>Quadro</c> (URL <c>tmp.arkyn</c>) e <c>Area</c> vêm juntos e só com <c>motivo: 'saiu'</c>: o último quadro "como na
/// tela", para a saída "Janela" quando o painel não estava aberto.
/// </summary>
public sealed record JogoEncerrado(
    long Id,
    long Segundos,
    MotivoEncerramento Motivo,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Erro? Erro = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Quadro = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Area? Area = null) : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized()
    {
        if ((Quadro is null) != (Area is null) || (Quadro is not null && Motivo != MotivoEncerramento.Saiu))
        {
            throw new JsonException("jogo.encerrado: quadro e area vêm juntos e só com motivo 'saiu'.");
        }
    }
}

[JsonConverter(typeof(EnumCamel<FaseAtualizacao>))]
public enum FaseAtualizacao { Baixando, Aplicando }

/// <summary>O único número fracionário do contrato (a fixture traz 42.5).</summary>
public sealed record AtualizacaoProgresso(FaseAtualizacao Fase, double Porcento);

/// <summary>v9 (§4.6): fase do backup em curso.</summary>
[JsonConverter(typeof(EnumCamel<FaseBackup>))]
public enum FaseBackup { Lendo, Copiando, Limpando }

/// <summary>v9: <c>backup.progresso</c>.</summary>
public sealed record BackupProgresso(FaseBackup Fase, int Feitos, int Total);

/// <summary>v9: <c>backup.fim</c>, com a cópia feita ou o erro (só um dos dois).</summary>
public sealed record BackupFim(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Copia? Copia = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Erro? Erro = null) : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized()
    {
        if ((Copia is null) == (Erro is null))
        {
            throw new JsonException("backup.fim leva a cópia ou o erro, só um.");
        }
    }
}

/// <summary>
/// v11 (ADR-023): fim do <c>bios.baixar</c> (ou do download no boot, na varredura e no <c>jogo.abrir</c>). <c>Sistemas</c>
/// = os tocados, com o <c>bios</c> atualizado; <c>Erro</c> só quando algo falhou.
/// </summary>
public sealed record BiosFim(
    IReadOnlyList<Sistema> Sistemas,
    int Baixadas,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Erro? Erro = null);

/// <summary>v11 (§4.8): fase do puxar durante o <c>jogo.abrir</c>.</summary>
[JsonConverter(typeof(EnumCamel<FaseSync>))]
public enum FaseSync { Buscando, Chegando, Aplicando }

/// <summary>
/// v11: <c>sync.progresso</c> (só durante o <c>jogo.abrir</c>). (v11, adendo 1, T-186) <c>Aparelho</c> = o nome do aparelho
/// de onde vem o save (<c>aparelho.nome</c> do manifesto trazido; com mais de um, o da maior revisão), no <c>chegando</c> e
/// no <c>aplicando</c>; falta no <c>buscando</c>. (v12, adendo 1, T-212) <c>GravadoEm</c> = o <c>gravadoEm</c> do mesmo
/// manifesto (o relógio de quem gravou, só para a legenda "continuando de hoje, 21:05 · do &lt;aparelho&gt;"), com a mesma
/// regra de presença do <c>Aparelho</c>.
/// </summary>
public sealed record SyncProgresso(
    long Id,
    FaseSync Fase,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Aparelho = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? GravadoEm = null);

/// <summary>
/// v11: <c>sync.status</c> (depois de cada envio ou falha). (v11, adendo 1, T-186) <c>Jogo</c> = o jogo de que o evento fala
/// (envio ao sair, espera estourada ou pulada no puxar); falta quando o evento é de vários jogos.
/// </summary>
public sealed record SyncStatus(
    int Pendentes,
    Erro? UltimoErro,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JogoSyncStatus? Jogo = null);

/// <summary>(v11, adendo 1) O jogo do <c>sync.status</c>.</summary>
public sealed record JogoSyncStatus(long Id, string Nome);

/// <summary>(v13) <c>limpeza.progresso</c>: um por jogo concluído (apagado ou recusado).</summary>
public sealed record LimpezaProgresso(int Feitos, int Total) : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized()
    {
        if (Feitos < 0 || Total < 1 || Feitos > Total)
        {
            throw new JsonException("limpeza.progresso fora da faixa.");
        }
    }
}

/// <summary>(v13) Um jogo que o <c>limpeza.apagar</c> não apagou, com o erro (<c>INVALIDO</c> ou <c>INTERNO</c>).</summary>
public sealed record RecusadoLimpeza(long Id, Erro Erro);

/// <summary>(v13) <c>limpeza.fim</c>: sempre sai, depois do <c>jogos.alterados</c> da limpeza.</summary>
public sealed record LimpezaFim(IReadOnlyList<long> Apagados, IReadOnlyList<RecusadoLimpeza> Recusados, long Bytes, int Definitivos);

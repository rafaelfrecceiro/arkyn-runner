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

/// <summary><c>Quadro</c> é uma URL em <c>tmp.arkyn</c>. <c>Discos</c> (v9) omitido em jogo de um disco só.</summary>
public sealed record PainelAbrir(
    long Id,
    string Quadro,
    IReadOnlyList<Slot> Slots,
    int Velocidade,
    Recursos Recursos,
    Atalhos Atalhos,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Discos? Discos = null);

[JsonConverter(typeof(EnumCamel<MotivoEncerramento>))]
public enum MotivoEncerramento { Saiu, Erro, Travou }

public sealed record JogoEncerrado(
    long Id,
    long Segundos,
    MotivoEncerramento Motivo,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Erro? Erro = null);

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

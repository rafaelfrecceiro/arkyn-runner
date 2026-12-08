// SPDX-License-Identifier: MIT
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

/// <summary><c>Quadro</c> é uma URL em <c>tmp.arkyn</c>.</summary>
public sealed record PainelAbrir(long Id, string Quadro, IReadOnlyList<Slot> Slots, int Velocidade, Recursos Recursos, Atalhos Atalhos);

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

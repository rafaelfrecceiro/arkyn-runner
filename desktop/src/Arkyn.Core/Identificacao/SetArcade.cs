// SPDX-License-Identifier: MIT
namespace Arkyn.Core.Identificacao;

/// <summary>Origem do set. Um mesmo nome pode existir nos dois índices.</summary>
public enum BaseArcade { Fbneo = 0, Mame = 1 }

public enum TipoSetArcade { Jogo = 0, Bios = 1, Outro = 2 }

/// <summary>Metadados de um set. RomOf pode apontar para o set pai ou para uma BIOS.</summary>
public sealed record SetArcade(
    BaseArcade Base, string Nome, string Descricao, string? Ano, string? Fabricante,
    string? CloneOf, string? RomOf, int? Rotacao, bool? Vertical, bool? SalvaEstado,
    IReadOnlyList<uint> Crcs, TipoSetArcade Tipo = TipoSetArcade.Jogo);

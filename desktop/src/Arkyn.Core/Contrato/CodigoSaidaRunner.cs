// SPDX-License-Identifier: MIT
namespace Arkyn.Core.Contrato;

/// <summary>Códigos de saída do <c>Arkyn.Runner.exe</c> (contrato §7.2 do tecnico.md).</summary>
/// <remarks>Qualquer outro código, ou status NTSTATUS, vira <c>EMULADOR_FALHOU</c> no Shell.</remarks>
public enum CodigoSaidaRunner
{
    Ok = 0,
    NucleoAusente = 10,
    BiosAusente = 11,
    RomIlegivel = 12,
    JogoRecusado = 13,
    FalhaVideoAudio = 14,
    SaveIncompativel = 15,
}

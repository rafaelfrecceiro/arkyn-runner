// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Libretro;

namespace Arkyn.Runner.Diagnostico;

internal static class Relatorio
{
    /// <summary>Lista no log os comandos de ambiente que o núcleo pediu (para o relatório do spike).</summary>
    public static void Ambiente(Nucleo nucleo)
    {
        Log.Info($"Ambiente pedido por {nucleo.NomeNucleo} ({nucleo.Ambiente.Count} comandos):");
        foreach (var (cmd, (vezes, ok)) in nucleo.Ambiente)
        {
            Log.Info($"  amb {cmd,3} {ComandosAmbiente.Nome(cmd),-40} x{vezes,-6} {(ok ? "atendido" : "não suportado")}");
        }
        if (nucleo.QuirksSerializacao != 0)
        {
            Log.Info($"  quirks de serialização: 0x{nucleo.QuirksSerializacao:x}");
        }
        foreach (var (chave, valor) in nucleo.Opcoes.Padroes.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            Log.Info($"  opção {chave} = {nucleo.Opcoes.Valor(chave)} (padrão {valor})");
        }
    }
}

// SPDX-License-Identifier: MIT
namespace Arkyn.Core.Slots;

/// <summary>
/// Gravação atômica de um arquivo de save (<c>.srm</c>, trio do slot): escreve num <c>.tmp</c> ao lado, força para o
/// disco e troca por <c>MoveFileEx(REPLACE_EXISTING)</c>. Quem lê vê o arquivo antigo inteiro ou o novo inteiro, nunca
/// a metade, mesmo se o processo morrer ou a energia acabar no meio (o <c>.tmp</c> que sobrar é ignorado e
/// sobrescrito na próxima vez).
/// </summary>
public static class GravacaoAtomica
{
    public static void Gravar(string caminho, ReadOnlySpan<byte> dados)
    {
        var pasta = Path.GetDirectoryName(Path.GetFullPath(caminho))!;
        Directory.CreateDirectory(pasta);
        var tmp = caminho + ".tmp";
        using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            f.Write(dados);
            f.Flush(flushToDisk: true);
        }
        File.Move(tmp, caminho, overwrite: true);
    }

    /// <summary>Disco cheio (<c>ERROR_DISK_FULL</c> ou <c>ERROR_HANDLE_DISK_FULL</c> no Windows).</summary>
    public static bool DiscoCheio(IOException ex) => (ex.HResult & 0xFFFF) is 112 or 39;
}

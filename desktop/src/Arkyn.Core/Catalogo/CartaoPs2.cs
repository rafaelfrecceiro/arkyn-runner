// SPDX-License-Identifier: MIT
using Arkyn.Core.Slots;

namespace Arkyn.Core.Catalogo;

/// <summary>Importa o cartão da prévia, gravado pelo núcleo com o nome do disco, antes de consultar a nuvem.</summary>
public static class CartaoPs2
{
    public static void Migrar(string pasta, string disco, SalvoNucleo cartao)
    {
        var destino = Path.Combine(pasta, cartao.Nome);
        if (!Directory.Exists(pasta) || File.Exists(destino))
        {
            return;
        }

        var nomeDisco = Path.GetFileNameWithoutExtension(disco);
        var anterior = Path.Combine(pasta, cartao.Padrao.Replace("*", nomeDisco, StringComparison.Ordinal));
        if (!File.Exists(anterior))
        {
            // Se o disco foi renomeado ou convertido em CHD, só é seguro inferir a origem quando existe um único cartão.
            var candidatos = Directory.EnumerateFiles(pasta, cartao.Padrao).Take(2).ToArray();
            if (candidatos.Length != 1)
            {
                return;
            }
            anterior = candidatos[0];
        }

        var temporario = Path.Combine(pasta, $".cartao-{Guid.NewGuid():N}.tmp");
        try
        {
            GravacaoAtomica.Preparar(temporario, File.ReadAllBytes(anterior));
            File.Move(temporario, destino);
        }
        catch (IOException) when (File.Exists(destino))
        {
            // Outro processo já publicou o cartão estável.
        }
        finally
        {
            File.Delete(temporario);
        }
    }
}

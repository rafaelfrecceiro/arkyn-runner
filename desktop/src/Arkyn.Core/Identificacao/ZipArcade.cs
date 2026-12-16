// SPDX-License-Identifier: MIT
using System.IO.Compression;
using Arkyn.Core.Contrato.Ponte;

namespace Arkyn.Core.Identificacao;

/// <summary>Classifica um ZIP pelo nome do set e pelos CRCs do diretório central.</summary>
internal sealed class ZipArcade(IndiceIdentificacao indice)
{
    public ImpressaoRom? Classificar(string caminho, ZipArchive zip, bool arcade, bool mame, CancellationToken ct)
    {
        var nome = Path.GetFileNameWithoutExtension(caminho);
        var fbneo = arcade ? indice.LerSetArcade(BaseArcade.Fbneo, nome) : null;
        var mameSet = mame ? indice.LerSetArcade(BaseArcade.Mame, nome) : null;
        if (fbneo is null && mameSet is null)
        {
            return null; // segue o fluxo normal de ZIPs de consoles
        }

        var entradas = zip.Entries.Where(e => e.Length > 0 && !e.FullName.EndsWith('/')
            && Path.GetExtension(e.Name).ToLowerInvariant() is not (".txt" or ".nfo" or ".diz")).ToArray();
        // (B-117) ROMs de dispositivo (o dl-1425.bin do QSound) vêm junto nos ZIPs non-merged. O FBNeo ignora arquivos
        // extras e o DAT dele não lista dispositivos: ali valem os do set MAME de mesmo nome.
        var dispositivosMame = (mameSet ?? (fbneo is null ? null : indice.LerSetArcade(BaseArcade.Mame, nome)))?.CrcsDispositivo ?? [];
        var validoFbneo = Confere(fbneo, [.. fbneo?.CrcsDispositivo ?? [], .. dispositivosMame], entradas, ct);
        var validoMame = Confere(mameSet, [.. dispositivosMame], entradas, ct);
        if (validoFbneo || validoMame)
        {
            var set = Escolher(validoFbneo ? fbneo : null, validoMame ? mameSet : null, caminho)!;
            return new ImpressaoRom(Sistema(set.Base), null, entradas.Sum(e => e.Length), set.Nome);
        }

        var conhecido = Escolher(fbneo is { Tipo: TipoSetArcade.Jogo } ? fbneo : null,
            mameSet is { Tipo: TipoSetArcade.Jogo } ? mameSet : null, caminho);
        // Um set jogável de outra revisão fica identificável na biblioteca e ganha o aviso na abertura.
        return conhecido is null ? ImpressaoRom.NaoEJogo : new ImpressaoRom(Sistema(conhecido.Base), null, 0, null);
    }

    /// <param name="dispositivos">CRCs tolerados por serem de ROM de dispositivo do set. Nunca bastam sozinhos: o ZIP
    /// precisa de pelo menos uma ROM do próprio set.</param>
    private bool Confere(SetArcade? set, HashSet<uint> dispositivos, IReadOnlyList<ZipArchiveEntry> entradas, CancellationToken ct)
    {
        if (set is not { Tipo: TipoSetArcade.Jogo } || entradas.Count == 0)
        {
            return false;
        }

        // Um set split só contém seus próprios arquivos. O núcleo ainda verifica as dependências e ROMs obrigatórias.
        var crcs = set.Crcs.ToHashSet();
        var clones = new Dictionary<string, HashSet<uint>>(StringComparer.OrdinalIgnoreCase);
        var encontrouRomDoSet = false;
        foreach (var entrada in entradas)
        {
            ct.ThrowIfCancellationRequested();
            if (crcs.Contains(entrada.Crc32))
            {
                encontrouRomDoSet = true;
                continue;
            }
            if (dispositivos.Contains(entrada.Crc32))
            {
                continue;
            }

            // Num set merged, o ZIP do pai também pode conter as ROMs dos clones em subpastas.
            var separador = entrada.FullName.IndexOf('/');
            if (separador <= 0)
            {
                return false;
            }

            var pasta = entrada.FullName[..separador];
            if (!clones.TryGetValue(pasta, out var crcsClone))
            {
                var clone = indice.PorSetArcade(set.Base, pasta);
                crcsClone = clone?.CloneOf?.Equals(set.Nome, StringComparison.OrdinalIgnoreCase) == true
                    ? clone.Crcs.ToHashSet() : [];
                clones.Add(pasta, crcsClone);
            }
            if (!crcsClone.Contains(entrada.Crc32))
            {
                return false;
            }
        }

        return encontrouRomDoSet;
    }

    /// <summary>
    /// (v27, T-215, §4.9) O arquivo do set pai que falta para um clone de romset <i>split</i>: o ZIP do clone só traz o
    /// que é dele, e o núcleo procura o resto no ZIP do pai, na mesma pasta. Falta o pai quando o clone não traz alguma
    /// ROM que vem do pai (fora as da BIOS, que tem regra própria) e o <c>&lt;pai&gt;.zip</c> não está ao lado. Um ZIP
    /// <i>non-merged</i> traz tudo e não precisa do pai.
    /// </summary>
    /// <returns><c>&lt;pai&gt;.zip</c>, ou nulo quando não falta nada (ou o set não é clone).</returns>
    public string? PaiFaltando(string caminho, ZipArchive zip, BaseArcade baseArcade, CancellationToken ct)
    {
        var nome = Path.GetFileNameWithoutExtension(caminho);
        if (indice.PorSetArcade(baseArcade, nome) is not { CloneOf: { Length: > 0 } nomePai } set
            || indice.PorSetArcade(baseArcade, nomePai) is not { } pai)
        {
            return null;
        }
        var arquivoPai = nomePai + Path.GetExtension(caminho);
        if (File.Exists(Path.Combine(Path.GetDirectoryName(caminho) ?? "", arquivoPai)))
        {
            return null;
        }

        var daBios = indice.BiosDoSet(baseArcade, nome)?.Crcs.ToHashSet() ?? [];
        var doPai = set.Crcs.Intersect(pai.Crcs).Where(c => !daBios.Contains(c)).ToHashSet();
        foreach (var entrada in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            doPai.Remove(entrada.Crc32);
        }
        return doPai.Count > 0 ? arquivoPai : null;
    }

    private static SetArcade? Escolher(SetArcade? fbneo, SetArcade? mame, string caminho)
    {
        if (fbneo is null || mame is null)
        {
            return fbneo ?? mame;
        }

        // A pasta mais próxima decide. Sem indicação, Arcade é a estante padrão.
        for (var pasta = Path.GetDirectoryName(caminho); !string.IsNullOrEmpty(pasta); pasta = Path.GetDirectoryName(pasta))
        {
            var nome = Path.GetFileName(pasta);
            if (nome.Contains("mame", StringComparison.OrdinalIgnoreCase))
            {
                return mame;
            }
            if (nome.Contains("fbneo", StringComparison.OrdinalIgnoreCase) || nome.Contains("fba", StringComparison.OrdinalIgnoreCase))
            {
                return fbneo;
            }
        }
        return fbneo;
    }

    internal static SistemaId Sistema(BaseArcade baseArcade) =>
        baseArcade == BaseArcade.Mame ? SistemaId.Mame : SistemaId.Arcade;
}

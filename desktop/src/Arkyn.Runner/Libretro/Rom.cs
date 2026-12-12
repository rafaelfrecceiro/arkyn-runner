// SPDX-License-Identifier: GPL-2.0-or-later
using System.IO.Compression;

namespace Arkyn.Runner.Libretro;

/// <summary>
/// ROM pronta para o <c>retro_load_game</c>: o caminho que o núcleo vê e, se ele não pede caminho, os bytes.
/// <para>
/// Zip (§7.2 "ROM em memória"): sem <c>need_fullpath</c>, a entrada escolhida vai para a memória e o caminho segue a
/// convenção do RetroArch, <c>jogo.zip#entrada.ext</c> (núcleos como o Genesis Plus GX decidem o sistema pela
/// extensão). Com <c>need_fullpath</c> (PS1), o zip é extraído inteiro numa subpasta do <c>tmp</c>, apagada no fim.
/// </para>
/// A pasta de ROMs nunca é escrita (RN-04): só leitura, com <c>FileShare.Read</c>.
/// </summary>
internal sealed class Rom : IDisposable
{
    /// <summary>Teto de uma entrada lida para a memória (o maior cartucho do MVP tem 32 MB; isto barra zip-bomba).</summary>
    internal const long TetoEmMemoria = 256L * 1024 * 1024;

    /// <summary>Arquivos que descrevem um disco e apontam para as faixas: preferidos quando o zip tem os dois.</summary>
    private static readonly string[] Descritores = ["m3u", "cue", "ccd", "toc"];

    private readonly string? _pastaExtraida;

    private Rom(string caminho, byte[]? dados, string? pastaExtraida)
    {
        Caminho = caminho;
        Dados = dados;
        _pastaExtraida = pastaExtraida;
    }

    /// <summary>O que vai em <c>retro_game_info.path</c>.</summary>
    public string Caminho { get; }

    /// <summary>Conteúdo para <c>retro_game_info.data</c>; nulo quando o núcleo lê pelo caminho.</summary>
    public byte[]? Dados { get; }

    /// <param name="extensoesValidas"><c>retro_system_info.valid_extensions</c> (ex.: <c>"gb|gbc|dmg"</c>).</param>
    /// <param name="tmp">Onde extrair o zip quando o núcleo pede caminho.</param>
    /// <exception cref="RomIlegivelException"/>
    public static Rom Abrir(string caminho, bool precisaCaminho, string extensoesValidas, string tmp, bool bloquearExtracao = false)
    {
        caminho = Path.GetFullPath(caminho);
        try
        {
            if (!File.Exists(caminho))
            {
                throw new RomIlegivelException($"ROM não encontrada: {caminho}");
            }
            // B-003: alguns núcleos (Snes9x) aceitam 0 byte e abrem uma tela preta; arquivo vazio nunca é jogo.
            if (new FileInfo(caminho).Length == 0)
            {
                throw new RomIlegivelException($"ROM vazia (0 byte): {caminho}");
            }
            var validas = Extensoes(extensoesValidas);
            if (!bloquearExtracao && Extensao(caminho) == "zip" && !validas.Contains("zip"))
            {
                return AbrirZip(caminho, precisaCaminho, validas, tmp);
            }
            if (precisaCaminho)
            {
                using (new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    // só confere que dá para ler; o núcleo abre sozinho
                }
                return new Rom(caminho, null, null);
            }
            return new Rom(caminho, LerTudo(caminho), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
            throw new RomIlegivelException($"ROM ilegível ({caminho}): {ex.Message}", ex);
        }
    }

    private static Rom AbrirZip(string caminho, bool precisaCaminho, HashSet<string> validas, string tmp)
    {
        using var zip = ZipFile.OpenRead(caminho);
        var entrada = Escolher(zip.Entries, validas)
            ?? throw new RomIlegivelException($"O zip não tem arquivo que o núcleo aceite ({string.Join(", ", validas)}): {caminho}");
        if (entrada.Length == 0)
        {
            throw new RomIlegivelException($"ROM vazia (0 byte) dentro do zip: {caminho}#{entrada.FullName}");
        }
        if (!precisaCaminho)
        {
            if (entrada.Length > TetoEmMemoria)
            {
                throw new RomIlegivelException($"Entrada grande demais para a memória ({entrada.Length:N0} bytes): {entrada.FullName}");
            }
            var dados = new byte[entrada.Length];
            using (var s = entrada.Open())
            {
                s.ReadExactly(dados);
            }
            return new Rom($"{caminho}#{entrada.FullName}", dados, null);
        }

        var pasta = Path.Combine(Path.GetFullPath(tmp), $"rom-{Environment.ProcessId}");
        if (Directory.Exists(pasta))
        {
            Directory.Delete(pasta, recursive: true);
        }
        Directory.CreateDirectory(pasta);
        try
        {
            var raiz = pasta + Path.DirectorySeparatorChar;
            foreach (var e in zip.Entries.Where(e => e.Name.Length > 0))
            {
                var destino = Path.GetFullPath(Path.Combine(pasta, e.FullName));
                if (!destino.StartsWith(raiz, StringComparison.OrdinalIgnoreCase))
                {
                    throw new RomIlegivelException($"Entrada fora da pasta (zip slip): {e.FullName}");
                }
                Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
                e.ExtractToFile(destino);
            }
            return new Rom(Path.GetFullPath(Path.Combine(pasta, entrada.FullName)), null, pasta);
        }
        catch
        {
            ApagarPasta(pasta);
            throw;
        }
    }

    /// <summary>Descritor de disco primeiro (o <c>.cue</c>, não a faixa <c>.bin</c>); senão, a primeira entrada válida.</summary>
    internal static ZipArchiveEntry? Escolher(IEnumerable<ZipArchiveEntry> entradas, HashSet<string> validas)
    {
        var candidatas = entradas.Where(e => e.Name.Length > 0 && validas.Contains(Extensao(e.Name))).ToList();
        return candidatas.FirstOrDefault(e => Descritores.Contains(Extensao(e.Name))) ?? candidatas.FirstOrDefault();
    }

    internal static HashSet<string> Extensoes(string lista) =>
        lista.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => x.ToLowerInvariant())
            .ToHashSet(StringComparer.Ordinal);

    private static string Extensao(string nome) => Path.GetExtension(nome).TrimStart('.').ToLowerInvariant();

    private static byte[] LerTudo(string caminho)
    {
        using var f = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (f.Length > TetoEmMemoria)
        {
            throw new RomIlegivelException($"ROM grande demais para a memória ({f.Length:N0} bytes): {caminho}");
        }
        var dados = new byte[f.Length];
        f.ReadExactly(dados);
        return dados;
    }

    private static void ApagarPasta(string pasta)
    {
        try
        {
            Directory.Delete(pasta, recursive: true);
        }
        catch (IOException)
        {
            // fica no tmp, que o Shell limpa
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public void Dispose()
    {
        if (_pastaExtraida is not null)
        {
            ApagarPasta(_pastaExtraida);
        }
    }
}

/// <summary>ROM que não dá para ler (código de saída 12).</summary>
internal sealed class RomIlegivelException(string mensagem, Exception? interna = null) : Exception(mensagem, interna);

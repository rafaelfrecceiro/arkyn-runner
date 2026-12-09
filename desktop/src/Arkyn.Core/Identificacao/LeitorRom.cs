// SPDX-License-Identifier: MIT
using System.IO.Compression;
using Arkyn.Core.Catalogo;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Core.Identificacao.Chd;

namespace Arkyn.Core.Identificacao;

/// <summary>
/// O que a varredura tira do <b>conteúdo</b> de um arquivo: a parte cara, guardada no <c>cache_hash</c> para a
/// revarredura não reler o que não mudou. <see cref="Sistema"/> nulo = o arquivo não é jogo (zip sem ROM,
/// trilha de CD solta), e isso também vai para o cache.
/// </summary>
/// <param name="Crc32">CRC32 do conteúdo sem cabeçalho (cartuchos).</param>
/// <param name="TamanhoConteudo">Cartucho: bytes sem cabeçalho (o que o DAT registra). Disco: soma das trilhas.</param>
/// <param name="Serial">Serial normalizado lido do disco (<c>SLUS00594</c>).</param>
public sealed record ImpressaoRom(SistemaId? Sistema, uint? Crc32, long TamanhoConteudo, string? Serial)
{
    public static ImpressaoRom NaoEJogo { get; } = new(null, null, 0, null);

    public bool EJogo => Sistema is not null;
}

/// <summary>Leitura do conteúdo de uma ROM. Interface para os testes contarem as leituras.</summary>
public interface ILeitorRom
{
    /// <summary>Lê o arquivo (sempre só leitura, RN-04). Erro de E/S (arquivo preso, sem permissão) sobe;
    /// arquivo em formato inválido (zip corrompido) volta como <see cref="ImpressaoRom.NaoEJogo"/>.</summary>
    ImpressaoRom Ler(string caminho, CancellationToken ct = default);
}

/// <summary>
/// Leitor das ROMs pelo catálogo (ADR-007): extensão → sistema; zip lido por dentro (o CRC da entrada vem do
/// próprio zip quando não há cabeçalho a tirar); CRC sem cabeçalho; <c>.cue</c>, <c>.chd</c> e <c>.m3u</c> → serial do PS1.
/// Nenhum arquivo é aberto com escrita nem extraído para o disco (RN-04).
/// </summary>
public sealed class LeitorRom(CatalogoSistemas catalogo) : ILeitorRom
{
    /// <summary>
    /// Versão das regras de leitura (guardada no <c>cache_hash</c>): sobe quando o CRC de algum formato muda, e a
    /// varredura relê o que ainda não foi identificado com a versão antiga. 2 = B-017 (Mega Drive <c>.smd</c>,
    /// <c>.md</c> MGD e cabeçalho de 512 bytes convertidos para binário); 3 = T-115 (serial do PS1 dentro do <c>.chd</c>).
    /// </summary>
    public const int Versao = 3;

    /// <summary>Formatos de disco: identificados pelo serial, não pelo CRC.</summary>
    public static readonly IReadOnlySet<string> ExtensoesDisco = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".cue", ".m3u", ".chd" };

    /// <summary>Sincronismo de um setor bruto de CD (<c>00 FF×10 00</c>): um <c>.bin</c> assim é trilha de disco, não cartucho.</summary>
    private static readonly byte[] SincronismoCd = [0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00];

    public ImpressaoRom Ler(string caminho, CancellationToken ct = default)
    {
        var extensao = Path.GetExtension(caminho).ToLowerInvariant();
        try
        {
            return extensao switch
            {
                ".zip" => LerZip(caminho, ct),
                ".cue" => LerCue(caminho),
                ".m3u" => LerM3u(caminho),
                ".chd" => LerChd(caminho),
                _ => LerCartucho(caminho, extensao, ct),
            };
        }
        catch (InvalidDataException)
        {
            return ImpressaoRom.NaoEJogo;
        }
    }

    /// <summary>O sistema da extensão, se só um sistema a aceita (o <c>.zip</c> é resolvido pelo conteúdo).</summary>
    public SistemaId? SistemaDe(string extensao) =>
        catalogo.PorExtensao(extensao) is [var unico] ? unico.Id : null;

    private ImpressaoRom LerCartucho(string caminho, string extensao, CancellationToken ct)
    {
        if (SistemaDe(extensao) is not { } sistema)
        {
            return ImpressaoRom.NaoEJogo;
        }
        using var fluxo = Abrir(caminho);
        if (extensao == ".bin" && ETrilhaDeCd(fluxo))
        {
            return ImpressaoRom.NaoEJogo;
        }
        fluxo.Position = 0;
        var (crc, tamanho) = Crc32Rom.Calcular(fluxo, sistema, fluxo.Length, ct);
        return new ImpressaoRom(sistema, crc, tamanho, null);
    }

    private ImpressaoRom LerZip(string caminho, CancellationToken ct)
    {
        using var fluxo = Abrir(caminho);
        using var zip = new ZipArchive(fluxo, ZipArchiveMode.Read);
        // A primeira entrada (em ordem de nome) com extensão de cartucho de um sistema só.
        var escolha = zip.Entries
            .Where(e => e.Length > 0 && !e.FullName.EndsWith('/'))
            .OrderBy(e => e.FullName, StringComparer.Ordinal)
            .Select(e => (Entrada: e, Sistema: SistemaDe(Path.GetExtension(e.Name))))
            .FirstOrDefault(x => x.Sistema is not null && !ExtensoesDisco.Contains(Path.GetExtension(x.Entrada.Name)));
        if (escolha.Sistema is not { } sistema)
        {
            return ImpressaoRom.NaoEJogo;
        }
        var entrada = escolha.Entrada;
        if (!PrecisaTirarCabecalho(entrada, sistema))
        {
            // Sem cabeçalho a tirar, o CRC32 gravado no zip já é o do conteúdo: nada a descompactar.
            return new ImpressaoRom(sistema, entrada.Crc32, entrada.Length, null);
        }
        using var conteudo = entrada.Open();
        var (crc, tamanho) = Crc32Rom.Calcular(conteudo, sistema, entrada.Length, ct);
        return new ImpressaoRom(sistema, crc, tamanho, null);
    }

    private static bool PrecisaTirarCabecalho(ZipArchiveEntry entrada, SistemaId sistema)
    {
        switch (sistema)
        {
            case SistemaId.Snes:
                return entrada.Length % 1024 == Crc32Rom.TamanhoCopiadoraSnes;
            case SistemaId.Nes:
                Span<byte> inicio = stackalloc byte[4];
                using (var conteudo = entrada.Open())
                {
                    return conteudo.ReadAtLeast(inicio, 4, throwOnEndOfStream: false) == 4 && Crc32Rom.TemINes(inicio);
                }
            case SistemaId.Md:
                // .smd, .md (MGD) ou com cabeçalho: o CRC do zip é o do arquivo convertido, não o do binário.
                return Crc32Rom.MdPodeEstarConvertido(entrada.Length, Path.GetExtension(entrada.Name));
            default:
                return false;
        }
    }

    private ImpressaoRom LerCue(string caminho)
    {
        if (SistemaDe(".cue") is not { } sistema || ListasDeDisco.LerCue(caminho) is not { } folha)
        {
            return ImpressaoRom.NaoEJogo;
        }
        var tamanho = folha.Arquivos.Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(a => new FileInfo(a)).Where(f => f.Exists).Sum(f => f.Length);
        var serial = folha.Dados is { } faixa && File.Exists(faixa.Arquivo) ? LeitorIsoPs1.LerSerial(faixa) : null;
        return new ImpressaoRom(sistema, null, tamanho, serial);
    }

    /// <summary>
    /// (T-115) O serial vem do <c>SYSTEM.CNF</c> da trilha 1 dentro do CHD; o tamanho continua o do arquivo (é ele que
    /// entra na chave de quem segue sem serial, §4.2). CHD que o leitor não entende segue jogo, sem serial.
    /// </summary>
    private ImpressaoRom LerChd(string caminho) =>
        SistemaDe(".chd") is { } sistema
            ? new ImpressaoRom(sistema, null, new FileInfo(caminho).Length, LeitorChd.LerSerial(caminho))
            : ImpressaoRom.NaoEJogo;

    /// <summary>O jogo do <c>.m3u</c> é o primeiro disco: o serial e o tamanho vêm dele.</summary>
    private ImpressaoRom LerM3u(string caminho)
    {
        if (SistemaDe(".m3u") is not { } sistema)
        {
            return ImpressaoRom.NaoEJogo;
        }
        var primeiro = ListasDeDisco.LerM3u(caminho).FirstOrDefault(File.Exists);
        if (primeiro is null)
        {
            return ImpressaoRom.NaoEJogo;
        }
        var disco = Path.GetExtension(primeiro).ToLowerInvariant() switch
        {
            ".cue" => LerCue(primeiro),
            ".chd" => LerChd(primeiro),
            _ => new ImpressaoRom(sistema, null, new FileInfo(primeiro).Length, null),
        };
        return disco with { Sistema = sistema };
    }

    private static bool ETrilhaDeCd(FileStream fluxo)
    {
        Span<byte> inicio = stackalloc byte[12];
        return fluxo.ReadAtLeast(inicio, 12, throwOnEndOfStream: false) == 12 && inicio.SequenceEqual(SincronismoCd);
    }

    private static FileStream Abrir(string caminho) =>
        new(caminho, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.SequentialScan);
}

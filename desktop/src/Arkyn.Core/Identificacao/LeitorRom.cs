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
/// <param name="Serial">Serial normalizado do disco (<c>SLUS00594</c>) ou nome do set confirmado para arcade.</param>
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
/// (v21, T-175) As extensões ambíguas pelo conteúdo (§6.3): o <c>.bin</c> (solto ou no zip) é Mega Drive com
/// <c>SEGA</c> em 0x100, senão Atari 2600 ou 5200 pela pasta-mãe ("2600", "5200"), senão 2600 até 64 KB, senão Mega
/// Drive (o CRC nos DATs dos três ainda decide, no <see cref="Identificador"/>); o disco é Sega CD com
/// <c>SEGADISCSYSTEM</c> no setor 0 da trilha 1 (<see cref="CabecalhoSegaCd"/>), senão PS1.
/// Nenhum arquivo é aberto com escrita nem extraído para o disco (RN-04).
/// </summary>
public sealed class LeitorRom(CatalogoSistemas catalogo, IndiceIdentificacao? indice = null) : ILeitorRom
{
    /// <summary>
    /// Versão das regras de leitura (guardada no <c>cache_hash</c>): sobe quando o CRC de algum formato muda, e a
    /// varredura relê o que ainda não foi identificado com a versão antiga. 2 = B-017 (Mega Drive <c>.smd</c>,
    /// <c>.md</c> MGD e cabeçalho de 512 bytes convertidos para binário); 3 = T-115 (serial do PS1 dentro do <c>.chd</c>);
    /// 4 = T-175 (v21: <c>.bin</c> de Mega Drive, Atari 2600 ou 5200 pelo conteúdo e pela pasta; disco de PS1 ou Sega CD
    /// pelo setor 0). 5 = normaliza cartuchos de N64 e identifica discos de PSP pelo PARAM.SFO. 6 = sets de arcade.
    /// </summary>
    public const int VersaoComArcade = 6;
    public const int VersaoComChdPs2 = 8;
    public const int Versao = VersaoComChdPs2;

    private readonly ZipArcade? _zipArcade = indice is null ? null : new ZipArcade(indice);

    /// <summary>(v21, §6.3) Até este tamanho, um <c>.bin</c> sem <c>SEGA</c> em 0x100 é de Atari 2600 (o maior do DAT tem 64 KB).</summary>
    public const long TetoBin2600 = 64 * 1024;

    private static readonly byte[] AssinaturaSega = "SEGA"u8.ToArray();

    /// <summary>Formatos de disco: identificados pelo serial, não pelo CRC.</summary>
    public static readonly IReadOnlySet<string> ExtensoesDisco = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".cue", ".m3u", ".chd", ".iso", ".cso" };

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
                ".iso" => LerIso(caminho),
                ".cso" => Aceita(SistemaId.Psp, extensao)
                    ? LeitorDiscoPsp.Ler(caminho, comprimido: true)
                    : ImpressaoRom.NaoEJogo,
                _ => LerCartucho(caminho, extensao, ct),
            };
        }
        catch (InvalidDataException)
        {
            return ImpressaoRom.NaoEJogo;
        }
    }

    /// <summary>Verifica a base escolhida ao mover um jogo entre Arcade e MAME.</summary>
    public bool ConfereSetArcade(string caminho, SistemaId sistema, CancellationToken ct)
    {
        try
        {
            using var fluxo = Abrir(caminho);
            using var zip = new ZipArchive(fluxo, ZipArchiveMode.Read);
            return _zipArcade?.Classificar(caminho, zip, sistema == SistemaId.Arcade, sistema == SistemaId.Mame, ct)?.Serial is not null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>
    /// (v27, T-215, §4.9) O ZIP do set pai que falta ao lado de um clone de romset <i>split</i> (<c>dino.zip</c> para o
    /// <c>dinoj.zip</c>), ou nulo. Falta de arquivo, não ROM ruim: o <c>jogo.abrir</c> devolve <c>BIOS_AUSENTE</c> com
    /// esse arquivo, e não <c>JOGO_RECUSADO</c> (que marcaria o jogo como "Não funciona").
    /// </summary>
    public string? PaiArcadeFaltando(string caminho, SistemaId sistema, CancellationToken ct)
    {
        if (_zipArcade is null || sistema is not (SistemaId.Arcade or SistemaId.Mame))
        {
            return null;
        }
        try
        {
            using var fluxo = Abrir(caminho);
            using var zip = new ZipArchive(fluxo, ZipArchiveMode.Read);
            return _zipArcade.PaiFaltando(caminho, zip, sistema == SistemaId.Mame ? BaseArcade.Mame : BaseArcade.Fbneo, ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null; // ilegível: o fluxo de sempre (ROM_ILEGIVEL ou o núcleo) decide
        }
    }

    /// <summary>
    /// (v21, §6.3) O sistema de uma extensão ambígua quando o conteúdo não decide: o <c>.bin</c> é Mega Drive e o disco
    /// (<c>.cue</c>, <c>.chd</c>, <c>.m3u</c>) é PS1, como antes dos sistemas novos. Só vale se o sistema aceita a extensão.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, SistemaId> PadraoAmbiguo = new Dictionary<string, SistemaId>(StringComparer.Ordinal)
    {
        [".bin"] = SistemaId.Md,
        [".cue"] = SistemaId.Ps1,
        [".chd"] = SistemaId.Ps1,
        [".m3u"] = SistemaId.Ps1,
    };

    /// <summary>
    /// O sistema da extensão, se só um sistema a aceita; numa ambígua do <see cref="PadraoAmbiguo"/>, o padrão dela (o
    /// <c>.zip</c> é resolvido pelo conteúdo).
    /// </summary>
    public SistemaId? SistemaDe(string extensao)
    {
        var ext = extensao.ToLowerInvariant();
        return catalogo.PorExtensao(ext) switch
        {
            [var unico] => unico.Id,
            var varios when PadraoAmbiguo.TryGetValue(ext, out var padrao) && varios.Any(s => s.Id == padrao) => padrao,
            _ => null,
        };
    }

    private ImpressaoRom LerIso(string caminho)
    {
        if (Aceita(SistemaId.Ps2, ".iso"))
        {
            using var fluxo = Abrir(caminho);
            if (LeitorIsoPs1.LerSerial(fluxo, "MODE1/2048", 0, "BOOT2") is { } serial)
            {
                return new ImpressaoRom(SistemaId.Ps2, null, fluxo.Length, serial);
            }
        }

        return Aceita(SistemaId.Psp, ".iso")
            ? LeitorDiscoPsp.Ler(caminho, comprimido: false)
            : ImpressaoRom.NaoEJogo;
    }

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
        if (extensao == ".bin")
        {
            sistema = SistemaDoBin(fluxo, fluxo.Length, caminho);
            fluxo.Position = 0;
        }
        var (crc, tamanho) = Crc32Rom.Calcular(fluxo, sistema, fluxo.Length, ct);
        return new ImpressaoRom(sistema, crc, tamanho, null);
    }

    private ImpressaoRom LerZip(string caminho, CancellationToken ct)
    {
        using var fluxo = Abrir(caminho);
        using var zip = new ZipArchive(fluxo, ZipArchiveMode.Read);
        var arcade = Aceita(SistemaId.Arcade, ".zip");
        var mame = Aceita(SistemaId.Mame, ".zip");
        if ((arcade || mame) && _zipArcade?.Classificar(caminho, zip, arcade, mame, ct) is { } set)
        {
            return set;
        }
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
        if (Path.GetExtension(entrada.Name).Equals(".bin", StringComparison.OrdinalIgnoreCase))
        {
            using var inicio = entrada.Open();
            sistema = SistemaDoBin(inicio, entrada.Length, caminho);
        }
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
            case SistemaId.N64:
                return true;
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
        if (folha.Dados is not { } faixa || !File.Exists(faixa.Arquivo))
        {
            return new ImpressaoRom(sistema, null, tamanho, null);
        }
        if (Aceita(SistemaId.Segacd, ".cue") && CabecalhoSegaCd.Ler(faixa, out var serialSegaCd))
        {
            return new ImpressaoRom(SistemaId.Segacd, null, tamanho, serialSegaCd);
        }
        return new ImpressaoRom(sistema, null, tamanho, LeitorIsoPs1.LerSerial(faixa));
    }

    /// <summary>
    /// (T-115) O serial vem do <c>SYSTEM.CNF</c> da trilha 1 dentro do CHD; o tamanho continua o do arquivo (é ele que
    /// entra na chave de quem segue sem serial, §4.2). CHD que o leitor não entende segue jogo, sem serial.
    /// </summary>
    private ImpressaoRom LerChd(string caminho)
    {
        if (SistemaDe(".chd") is not { } sistema)
        {
            return ImpressaoRom.NaoEJogo;
        }
        var tamanho = new FileInfo(caminho).Length;
        // (v21, T-175) O setor 0 da trilha 1 decide entre Sega CD e PS1, como no .cue.
        if (Aceita(SistemaId.Segacd, ".chd") && LeitorChd.LerSegaCd(caminho) is { } segaCd)
        {
            return new ImpressaoRom(SistemaId.Segacd, null, tamanho, segaCd.Serial);
        }
        var (ps2, serial) = LeitorChd.LerPlayStation(caminho, Aceita(SistemaId.Ps2, ".chd"));
        return new ImpressaoRom(ps2 ? SistemaId.Ps2 : sistema, null, tamanho, serial);
    }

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
        // (v21, T-175) O sistema é o do primeiro disco (Sega CD ou PS1); disco ilegível fica no padrão do .m3u.
        return disco with { Sistema = disco.Sistema ?? sistema };
    }

    /// <summary>O catálogo tem o sistema com a extensão (sem o Sega CD no catálogo, o disco segue PS1).</summary>
    private bool Aceita(SistemaId sistema, string extensao) => catalogo.Sistema(sistema)?.Extensoes.Contains(extensao) == true;

    /// <summary>
    /// (v21, §6.3) O sistema de um <c>.bin</c> de cartucho pelo conteúdo e pela pasta: <c>SEGA</c> em 0x100 → Mega
    /// Drive; pasta-mãe com "2600" ou "5200" → Atari; até 64 KB → 2600; o resto → Mega Drive. Só entre os sistemas do
    /// catálogo que aceitam <c>.bin</c>. O CRC nos DATs dos três ainda pode trocar o sistema (<see cref="Identificador"/>).
    /// </summary>
    /// <param name="conteudo">No começo do arquivo (lê só os primeiros 0x104 bytes).</param>
    /// <param name="caminho">O arquivo no disco (o <c>.bin</c> ou o <c>.zip</c> que o contém): a pasta dele conta.</param>
    public SistemaId SistemaDoBin(Stream conteudo, long tamanho, string caminho)
    {
        var aceitos = catalogo.PorExtensao(".bin").Select(s => s.Id).ToHashSet();
        SistemaId Se(SistemaId sistema) => aceitos.Contains(sistema) ? sistema : PadraoAmbiguo[".bin"];
        Span<byte> inicio = stackalloc byte[0x104];
        if (conteudo.ReadAtLeast(inicio, inicio.Length, throwOnEndOfStream: false) == inicio.Length
            && inicio[0x100..].SequenceEqual(AssinaturaSega))
        {
            return SistemaId.Md;
        }
        var pasta = Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(caminho))) ?? "";
        var tem2600 = pasta.Contains("2600", StringComparison.Ordinal);
        var tem5200 = pasta.Contains("5200", StringComparison.Ordinal);
        if (tem2600 != tem5200)
        {
            return Se(tem2600 ? SistemaId.A2600 : SistemaId.A5200);
        }
        return tamanho is > 0 and <= TetoBin2600 ? Se(SistemaId.A2600) : SistemaId.Md;
    }

    private static bool ETrilhaDeCd(FileStream fluxo)
    {
        Span<byte> inicio = stackalloc byte[12];
        return fluxo.ReadAtLeast(inicio, 12, throwOnEndOfStream: false) == 12 && inicio.SequenceEqual(SincronismoCd);
    }

    private static FileStream Abrir(string caminho) =>
        new(caminho, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.SequentialScan);
}

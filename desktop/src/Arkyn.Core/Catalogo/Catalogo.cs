// SPDX-License-Identifier: MIT
using System.Text.Json.Serialization;
using Arkyn.Core.Contrato.Ponte;

namespace Arkyn.Core.Catalogo;

// Forma do sistemas.json (tecnico.md §6.3). Lido com as mesmas opções estritas da ponte (JsonPonte):
// camelCase, campo desconhecido = erro, parâmetro sem padrão = obrigatório. Sistemas, núcleos, BIOS e
// recursos são dado de fábrica: não vão para o banco (§4.3), mudam numa release do app.

/// <summary>Catálogo dos sistemas suportados, embutido no Core.</summary>
/// <param name="ExtensoesAmbiguas">Extensão que aparece em mais de um sistema → como a varredura decide
/// (<c>conteudo</c>: pela extensão do arquivo de dentro do zip). Extensão repetida fora deste mapa é erro.</param>
public sealed record CatalogoSistemas(
    int Versao,
    IReadOnlyDictionary<string, string> ExtensoesAmbiguas,
    IReadOnlyList<SistemaCatalogo> Sistemas)
{
    public static CatalogoSistemas Vazio { get; } = new(VersaoAtual, new Dictionary<string, string>(), []);

    public const int VersaoAtual = 1;

    /// <summary>O sistema pelo id, ou null se o catálogo não o tem (catálogo inválido em produção).</summary>
    public SistemaCatalogo? Sistema(SistemaId id) => Sistemas.FirstOrDefault(s => s.Id == id);

    /// <summary>Sistemas que aceitam a extensão (com ponto, qualquer caixa). Mais de um = extensão ambígua.</summary>
    public IReadOnlyList<SistemaCatalogo> PorExtensao(string extensao)
    {
        var ext = extensao.ToLowerInvariant();
        return [.. Sistemas.Where(s => s.Extensoes.Contains(ext))];
    }
}

/// <summary>Grupo da RN-01: <c>Retro</c> tem save states, rewind e 1x–12x completos; <c>Moderno</c>
/// (PS2/GC/Wii, Onda 3) tem save states e aceleração até o limite do hardware, sem rewind.</summary>
[JsonConverter(typeof(EnumCamel<GrupoSistema>))]
public enum GrupoSistema { Retro, Moderno }

/// <param name="Cor">Nome do token do design (<c>sis-snes</c>), o mesmo que a ponte manda em <c>Sistema.cor</c>.</param>
/// <param name="Extensoes">Minúsculas, com ponto.</param>
/// <param name="Rewind">Obrigatório quando <c>Recursos.Rewind</c>; ausente quando não há rewind.</param>
/// <param name="Dats">Nomes dos DATs do libretro-database que alimentam o índice de identificação (T-016).</param>
/// <param name="Entrada">(v20, contrato v10, T-159) O controle que o sistema emula (§6.3): sem analógico, o Runner faz do
/// analógico esquerdo um direcional.</param>
/// <param name="Imagem">(v24, contrato v12) O padrão dos ajustes de imagem e o filtro sugerido (§7.1 "v12"), obrigatório
/// em todo sistema; vai como está no <c>Sistema.imagem</c> da ponte.</param>
public sealed record SistemaCatalogo(
    SistemaId Id,
    string Nome,
    string Sigla,
    string Cor,
    GrupoSistema Grupo,
    IReadOnlyList<string> Extensoes,
    NucleoCatalogo Nucleo,
    IReadOnlyList<BiosCatalogo> Bios,
    Recursos Recursos,
    int ScreenscraperId,
    string ThumbnailsNome,
    IReadOnlyList<string> Dats,
    EntradaCatalogo Entrada,
    ImagemSistema Imagem,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RewindCatalogo? Rewind = null)
{
    public bool ExigeBios => Bios.Any(b => b.Obrigatoria);

    /// <summary>
    /// (v21, T-176) As BIOS que um jogo da <paramref name="regiaoJogo"/> (a região do DAT, <c>jogo.regiao</c>) precisa para
    /// abrir: as obrigatórias sem <c>regiao</c> e, entre as com <c>regiao</c>, só a da região do jogo
    /// (<see cref="BiosCatalogo.RegiaoDoJogo"/>), obrigatória ou não no catálogo. Sistema sem BIOS por região = as obrigatórias.
    /// </summary>
    public IEnumerable<BiosCatalogo> BiosExigidas(string? regiaoJogo)
    {
        var regiao = BiosCatalogo.RegiaoDoJogo(regiaoJogo);
        return Bios.Where(b => b.Regiao is null ? b.Obrigatoria : b.Regiao == regiao);
    }
}

/// <param name="Versao">Texto de <c>retro_get_system_info().library_version</c>; vai para o <c>slot.json</c>.</param>
/// <param name="Url">Caminho relativo à base da VPS (<c>config.vpsUrl</c> / <c>ARKYN_VPS_URL</c>), ex.: <c>nucleos/snes9x-1.63-204ea1c-8ba1320f.zip</c>.</param>
/// <param name="Fonte">v8 (T-106): URL HTTPS do código-fonte exato do build fixado (árvore do commit upstream, ex.:
/// <c>https://github.com/libretro/snes9x/tree/&lt;commit&gt;</c>), gravada pela Arkyn.Nucleos a partir do <c>nucleos.json</c>.
/// Atende a GPL na redistribuição pelo espelho; sai no "Sobre" (<c>Sistema.nucleo.fonte</c>) e em <c>site/licencas.html</c>.</param>
/// <param name="Sha256">SHA-256 do zip publicado, em hexadecimal minúsculo.</param>
/// <param name="Provisorio">true enquanto o hash não é o do zip gerado pela Arkyn.Nucleos (era o caso até a T-078); o teste do catálogo exige false.</param>
public sealed record NucleoCatalogo(
    string Id,
    string Nome,
    string Versao,
    string Licenca,
    string Fonte,
    string Arquivo,
    string Url,
    string Sha256,
    IReadOnlyDictionary<string, string> Opcoes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Provisorio = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<SalvoNucleo>? Salvos = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? ArquivosSistema = null);

/// <summary>
/// (v21, §6.3, ADR-025) Um arquivo de save que o próprio núcleo grava no diretório de save, fora do SAVE_RAM (no Sega CD,
/// a RAM de backup do CD num <c>.brm</c>). O Runner entrega ao núcleo um diretório da sessão e guarda o arquivo com o
/// <see cref="Nome"/> estável na pasta do jogo, que entra no grupo do SRAM no backup e no sync (§4.8).
/// </summary>
/// <param name="Padrao">O que o núcleo grava, com um só <c>*</c> no lugar do nome da ROM (<c>*.brm</c>).</param>
/// <param name="Nome">O nome estável na pasta do jogo (<c>bram.brm</c>), independente do nome do arquivo da ROM.</param>
public sealed record SalvoNucleo(string Padrao, string Nome);

/// <param name="Md5">MD5 aceitos (hexadecimal minúsculo); a BIOS só conta como presente se bater com um deles (RN-06).</param>
/// <param name="Regiao">(v21) <c>U</c>, <c>E</c> ou <c>J</c>: a BIOS vale para os jogos dessa região (pela região do DAT;
/// Europe/Australia → E, Japan/Asia → J, o resto → U). Ausente = vale para todos.</param>
/// <param name="OpcaoSemArquivo">(v21) Opções do núcleo que o Shell põe no pedido quando esta BIOS <b>não</b> está
/// presente (no 5200, <c>a5200_bios = internal</c>). Só em BIOS opcional.</param>
public sealed record BiosCatalogo(
    string Arquivo,
    IReadOnlyList<string> Md5,
    bool Obrigatoria,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Regiao = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? OpcaoSemArquivo = null)
{
    /// <summary>As regiões de BIOS que o catálogo conhece (§6.3 v21).</summary>
    public static readonly IReadOnlyList<string> Regioes = ["U", "E", "J"];

    private static readonly string[] Americas = ["usa", "world", "brazil", "canada"];
    private static readonly string[] Europa = ["europe", "australia", "france", "germany", "spain", "italy", "uk", "netherlands", "sweden", "scandinavia"];
    private static readonly string[] Asia = ["japan", "asia", "korea", "taiwan", "hong kong", "china"];

    /// <summary>
    /// (v21, §6.3) A região da BIOS para a região do DAT (<c>USA</c>, <c>Europe</c>, <c>Japan, Korea</c>, <c>USA / Europe</c>):
    /// <c>E</c> para Europe/Australia, <c>J</c> para Japan/Asia e <c>U</c> no resto (sem região também). Com mais de uma,
    /// a americana vence a europeia, que vence a japonesa (um disco <c>USA, Europe</c> pede a <c>U</c>).
    /// </summary>
    public static string RegiaoDoJogo(string? regiaoDat)
    {
        if (string.IsNullOrWhiteSpace(regiaoDat))
        {
            return "U";
        }
        var partes = regiaoDat.Split([',', '/', '+', '&'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.ToLowerInvariant()).ToList();
        return partes.Any(Americas.Contains) ? "U"
            : partes.Any(Europa.Contains) ? "E"
            : partes.Any(Asia.Contains) ? "J"
            : "U";
    }
}

/// <summary>(v20, contrato v10, T-159; DU-37a) O controle emulado na porta 1 (§6.3).</summary>
/// <param name="Analogico">O controle emulado tem analógico: falso nos cartuchos (o Runner faz do analógico esquerdo um
/// direcional, §6.4); verdadeiro no PS1, que emula o DualShock. Obrigatório em todo sistema.</param>
/// <param name="Dispositivo">Nome do tipo de controle que o Runner pede ao núcleo (procurado, sem caixa, nas descrições do
/// <c>SET_CONTROLLER_INFO</c>); no PS1, <c>"dualshock"</c>. Ausente = o padrão do núcleo.</param>
public sealed record EntradaCatalogo(
    bool Analogico,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Dispositivo = null);

/// <param name="IntervaloQuadros">Captura do anel a cada N quadros (T-006: 1 nos 8/16 bits e no GBA, 2 no PS1).</param>
public sealed record RewindCatalogo(int IntervaloQuadros);

// SPDX-License-Identifier: GPL-2.0-or-later
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Arkyn.Core.Catalogo;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Core.Identificacao;
using Arkyn.Dats;

// Arkyn.Dats — gera o identificacao.db embutido no Core a partir dos DATs do libretro-database.
// Uso (em desktop/): dotnet run --project ferramentas/Arkyn.Dats [-- --saida <arquivo>] [--aceitar-hashes]
//   --saida            onde gravar (padrão: src/Arkyn.Core/Identificacao/identificacao.db)
//   --aceitar-hashes   depois de trocar o commit em dats.json: grava no manifesto os SHA-256 baixados
// Os DATs baixados ficam em ferramentas/Arkyn.Dats/saida/dats/<commit>/ (fora do Git) e são reaproveitados.

var desktop = AcharDesktop();
var pastaFerramenta = Path.Combine(desktop, "ferramentas", "Arkyn.Dats");
var caminhoManifesto = Path.Combine(pastaFerramenta, "dats.json");
var embutido = Path.Combine(desktop, "src", "Arkyn.Core", "Identificacao", "identificacao.db");
var saida = Argumento("--saida") ?? embutido;
var aceitarHashes = args.Contains("--aceitar-hashes");
var fbneo = Argumento("--fbneo-dat");
var mame = Argumento("--mame-listxml");

var manifesto = JsonSerializer.Deserialize<Manifesto>(File.ReadAllText(caminhoManifesto), JsonPonte.Opcoes)
    ?? throw new InvalidDataException("dats.json vazio.");
if (manifesto.Commit.Length != 40 || !manifesto.Commit.All(Uri.IsHexDigit))
{
    throw new InvalidDataException("dats.json: o commit precisa ser o SHA completo (40 dígitos), nunca um branch.");
}

// O catálogo diz a que sistema pertence cada DAT; todo DAT do catálogo precisa estar no manifesto e vice-versa.
var catalogo = LeitorCatalogo.Embutido;
if (!catalogo.Valido)
{
    throw new InvalidDataException("sistemas.json inválido:\n" + string.Join("\n", catalogo.Problemas));
}
if (saida.Equals(embutido, StringComparison.OrdinalIgnoreCase) && catalogo.Catalogo.Sistema(SistemaId.Arcade) is not null)
{
    ConferirArcade(fbneo, "--fbneo-dat", "e0e3438ddb50ebc4bd665474545ba00dacc3ee6fac842e8ce4c44e9f27d9ddf7");
    ConferirArcade(mame, "--mame-listxml", "340f4e9362ec1b5f208de43a6330dd3551dfa63b3d67bf198e540380b03fbeeb");
}
var sistemaDoDat = catalogo.Catalogo.Sistemas.SelectMany(s => s.Dats.Select(d => (d, s.Id))).ToDictionary(x => x.d, x => x.Id);
var faltando = sistemaDoDat.Keys.Except(manifesto.Dats.Select(d => d.Nome)).ToList();
var sobrando = manifesto.Dats.Select(d => d.Nome).Except(sistemaDoDat.Keys).ToList();
if (faltando.Count > 0 || sobrando.Count > 0)
{
    throw new InvalidDataException($"dats.json e sistemas.json divergem. Faltam: [{string.Join(", ", faltando)}]; sobram: [{string.Join(", ", sobrando)}].");
}

var cache = Path.Combine(pastaFerramenta, "saida", "dats", manifesto.Commit);
Directory.CreateDirectory(cache);
using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
http.DefaultRequestHeaders.UserAgent.ParseAdd("Arkyn.Dats/1");

var lidos = new List<DatLido>();
var hashesNovos = new Dictionary<string, string>(StringComparer.Ordinal); // caminho no repositório → SHA-256
foreach (var dat in manifesto.Dats)
{
    var local = await BaixarAsync(dat.Caminho, dat.Sha256, Path.Combine(cache, dat.Nome + ".dat"));
    using var leitor = new StreamReader(local);
    var jogos = LeitorDat.Ler(leitor).ToList();
    var indice = dat.Indice switch { "crc" => TipoIndice.Crc, "serial" => TipoIndice.Serial, _ => throw new InvalidDataException($"{dat.Nome}: indice \"{dat.Indice}\" desconhecido (crc ou serial).") };
    // (T-110) Gênero, ano, desenvolvedora e jogadores: metadat/<campo>/<sistema>.dat nos cartuchos, pelo CRC32;
    // metadat/Sony - PlayStation.dat no PS1, pelo serial (tecnico.md §4.7).
    var metadados = new List<MetadadoDat>();
    foreach (var meta in dat.Metadados ?? [])
    {
        var arquivo = await BaixarAsync(meta.Caminho, meta.Sha256, Path.Combine(cache, meta.Caminho.Replace('/', Path.DirectorySeparatorChar)));
        using var leitorMeta = new StreamReader(arquivo);
        metadados.AddRange(LeitorDat.LerMetadados(leitorMeta));
    }
    var lido = new DatLido(dat.Nome, sistemaDoDat[dat.Nome], indice, (dat.IgnorarExtensoes ?? []).ToHashSet(), jogos, metadados);
    lidos.Add(lido);
    Console.WriteLine($"{dat.Nome}: {jogos.Count} jogos ({sistemaDoDat[dat.Nome].ToString().ToLowerInvariant()}, índice {dat.Indice}), {metadados.Count} entradas de metadat");
}

// Ordem do catálogo, para o arquivo sair igual em qualquer máquina.
var ordem = catalogo.Catalogo.Sistemas.SelectMany(s => s.Dats).ToList();
lidos.Sort((a, b) => ordem.IndexOf(a.Base).CompareTo(ordem.IndexOf(b.Base)));

var temporario = saida + ".tmp";
var arcade = fbneo is null && mame is null ? null : LerArcade(fbneo, BaseArcade.Fbneo).Concat(LerArcade(mame, BaseArcade.Mame));
GeradorIndice.Gerar(temporario, manifesto.Repositorio, manifesto.Commit, lidos, arcade);
File.Move(temporario, saida, overwrite: true);

if (aceitarHashes)
{
    var json = JsonNode.Parse(File.ReadAllText(caminhoManifesto))!;
    foreach (var d in json["dats"]!.AsArray())
    {
        d!["sha256"] = hashesNovos[d["caminho"]!.GetValue<string>()];
        foreach (var m in d["metadados"]?.AsArray() ?? [])
        {
            m!["sha256"] = hashesNovos[m["caminho"]!.GetValue<string>()];
        }
    }
    File.WriteAllText(caminhoManifesto, json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
    Console.WriteLine("dats.json atualizado com os SHA-256 do commit novo.");
}

// Confere o que acabou de gerar com o mesmo leitor do app.
var gerado = File.ReadAllBytes(saida);
using (var indice = IndiceIdentificacao.DeBytes(gerado))
{
    Console.WriteLine($"identificacao.db: {gerado.Length / 1024} KB ({gerado.Length} bytes), commit {indice.Commit[..7]}, SHA-256 {Convert.ToHexStringLower(SHA256.HashData(gerado))}");
    // T-110 (§4.7, regra 4): os rótulos que o mapa de gêneros não conhece, com a contagem. Com 20 ou mais, o teste reprova.
    var desconhecidos = indice.RotulosDesconhecidos();
    Console.WriteLine(desconhecidos.Count == 0
        ? "gêneros: todos os rótulos dos metadat estão no mapa."
        : "gêneros fora do mapa (rótulo: entradas): " + string.Join("; ", desconhecidos.OrderByDescending(d => d.Value).ThenBy(d => d.Key, StringComparer.Ordinal).Select(d => $"{d.Key}: {d.Value}")));
}
Console.WriteLine($"gravado em {saida}");
return 0;

static IEnumerable<SetArcade> LerArcade(string? caminho, BaseArcade baseArcade)
{
    if (caminho is null)
    {
        yield break;
    }
    using var fonte = File.OpenRead(caminho);
    foreach (var set in LeitorArcade.Ler(fonte, baseArcade))
    {
        yield return set;
    }
}

static void ConferirArcade(string? caminho, string argumento, string sha256Esperado)
{
    if (caminho is null)
    {
        throw new ArgumentException($"Falta {argumento} para regenerar o índice embutido. Veja o README da Arkyn.Dats.");
    }
    using var fonte = File.OpenRead(caminho);
    if (Convert.ToHexStringLower(SHA256.HashData(fonte)) != sha256Esperado)
    {
        throw new InvalidDataException($"O SHA-256 do arquivo de {argumento} difere da revisão fixada no README da Arkyn.Dats.");
    }
}

// Baixa do commit fixado (uma vez: o cache é por commit) e confere o SHA-256 do manifesto.
async Task<string> BaixarAsync(string caminho, string sha256, string local)
{
    if (!File.Exists(local))
    {
        Directory.CreateDirectory(Path.GetDirectoryName(local)!);
        var url = $"https://raw.githubusercontent.com/{manifesto.Repositorio}/{manifesto.Commit}/{Uri.EscapeDataString(caminho).Replace("%2F", "/", StringComparison.Ordinal)}";
        Console.WriteLine($"baixando {url}");
        var bytes = await http.GetByteArrayAsync(url);
        await File.WriteAllBytesAsync(local + ".tmp", bytes);
        File.Move(local + ".tmp", local, overwrite: true);
    }
    var sha = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(local)));
    hashesNovos[caminho] = sha;
    if (sha != sha256 && !aceitarHashes)
    {
        File.Delete(local);
        throw new InvalidDataException($"{caminho}: SHA-256 {sha} diferente do manifesto ({sha256}). Commit trocado? Rode com --aceitar-hashes.");
    }
    return local;
}

string? Argumento(string nome)
{
    var i = Array.IndexOf(args, nome);
    return i >= 0 && i + 1 < args.Length ? Path.GetFullPath(args[i + 1]) : null;
}

static string AcharDesktop()
{
    foreach (var inicio in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
    {
        for (var d = new DirectoryInfo(inicio); d is not null; d = d.Parent)
        {
            if (File.Exists(Path.Combine(d.FullName, "Arkyn.slnx")))
            {
                return d.FullName;
            }
        }
    }
    throw new DirectoryNotFoundException("Rode a partir de desktop/ (onde fica o Arkyn.slnx).");
}

namespace Arkyn.Dats
{
    /// <summary>dats.json: o commit fixado do libretro-database e o SHA-256 de cada DAT.</summary>
    internal sealed record Manifesto(string Repositorio, string Commit, IReadOnlyList<DatManifesto> Dats);

    /// <param name="Indice"><c>crc</c> (No-Intro: crc32+tamanho) ou <c>serial</c> (Redump PS1).</param>
    /// <param name="IgnorarExtensoes">Roms puladas (NES: o <c>.nes</c> com cabeçalho; fica o <c>.unh</c>, sem cabeçalho).</param>
    /// <param name="Metadados">(T-110) Os <c>metadat</c> do sistema (gênero, ano, desenvolvedora, jogadores).</param>
    internal sealed record DatManifesto(
        string Nome, string Caminho, string Sha256, string Indice, IReadOnlyList<string>? IgnorarExtensoes = null,
        IReadOnlyList<MetadatManifesto>? Metadados = null);

    /// <summary>Um arquivo de <c>metadat</c> do commit fixado, com o SHA-256 conferido.</summary>
    internal sealed record MetadatManifesto(string Caminho, string Sha256);
}

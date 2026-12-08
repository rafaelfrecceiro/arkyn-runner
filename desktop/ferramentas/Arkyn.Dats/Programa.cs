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
var saida = Argumento("--saida") ?? Path.Combine(desktop, "src", "Arkyn.Core", "Identificacao", "identificacao.db");
var aceitarHashes = args.Contains("--aceitar-hashes");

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
var hashesNovos = new Dictionary<string, string>();
foreach (var dat in manifesto.Dats)
{
    var local = Path.Combine(cache, dat.Nome + ".dat");
    if (!File.Exists(local))
    {
        var url = $"https://raw.githubusercontent.com/{manifesto.Repositorio}/{manifesto.Commit}/{Uri.EscapeDataString(dat.Caminho).Replace("%2F", "/", StringComparison.Ordinal)}";
        Console.WriteLine($"baixando {url}");
        var bytes = await http.GetByteArrayAsync(url);
        await File.WriteAllBytesAsync(local + ".tmp", bytes);
        File.Move(local + ".tmp", local, overwrite: true);
    }
    var sha = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(local)));
    hashesNovos[dat.Nome] = sha;
    if (sha != dat.Sha256 && !aceitarHashes)
    {
        File.Delete(local);
        throw new InvalidDataException($"{dat.Nome}: SHA-256 {sha} diferente do manifesto ({dat.Sha256}). Commit trocado? Rode com --aceitar-hashes.");
    }
    using var leitor = new StreamReader(local);
    var jogos = LeitorDat.Ler(leitor).ToList();
    var indice = dat.Indice switch { "crc" => TipoIndice.Crc, "serial" => TipoIndice.Serial, _ => throw new InvalidDataException($"{dat.Nome}: indice \"{dat.Indice}\" desconhecido (crc ou serial).") };
    lidos.Add(new DatLido(dat.Nome, sistemaDoDat[dat.Nome], indice, (dat.IgnorarExtensoes ?? []).ToHashSet(), jogos));
    Console.WriteLine($"{dat.Nome}: {jogos.Count} jogos ({sistemaDoDat[dat.Nome].ToString().ToLowerInvariant()}, índice {dat.Indice})");
}

// Ordem do catálogo, para o arquivo sair igual em qualquer máquina.
var ordem = catalogo.Catalogo.Sistemas.SelectMany(s => s.Dats).ToList();
lidos.Sort((a, b) => ordem.IndexOf(a.Base).CompareTo(ordem.IndexOf(b.Base)));

var temporario = saida + ".tmp";
GeradorIndice.Gerar(temporario, manifesto.Repositorio, manifesto.Commit, lidos);
File.Move(temporario, saida, overwrite: true);

if (aceitarHashes)
{
    var json = JsonNode.Parse(File.ReadAllText(caminhoManifesto))!;
    foreach (var d in json["dats"]!.AsArray())
    {
        d!["sha256"] = hashesNovos[d["nome"]!.GetValue<string>()];
    }
    File.WriteAllText(caminhoManifesto, json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
    Console.WriteLine("dats.json atualizado com os SHA-256 do commit novo.");
}

// Confere o que acabou de gerar com o mesmo leitor do app.
var gerado = File.ReadAllBytes(saida);
using (var indice = IndiceIdentificacao.DeBytes(gerado))
{
    Console.WriteLine($"identificacao.db: {gerado.Length / 1024} KB, commit {indice.Commit[..7]}, SHA-256 {Convert.ToHexStringLower(SHA256.HashData(gerado))}");
}
Console.WriteLine($"gravado em {saida}");
return 0;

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
    internal sealed record DatManifesto(string Nome, string Caminho, string Sha256, string Indice, IReadOnlyList<string>? IgnorarExtensoes = null);
}

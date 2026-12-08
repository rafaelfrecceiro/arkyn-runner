// SPDX-License-Identifier: GPL-2.0-or-later
using System.Globalization;
using System.Text.RegularExpressions;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Core.Identificacao;
using Microsoft.Data.Sqlite;

namespace Arkyn.Dats;

/// <summary>Um DAT já lido, com o sistema do catálogo a que pertence.</summary>
internal sealed record DatLido(string Base, SistemaId Sistema, TipoIndice Indice, IReadOnlySet<string> IgnorarExtensoes, IReadOnlyList<JogoDat> Jogos);

internal enum TipoIndice { Crc, Serial }

/// <summary>
/// Escreve o <c>identificacao.db</c> (esquema <see cref="IndiceIdentificacao.Esquema"/>). Determinístico: a mesma
/// entrada dá o mesmo arquivo byte a byte (ordem fixa, sem data, VACUUM no fim).
/// </summary>
/// <remarks>
/// Tabelas: <c>meta</c>; <c>base</c> (um DAT); <c>jogo</c> (nome completo do DAT, região, serial);
/// <c>rom</c> (crc32+tamanho → jogo, só nos DATs de cartucho); <c>serial</c> (chave normalizada → jogo, só no PS1);
/// <c>nome</c> (sistema + chave de nome → jogo: primeiro o nome completo, depois o título com a região preferida).
/// </remarks>
internal static partial class GeradorIndice
{
    public static void Gerar(string destino, string repositorio, string commit, IReadOnlyList<DatLido> dats)
    {
        if (File.Exists(destino))
        {
            File.Delete(destino);
        }
        // Pooling desligado: o arquivo precisa ser liberado no fim para a ferramenta movê-lo.
        using var conexao = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = destino, Pooling = false }.ToString());
        conexao.Open();
        Executar(conexao, """
            PRAGMA page_size = 4096;
            PRAGMA journal_mode = OFF;
            CREATE TABLE meta (chave TEXT PRIMARY KEY, valor TEXT NOT NULL) WITHOUT ROWID;
            CREATE TABLE base (id INTEGER PRIMARY KEY, nome TEXT NOT NULL, sistema TEXT NOT NULL);
            CREATE TABLE jogo (id INTEGER PRIMARY KEY, base INTEGER NOT NULL, nome TEXT NOT NULL, regiao TEXT, serial TEXT);
            CREATE TABLE rom (crc32 INTEGER NOT NULL, tamanho INTEGER NOT NULL, jogo INTEGER NOT NULL);
            CREATE TABLE serial (chave TEXT PRIMARY KEY, jogo INTEGER NOT NULL) WITHOUT ROWID;
            CREATE TABLE nome (sistema TEXT NOT NULL, chave TEXT NOT NULL, jogo INTEGER NOT NULL, PRIMARY KEY (sistema, chave)) WITHOUT ROWID;
            """);

        using (var tx = conexao.BeginTransaction())
        {
            var jogos = new Dictionary<(long Base, string Nome, string? Regiao, string? Serial), long>();
            var titulos = new List<(string Sistema, string Chave, int Rank, long Jogo)>();
            var seriais = new Dictionary<string, (int Rank, long Jogo)>(StringComparer.Ordinal);
            var roms = new HashSet<(uint, long, long)>();

            using var insBase = Comando(conexao, tx, "INSERT INTO base (id, nome, sistema) VALUES ($id, $nome, $sistema)", "$id", "$nome", "$sistema");
            using var insJogo = Comando(conexao, tx, "INSERT INTO jogo (id, base, nome, regiao, serial) VALUES ($id, $base, $nome, $regiao, $serial)", "$id", "$base", "$nome", "$regiao", "$serial");
            using var insRom = Comando(conexao, tx, "INSERT INTO rom (crc32, tamanho, jogo) VALUES ($crc, $tamanho, $jogo)", "$crc", "$tamanho", "$jogo");
            using var insNome = Comando(conexao, tx, "INSERT OR IGNORE INTO nome (sistema, chave, jogo) VALUES ($sistema, $chave, $jogo)", "$sistema", "$chave", "$jogo");

            long idBase = 0;
            foreach (var dat in dats)
            {
                idBase++;
                var sistema = dat.Sistema.ToString().ToLowerInvariant();
                Rodar(insBase, idBase, dat.Base, sistema);
                foreach (var j in dat.Jogos)
                {
                    var serialBruto = j.Serial ?? j.Roms.Select(r => r.Serial).FirstOrDefault(s => s is not null);
                    var serial = dat.Indice == TipoIndice.Serial ? serialBruto : null;
                    var chaveJogo = (idBase, j.Nome, j.Regiao, serial);
                    if (!jogos.TryGetValue(chaveJogo, out var idJogo))
                    {
                        idJogo = jogos.Count + 1;
                        jogos.Add(chaveJogo, idJogo);
                        Rodar(insJogo, idJogo, idBase, j.Nome, j.Regiao, serial);
                        // O nome completo do DAT tem prioridade sobre qualquer título (arquivos No-Intro/Redump batem exato).
                        Rodar(insNome, sistema, Normalizacao.ChaveNome(j.Nome), idJogo);
                        titulos.Add((sistema, Normalizacao.ChaveNome(Normalizacao.NomeExibicao(j.Nome)), RankTitulo(j), idJogo));
                    }

                    if (dat.Indice == TipoIndice.Crc)
                    {
                        foreach (var r in j.Roms.Where(r => !dat.IgnorarExtensoes.Contains(Path.GetExtension(r.Nome).ToLowerInvariant())))
                        {
                            if (roms.Add((r.Crc32, r.Tamanho, idJogo)))
                            {
                                Rodar(insRom, (long)r.Crc32, r.Tamanho, idJogo);
                            }
                        }
                    }
                    else if (Normalizacao.ChaveSerial(serialBruto) is { } chaveSerial)
                    {
                        // Serial "puro" (SLUS-00594) ganha das variantes do DAT (SLUS-00594-0, SLUS-01297GH).
                        var rank = SerialPuro().IsMatch(serialBruto!) ? 0 : 1;
                        if (!seriais.TryGetValue(chaveSerial, out var atual) || rank < atual.Rank)
                        {
                            seriais[chaveSerial] = (rank, idJogo);
                        }
                    }
                }
            }

            foreach (var t in titulos.Where(t => t.Chave.Length > 0).OrderBy(t => t.Rank).ThenBy(t => t.Jogo))
            {
                Rodar(insNome, t.Sistema, t.Chave, t.Jogo);
            }
            using var insSerial = Comando(conexao, tx, "INSERT INTO serial (chave, jogo) VALUES ($chave, $jogo)", "$chave", "$jogo");
            foreach (var (chave, (_, jogo)) in seriais.OrderBy(s => s.Key, StringComparer.Ordinal))
            {
                Rodar(insSerial, chave, jogo);
            }

            using var insMeta = Comando(conexao, tx, "INSERT INTO meta (chave, valor) VALUES ($chave, $valor)", "$chave", "$valor");
            Rodar(insMeta, "esquema", IndiceIdentificacao.Esquema.ToString(CultureInfo.InvariantCulture));
            Rodar(insMeta, "repositorio", repositorio);
            Rodar(insMeta, "commit", commit);
            tx.Commit();
        }

        Executar(conexao, "CREATE INDEX ix_rom_crc ON rom (crc32, tamanho); VACUUM;");
    }

    /// <summary>Qual jogo fica com o título curto (arquivo "Super Mario World.sfc"): sem marcas extras primeiro
    /// (Beta, Proto, Rev...), depois World, USA, Europe, Brazil e o resto.</summary>
    private static int RankTitulo(JogoDat j)
    {
        var grupos = j.Nome.Count(c => c is '(' or '[');
        var regiao = j.Regiao ?? "";
        var r = regiao.Contains("World", StringComparison.Ordinal) ? 0
            : regiao.Contains("USA", StringComparison.Ordinal) ? 1
            : regiao.Contains("Europe", StringComparison.Ordinal) ? 2
            : regiao.Contains("Brazil", StringComparison.Ordinal) ? 3
            : 4;
        return (grupos > 1 ? 10 : 0) + r;
    }

    private static void Executar(SqliteConnection conexao, string sql)
    {
        using var cmd = conexao.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static SqliteCommand Comando(SqliteConnection conexao, SqliteTransaction tx, string sql, params string[] parametros)
    {
        var cmd = conexao.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var p in parametros)
        {
            cmd.Parameters.Add(new SqliteParameter { ParameterName = p });
        }
        cmd.Prepare();
        return cmd;
    }

    private static void Rodar(SqliteCommand cmd, params object?[] valores)
    {
        for (var i = 0; i < valores.Length; i++)
        {
            cmd.Parameters[i].Value = valores[i] ?? DBNull.Value;
        }
        cmd.ExecuteNonQuery();
    }

    [GeneratedRegex(@"^[A-Z]+-\d+$")]
    private static partial Regex SerialPuro();
}

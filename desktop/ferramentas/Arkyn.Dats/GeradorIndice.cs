// SPDX-License-Identifier: GPL-2.0-or-later
using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Core.Identificacao;
using Microsoft.Data.Sqlite;

namespace Arkyn.Dats;

/// <summary>Um DAT já lido, com o sistema do catálogo a que pertence.</summary>
/// <param name="Metadados">(T-110) As entradas dos <c>metadat</c> do mesmo sistema (gênero, ano, desenvolvedora,
/// jogadores), juntadas ao jogo pelo CRC32 de uma rom (cartucho) ou pelo serial (PS1).</param>
internal sealed record DatLido(
    string Base, SistemaId Sistema, TipoIndice Indice, IReadOnlySet<string> IgnorarExtensoes, IReadOnlyList<JogoDat> Jogos,
    IReadOnlyList<MetadadoDat>? Metadados = null);

internal enum TipoIndice { Crc, Serial }

/// <summary>
/// Escreve o <c>identificacao.db</c> (esquema <see cref="IndiceIdentificacao.Esquema"/>). Determinístico: a mesma
/// entrada dá o mesmo arquivo byte a byte (ordem fixa, sem data, VACUUM no fim).
/// </summary>
/// <remarks>
/// Tabelas: <c>meta</c>; <c>base</c> (um DAT); <c>jogo</c> (nome completo do DAT, região, serial);
/// <c>rom</c> (crc32+tamanho → jogo, só nos DATs de cartucho); <c>serial</c> (chave normalizada → jogo, só no PS1);
/// <c>nome</c> (sistema + chave de nome → jogo: primeiro o nome completo, depois o título com a região preferida).
/// (T-110, esquema 2) <c>jogo</c> ganha <c>ano</c>, <c>genero</c> (já o nome da lista de <see cref="Generos"/>, nunca o
/// rótulo cru), <c>desenvolvedora</c> (id em <c>desenvolvedora</c>, para não repetir o texto) e <c>jogadores</c>; e o
/// <c>meta.generos_desconhecidos</c> guarda, em JSON, os rótulos (ou partes de rótulo composto) que o mapa não conhece,
/// com quantas entradas dos <c>metadat</c> os usam.
/// </remarks>
internal static partial class GeradorIndice
{
    public static void Gerar(string destino, string repositorio, string commit, IReadOnlyList<DatLido> dats,
        IEnumerable<SetArcade>? arcade = null)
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
            CREATE TABLE desenvolvedora (id INTEGER PRIMARY KEY, nome TEXT NOT NULL);
            CREATE TABLE jogo (id INTEGER PRIMARY KEY, base INTEGER NOT NULL, nome TEXT NOT NULL, regiao TEXT, serial TEXT,
                ano INTEGER, genero TEXT, desenvolvedora INTEGER, jogadores INTEGER);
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
            var metadados = new Dictionary<long, Metadados>();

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
                var fonte = FonteMetadados.De(dat);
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
                    // Várias entradas do DAT podem ser o mesmo jogo (o .nes e o .unh do NES): os metadados se somam.
                    if (fonte.Achar(j, serialBruto) is { } achado)
                    {
                        metadados[idJogo] = metadados.TryGetValue(idJogo, out var antes) ? antes.Completar(achado) : achado;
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
                    else if (IndiceIdentificacao.ChaveSerialIndice(dat.Sistema, serialBruto) is { } chaveSerial) // v21: Sega CD com prefixo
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

            GravarMetadados(conexao, tx, metadados);

            using var insMeta = Comando(conexao, tx, "INSERT INTO meta (chave, valor) VALUES ($chave, $valor)", "$chave", "$valor");
            Rodar(insMeta, "esquema", IndiceIdentificacao.Esquema.ToString(CultureInfo.InvariantCulture));
            Rodar(insMeta, "repositorio", repositorio);
            Rodar(insMeta, "commit", commit);
            Rodar(insMeta, IndiceIdentificacao.MetaGenerosDesconhecidos, JsonSerializer.Serialize(RotulosDesconhecidos(dats)));
            if (arcade is not null)
            {
                GravarArcade(conexao, tx, arcade);
                Rodar(insMeta, "sets_arcade", IndiceIdentificacao.EsquemaArcade);
            }
            tx.Commit();
        }

        Executar(conexao, "CREATE INDEX ix_rom_crc ON rom (crc32, tamanho); VACUUM;");
    }

    private static void GravarArcade(SqliteConnection conexao, SqliteTransaction tx, IEnumerable<SetArcade> sets)
    {
        using var tabela = conexao.CreateCommand();
        tabela.Transaction = tx;
        tabela.CommandText = """
            CREATE TABLE set_arcade (
                base INTEGER NOT NULL, nome TEXT COLLATE NOCASE NOT NULL, descricao TEXT NOT NULL,
                ano TEXT, fabricante TEXT, cloneof TEXT, romof TEXT, rotacao INTEGER, vertical INTEGER,
                salva_estado INTEGER, crcs BLOB NOT NULL, tipo INTEGER NOT NULL, crcs_dispositivo BLOB,
                PRIMARY KEY (base, nome)
            ) WITHOUT ROWID;
            """;
        tabela.ExecuteNonQuery();

        // (B-117, sets_arcade 3) crcs_dispositivo: as ROMs dos device_ref do set; NULL quando não há nenhuma.
        using var inserir = Comando(conexao, tx, """
            INSERT INTO set_arcade
                (base, nome, descricao, ano, fabricante, cloneof, romof, rotacao, vertical, salva_estado, crcs, tipo, crcs_dispositivo)
                VALUES ($base, $nome, $descricao, $ano, $fabricante, $cloneof, $romof, $rotacao, $vertical, $salva, $crcs, $tipo, $dispositivo)
            """, "$base", "$nome", "$descricao", "$ano", "$fabricante", "$cloneof", "$romof", "$rotacao", "$vertical", "$salva", "$crcs", "$tipo", "$dispositivo");
        foreach (var set in sets)
        {
            Rodar(inserir, (int)set.Base, set.Nome, set.Descricao, set.Ano, FabricanteSemContato(set.Fabricante), set.CloneOf, set.RomOf,
                set.Rotacao, set.Vertical, set.SalvaEstado, Bytes(set.Crcs), (int)set.Tipo,
                set.CrcsDispositivo.Count == 0 ? null : Bytes(set.CrcsDispositivo));
        }

        static byte[] Bytes(IReadOnlyList<uint> crcs)
        {
            var bytes = new byte[crcs.Count * sizeof(uint)];
            for (var i = 0; i < crcs.Count; i++)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * sizeof(uint)), crcs[i]);
            }
            return bytes;
        }
    }

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)*\.[A-Za-z]{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex Email();

    private static string? FabricanteSemContato(string? fabricante)
    {
        var nome = fabricante is null ? null : Email().Replace(fabricante, "").Trim();
        return string.IsNullOrEmpty(nome) ? null : nome;
    }

    /// <summary>
    /// (T-110) Os rótulos de gênero que o mapa de <see cref="Generos"/> não conhece, com quantas entradas dos
    /// <c>metadat</c> os usam. Rótulo composto conta por parte ("Fighting / Foo" conta "Foo"); mapear para <c>null</c>
    /// de propósito conta como conhecido.
    /// </summary>
    public static SortedDictionary<string, int> RotulosDesconhecidos(IEnumerable<DatLido> dats)
    {
        var contagem = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var rotulo in dats.SelectMany(d => d.Metadados ?? []).Select(m => m.Genero).OfType<string>())
        {
            var partes = rotulo.Split('/').Select(p => p.Trim()).Where(p => p.Length > 0 && !Generos.Conhecido(p)).Distinct(StringComparer.Ordinal);
            foreach (var parte in partes)
            {
                contagem[parte] = contagem.GetValueOrDefault(parte) + 1;
            }
        }
        return contagem;
    }

    /// <summary>Os metadados de cada jogo, depois de todos os DATs (desenvolvedoras numeradas pela ordem do nome).</summary>
    private static void GravarMetadados(SqliteConnection conexao, SqliteTransaction tx, Dictionary<long, Metadados> metadados)
    {
        var desenvolvedoras = metadados.Values.Select(m => m.Desenvolvedora).OfType<string>().Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal).Select((nome, i) => (Nome: nome, Id: (long)i + 1))
            .ToDictionary(x => x.Nome, x => x.Id, StringComparer.Ordinal);
        using var insDev = Comando(conexao, tx, "INSERT INTO desenvolvedora (id, nome) VALUES ($id, $nome)", "$id", "$nome");
        foreach (var (nome, id) in desenvolvedoras.OrderBy(d => d.Value))
        {
            Rodar(insDev, id, nome);
        }
        using var upd = Comando(conexao, tx,
            "UPDATE jogo SET ano = $ano, genero = $genero, desenvolvedora = $dev, jogadores = $jogadores WHERE id = $id",
            "$ano", "$genero", "$dev", "$jogadores", "$id");
        foreach (var (id, m) in metadados.OrderBy(m => m.Key))
        {
            var genero = Generos.Normalizar(m.Genero);
            if (m.Ano is null && genero is null && m.Desenvolvedora is null && m.Jogadores is null)
            {
                continue;
            }
            Rodar(upd, m.Ano, genero, m.Desenvolvedora is { } d ? desenvolvedoras[d] : null, m.Jogadores, id);
        }
    }

    /// <summary>Os campos de um jogo, juntados de vários arquivos (cada campo fica com o primeiro que apareceu).</summary>
    private sealed record Metadados(string? Genero, int? Ano, string? Desenvolvedora, int? Jogadores)
    {
        public static Metadados De(MetadadoDat m) => new(m.Genero, m.Ano, m.Desenvolvedora, m.Jogadores);

        public Metadados Completar(Metadados outro) =>
            new(Genero ?? outro.Genero, Ano ?? outro.Ano, Desenvolvedora ?? outro.Desenvolvedora, Jogadores ?? outro.Jogadores);
    }

    /// <summary>Os <c>metadat</c> de um DAT, pelo que os junta ao jogo: CRC32 (cartucho) ou chave do serial (PS1).</summary>
    private sealed class FonteMetadados
    {
        private readonly Dictionary<uint, Metadados> _porCrc = [];
        private readonly Dictionary<string, Metadados> _porSerial = new(StringComparer.Ordinal);
        private readonly TipoIndice _indice;

        private FonteMetadados(TipoIndice indice) => _indice = indice;

        public static FonteMetadados De(DatLido dat)
        {
            var fonte = new FonteMetadados(dat.Indice);
            foreach (var m in dat.Metadados ?? [])
            {
                var novo = Metadados.De(m);
                if (dat.Indice == TipoIndice.Crc)
                {
                    foreach (var crc in m.Crcs)
                    {
                        fonte._porCrc[crc] = fonte._porCrc.TryGetValue(crc, out var antes) ? antes.Completar(novo) : novo;
                    }
                }
                else if (Normalizacao.ChaveSerial(m.Serial) is { } chave)
                {
                    fonte._porSerial[chave] = fonte._porSerial.TryGetValue(chave, out var antes) ? antes.Completar(novo) : novo;
                }
            }
            return fonte;
        }

        /// <summary>
        /// Cartucho: o CRC de qualquer rom do jogo (também a do <c>.nes</c> com cabeçalho). Disco: o serial do jogo ou
        /// das roms, em cada forma que o DAT escreve ("SLUS-00001, SLUS-00002" vira dois).
        /// </summary>
        public Metadados? Achar(JogoDat jogo, string? serial)
        {
            Metadados? achado = null;
            if (_indice == TipoIndice.Crc)
            {
                foreach (var rom in jogo.Roms)
                {
                    if (_porCrc.TryGetValue(rom.Crc32, out var m))
                    {
                        achado = achado is null ? m : achado.Completar(m);
                    }
                }
                return achado;
            }
            var seriais = new[] { serial }.Concat(jogo.Roms.Select(r => r.Serial)).OfType<string>()
                .SelectMany(s => s.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            foreach (var s in seriais)
            {
                if (Normalizacao.ChaveSerial(s) is { } chave && _porSerial.TryGetValue(chave, out var m))
                {
                    achado = achado is null ? m : achado.Completar(m);
                }
            }
            return achado;
        }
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

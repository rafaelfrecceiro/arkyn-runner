// SPDX-License-Identifier: MIT
using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Arkyn.Core.Contrato.Ponte;
using Microsoft.Data.Sqlite;
using SQLitePCL;

namespace Arkyn.Core.Identificacao;

/// <summary>Um jogo achado no índice dos DATs.</summary>
/// <param name="Nome">Nome para exibir (DAT sem parênteses), o que vai para <c>jogo.nome</c>.</param>
/// <param name="NomeDat">Nome completo do DAT, com região e versão.</param>
/// <param name="Regiao">Região como o DAT escreve (<c>USA</c>, <c>Japan</c>, <c>USA / Europe</c>), ou null.</param>
/// <param name="Base">DAT de origem (<c>Nintendo - Game Boy Color</c>): é também o nome do repositório do libretro-thumbnails.</param>
/// <param name="Metadados">(T-110) Ano, gênero, desenvolvedora e jogadores dos <c>metadat</c> do libretro-database;
/// nulo quando o <c>metadat</c> não diz nada do jogo.</param>
public sealed record ItemDat(
    SistemaId Sistema, string Nome, string NomeDat, string? Regiao, string? Serial, string Base, MetadadosDat? Metadados = null);

/// <summary>
/// (T-110, tecnico.md §4.7) O que o <c>metadat</c> do libretro-database diz do jogo. <see cref="Genero"/> já vem
/// normalizado (um dos <see cref="Generos.Todos"/>) ou nulo; nunca o rótulo cru da fonte.
/// </summary>
/// <param name="Jogadores">Máximo de jogadores (<c>maxusers</c>/<c>users</c>), ≥ 1.</param>
public sealed record MetadadosDat(int? Ano, string? Genero, string? Desenvolvedora, int? Jogadores)
{
    public static readonly MetadadosDat Vazio = new(null, null, null, null);
}

/// <summary>
/// Índice de identificação offline (ADR-007): <c>crc32+tamanho</c> → jogo nos DATs No-Intro e
/// <c>serial</c> → jogo no DAT Redump do PS1, mais a busca por nome. Gerado pela ferramenta
/// <c>Arkyn.Dats</c> (commit do libretro-database fixado no README dela) e embutido no Core.
/// </summary>
/// <remarks>O banco é carregado inteiro em memória e aberto só para leitura (<c>sqlite3_deserialize</c>), sem arquivo
/// temporário. As consultas são serializadas por um lock: a varredura pode chamar de várias threads.</remarks>
public sealed class IndiceIdentificacao : IDisposable
{
    public const string Recurso = "Arkyn.Core.Identificacao.identificacao.db";

    /// <summary>Versão do esquema; a ferramenta grava em <c>meta.esquema</c>. (T-110) 2: metadados no <c>jogo</c>.</summary>
    public const int Esquema = 2;
    /// <summary>Versão da tabela <c>set_arcade</c> (<c>meta.sets_arcade</c>). (B-117) 3: <c>crcs_dispositivo</c>.</summary>
    public const string EsquemaArcade = "3";

    /// <summary>(T-110) Chave do <c>meta</c> com os rótulos de gênero fora do mapa (JSON: rótulo → entradas).</summary>
    public const string MetaGenerosDesconhecidos = "generos_desconhecidos";

    /// <summary>As colunas que <see cref="Um"/> lê, na ordem.</summary>
    private const string Colunas = """
        b.sistema, j.nome, j.regiao, j.serial, b.nome, j.ano, j.genero, d.nome, j.jogadores FROM jogo j
        JOIN base b ON b.id = j.base LEFT JOIN desenvolvedora d ON d.id = j.desenvolvedora
        """;

    private const int SqliteDeserializeFreeOnClose = 1;
    private const int SqliteDeserializeReadOnly = 4;

    private readonly SqliteConnection _conexao;
    private readonly bool _temArcade;
    private readonly Lock _trava = new();

    private IndiceIdentificacao(SqliteConnection conexao)
    {
        _conexao = conexao;
        Commit = Meta("commit") ?? "";
        var esquema = Meta("esquema");
        if (esquema != Esquema.ToString(CultureInfo.InvariantCulture))
        {
            conexao.Dispose();
            throw new InvalidDataException($"identificacao.db com esquema {esquema ?? "?"}; o Core espera {Esquema}.");
        }
        _temArcade = Meta("sets_arcade") == EsquemaArcade;
    }

    /// <summary>Commit do libretro-database de onde os DATs vieram.</summary>
    public string Commit { get; }

    /// <summary>Abre o índice embutido no Core.</summary>
    public static IndiceIdentificacao AbrirEmbutido()
    {
        using var recurso = typeof(IndiceIdentificacao).Assembly.GetManifestResourceStream(Recurso)
            ?? throw new InvalidOperationException($"Recurso {Recurso} não está embutido no Core.");
        using var memoria = new MemoryStream();
        recurso.CopyTo(memoria);
        return DeBytes(memoria.ToArray());
    }

    /// <summary>Abre um índice a partir dos bytes de um arquivo SQLite (a ferramenta confere o que acabou de gerar).</summary>
    public static IndiceIdentificacao DeBytes(byte[] banco)
    {
        var conexao = new SqliteConnection("Data Source=:memory:");
        conexao.Open();
        // A SQLite passa a ser dona do buffer (FREEONCLOSE), por isso ele vem do alocador dela.
        var buffer = raw.sqlite3_malloc64(banco.Length);
        if (buffer == IntPtr.Zero)
        {
            conexao.Dispose();
            throw new OutOfMemoryException("sqlite3_malloc64 falhou ao carregar o identificacao.db.");
        }
        Marshal.Copy(banco, 0, buffer, banco.Length);
        var rc = raw.sqlite3_deserialize(conexao.Handle, "main", buffer, banco.Length, banco.Length,
            SqliteDeserializeFreeOnClose | SqliteDeserializeReadOnly);
        if (rc != raw.SQLITE_OK)
        {
            conexao.Dispose();
            throw new InvalidDataException($"identificacao.db ilegível (sqlite3_deserialize = {rc}).");
        }
        return new IndiceIdentificacao(conexao);
    }

    /// <summary>Jogo pelo CRC32 do conteúdo (sem cabeçalho iNES nem de copiadora) e pelo tamanho desse conteúdo.</summary>
    /// <param name="sistema">Restringe aos DATs do sistema; null procura em todos (extensão ambígua).</param>
    public ItemDat? PorCrc(uint crc32, long tamanho, SistemaId? sistema = null) =>
        Um($"""
            SELECT {Colunas}
            JOIN rom r ON r.jogo = j.id
            WHERE r.crc32 = $crc AND r.tamanho = $tamanho AND ($sistema IS NULL OR b.sistema = $sistema)
            ORDER BY r.rowid LIMIT 1
            """,
            ("$crc", (long)crc32), ("$tamanho", tamanho), ("$sistema", Texto(sistema)));

    /// <summary>
    /// (T-110) Jogo pelo CRC32 sem o tamanho, só no sistema dado: a passada que preenche os metadados dos jogos já
    /// gravados tem o <c>jogo.crc32</c>, mas não o tamanho do conteúdo. Mesmo CRC com tamanhos diferentes é raro; vale o
    /// primeiro do DAT.
    /// </summary>
    public ItemDat? PorCrcNoSistema(uint crc32, SistemaId sistema) =>
        Um($"""
            SELECT {Colunas}
            JOIN rom r ON r.jogo = j.id
            WHERE r.crc32 = $crc AND b.sistema = $sistema
            ORDER BY r.rowid LIMIT 1
            """,
            ("$crc", (long)crc32), ("$sistema", Texto(sistema)));

    /// <summary>(v21, T-175) Prefixo das chaves do Sega CD na tabela <c>serial</c>: as formas dele não se misturam às do PS1.</summary>
    public const string PrefixoSerialSegaCd = "SCD:";

    /// <summary>A chave da tabela <c>serial</c> para o sistema: a do PS1 (<see cref="Normalizacao.ChaveSerial"/>) ou, no
    /// Sega CD, <see cref="PrefixoSerialSegaCd"/> + <see cref="CabecalhoSegaCd.ChaveSerial"/>. Null se não é serial.</summary>
    public static string? ChaveSerialIndice(SistemaId sistema, string? serial) =>
        sistema == SistemaId.Segacd
            ? CabecalhoSegaCd.ChaveSerial(serial) is { } segaCd ? PrefixoSerialSegaCd + segaCd : null
            : Normalizacao.ChaveSerial(serial);

    /// <summary>Jogo de disco pelo serial, em qualquer forma: PS1 (<c>SLUS-00594</c>, <c>SLUS_005.94;1</c>) ou, com
    /// <paramref name="sistema"/> Sega CD, o do cabeçalho ou do DAT (<c>GM T-93175 -00</c>, <c>T-93175</c>).</summary>
    public ItemDat? PorSerial(string serial, SistemaId sistema = SistemaId.Ps1) =>
        ChaveSerialIndice(sistema, serial) is { } chave
            ? Um($"""
                SELECT {Colunas}
                JOIN serial s ON s.jogo = j.id
                WHERE s.chave = $chave
                """, ("$chave", chave))
            : null;

    /// <summary>
    /// Jogo pelo nome do arquivo (sem extensão): primeiro o nome completo do DAT (<c>Super Mario World (USA)</c>), depois
    /// (B-017) os nomes candidatos de <see cref="Normalizacao.NomesCandidatos"/>: o título com a região No-Intro dos
    /// códigos GoodTools (<c>Addams Family, The (U) [!]</c> → <c>Addams Family, The (USA, Europe)</c>) e, por fim, só o
    /// título (<c>Addams Family, The</c>, <c>The Addams Family</c>; região preferida do índice). Caixa, acentos,
    /// pontuação e espaços não contam (<see cref="Normalizacao.ChaveNome"/>).
    /// </summary>
    public ItemDat? PorNome(SistemaId sistema, string nomeArquivo)
    {
        var tentadas = new HashSet<string>(StringComparer.Ordinal);
        ItemDat? Tentar(string nome)
        {
            var chave = Normalizacao.ChaveNome(nome);
            return chave.Length == 0 || !tentadas.Add(chave)
                ? null
                : Um($"""
                    SELECT {Colunas}
                    JOIN nome n ON n.jogo = j.id
                    WHERE n.sistema = $sistema AND n.chave = $chave
                    """, ("$sistema", Texto(sistema)), ("$chave", chave));
        }

        if (Tentar(nomeArquivo) is { } exato)
        {
            return exato;
        }
        var (titulos, completos) = Normalizacao.NomesCandidatos(nomeArquivo);
        foreach (var nome in completos.Concat(titulos))
        {
            if (Tentar(nome) is { } achado)
            {
                return achado;
            }
        }
        return null;
    }

    /// <summary>
    /// (T-110, §4.7 regra 4) Os rótulos de gênero dos <c>metadat</c> que o mapa de <see cref="Generos"/> não conhecia
    /// quando o índice foi gerado, com quantas entradas os usam. Rótulo composto conta por parte.
    /// </summary>
    public IReadOnlyDictionary<string, int> RotulosDesconhecidos() =>
        MetaTravada(MetaGenerosDesconhecidos) is { } json
            ? JsonSerializer.Deserialize<Dictionary<string, int>>(json) ?? []
            : new Dictionary<string, int>();

    /// <summary>Os gêneros distintos gravados no índice (para o teste de que todos são da lista).</summary>
    internal IReadOnlyList<string> GenerosGravados()
    {
        lock (_trava)
        {
            using var cmd = _conexao.CreateCommand();
            cmd.CommandText = "SELECT DISTINCT genero FROM jogo WHERE genero IS NOT NULL ORDER BY genero";
            using var r = cmd.ExecuteReader();
            var generos = new List<string>();
            while (r.Read())
            {
                generos.Add(r.GetString(0));
            }
            return generos;
        }
    }

    /// <summary>Metadados da base indicada, pelo nome exato do set sem a extensão do ZIP.</summary>
    public SetArcade? PorSetArcade(BaseArcade baseArcade, string nome) =>
        LerSetArcade(baseArcade, nome) is { Tipo: TipoSetArcade.Jogo } jogo ? jogo : null;

    /// <summary>O driver MAME pode desabilitar slots, auto-save e rewind para um jogo específico.</summary>
    public Recursos? RecursosMame(string nome, Recursos padrao) =>
        PorSetArcade(BaseArcade.Mame, nome)?.SalvaEstado == false
            ? padrao with { Slots = 0, Rewind = false }
            : null;

    /// <summary>Segue romof pelo set pai até a BIOS. Dependências que são jogos ficam com o núcleo.</summary>
    public SetArcade? BiosDoSet(BaseArcade baseArcade, string nome)
    {
        var vistos = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { nome };
        var dependente = PorSetArcade(baseArcade, nome);
        while (dependente?.RomOf is { } romof && vistos.Add(romof))
        {
            dependente = LerSetArcade(baseArcade, romof);
            if (dependente is { Tipo: TipoSetArcade.Bios })
            {
                return dependente;
            }
        }
        return null;
    }

    internal SetArcade? LerSetArcade(BaseArcade baseArcade, string nome)
    {
        if (!_temArcade)
        {
            return null;
        }

        lock (_trava)
        {
            using var cmd = _conexao.CreateCommand();
            cmd.CommandText = """
                SELECT nome, descricao, ano, fabricante, cloneof, romof, rotacao, vertical, salva_estado, crcs, tipo, crcs_dispositivo
                FROM set_arcade WHERE base = $base AND nome = $nome
                """;
            cmd.Parameters.AddWithValue("$base", (int)baseArcade);
            cmd.Parameters.AddWithValue("$nome", nome);
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                return null;
            }

            return new SetArcade(baseArcade, r.GetString(0), r.GetString(1), TextoOpcional(2), TextoOpcional(3),
                TextoOpcional(4), TextoOpcional(5), r.IsDBNull(6) ? null : r.GetInt32(6),
                r.IsDBNull(7) ? null : r.GetBoolean(7), r.IsDBNull(8) ? null : r.GetBoolean(8), Crcs(9), (TipoSetArcade)r.GetInt32(10))
            {
                CrcsDispositivo = r.IsDBNull(11) ? [] : Crcs(11),
            };

            string? TextoOpcional(int coluna) => r.IsDBNull(coluna) ? null : r.GetString(coluna);

            uint[] Crcs(int coluna)
            {
                var bytes = r.GetFieldValue<byte[]>(coluna);
                var crcs = new uint[bytes.Length / sizeof(uint)];
                for (var i = 0; i < crcs.Length; i++)
                {
                    crcs[i] = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i * sizeof(uint)));
                }
                return crcs;
            }
        }
    }

    public void Dispose() => _conexao.Dispose();

    private static object Texto(SistemaId? sistema) =>
        sistema is { } s ? s.ToString().ToLowerInvariant() : DBNull.Value;

    private string? MetaTravada(string chave)
    {
        lock (_trava)
        {
            return Meta(chave);
        }
    }

    private string? Meta(string chave)
    {
        using var cmd = _conexao.CreateCommand();
        cmd.CommandText = "SELECT valor FROM meta WHERE chave = $chave";
        cmd.Parameters.AddWithValue("$chave", chave);
        return cmd.ExecuteScalar() as string;
    }

    private ItemDat? Um(string sql, params (string Nome, object Valor)[] parametros)
    {
        lock (_trava)
        {
            using var cmd = _conexao.CreateCommand();
            cmd.CommandText = sql;
            foreach (var (nome, valor) in parametros)
            {
                cmd.Parameters.AddWithValue(nome, valor);
            }
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                return null;
            }
            var nomeDat = r.GetString(1);
            var metadados = new MetadadosDat(
                r.IsDBNull(5) ? null : r.GetInt32(5),
                r.IsDBNull(6) ? null : r.GetString(6),
                r.IsDBNull(7) ? null : r.GetString(7),
                r.IsDBNull(8) ? null : r.GetInt32(8));
            return new ItemDat(
                Enum.Parse<SistemaId>(r.GetString(0), ignoreCase: true),
                Normalizacao.NomeExibicao(nomeDat),
                nomeDat,
                r.IsDBNull(2) ? null : r.GetString(2),
                r.IsDBNull(3) ? null : r.GetString(3),
                r.GetString(4),
                metadados == MetadadosDat.Vazio ? null : metadados);
        }
    }
}

// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Runtime.InteropServices;
using Arkyn.Core.Contrato.Ponte;
using Microsoft.Data.Sqlite;
using SQLitePCL;

namespace Arkyn.Core.Identificacao;

/// <summary>Um jogo achado no índice dos DATs.</summary>
/// <param name="Nome">Nome para exibir (DAT sem parênteses), o que vai para <c>jogo.nome</c>.</param>
/// <param name="NomeDat">Nome completo do DAT, com região e versão.</param>
/// <param name="Regiao">Região como o DAT escreve (<c>USA</c>, <c>Japan</c>, <c>USA / Europe</c>), ou null.</param>
/// <param name="Base">DAT de origem (<c>Nintendo - Game Boy Color</c>): é também o nome do repositório do libretro-thumbnails.</param>
public sealed record ItemDat(SistemaId Sistema, string Nome, string NomeDat, string? Regiao, string? Serial, string Base);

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

    /// <summary>Versão do esquema; a ferramenta grava em <c>meta.esquema</c>.</summary>
    public const int Esquema = 1;

    private const int SqliteDeserializeFreeOnClose = 1;
    private const int SqliteDeserializeReadOnly = 4;

    private readonly SqliteConnection _conexao;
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
        Um("""
            SELECT b.sistema, j.nome, j.regiao, j.serial, b.nome FROM rom r
            JOIN jogo j ON j.id = r.jogo JOIN base b ON b.id = j.base
            WHERE r.crc32 = $crc AND r.tamanho = $tamanho AND ($sistema IS NULL OR b.sistema = $sistema)
            ORDER BY r.rowid LIMIT 1
            """,
            ("$crc", (long)crc32), ("$tamanho", tamanho), ("$sistema", Texto(sistema)));

    /// <summary>Jogo de PS1 pelo serial, em qualquer forma (<c>SLUS-00594</c>, <c>SLUS_005.94;1</c>).</summary>
    public ItemDat? PorSerial(string serial) =>
        Normalizacao.ChaveSerial(serial) is { } chave
            ? Um("""
                SELECT b.sistema, j.nome, j.regiao, j.serial, b.nome FROM serial s
                JOIN jogo j ON j.id = s.jogo JOIN base b ON b.id = j.base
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
                : Um("""
                    SELECT b.sistema, j.nome, j.regiao, j.serial, b.nome FROM nome n
                    JOIN jogo j ON j.id = n.jogo JOIN base b ON b.id = j.base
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

    public void Dispose() => _conexao.Dispose();

    private static object Texto(SistemaId? sistema) =>
        sistema is { } s ? s.ToString().ToLowerInvariant() : DBNull.Value;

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
            return new ItemDat(
                Enum.Parse<SistemaId>(r.GetString(0), ignoreCase: true),
                Normalizacao.NomeExibicao(nomeDat),
                nomeDat,
                r.IsDBNull(2) ? null : r.GetString(2),
                r.IsDBNull(3) ? null : r.GetString(3),
                r.GetString(4));
        }
    }
}

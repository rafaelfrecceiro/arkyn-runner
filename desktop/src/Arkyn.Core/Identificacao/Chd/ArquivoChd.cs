// SPDX-License-Identifier: BSD-3-Clause
// Leitura do CHD v5 (cabeçalho, hunks, metadados e codecs de CD), traduzida do libchdr (libchdr_chd.c,
// libchdr_cdrom.c e libchdr_codec_lzma.c), Copyright Romain Tisserand e Aaron Giles. Licença e aviso completos em
// LICENSE-libchdr.txt, nesta pasta.
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using SharpCompress.Compressors.LZMA;
using SharpCompress.Compressors.ZStandard;

namespace Arkyn.Core.Identificacao.Chd;

/// <summary>
/// Um arquivo CHD v5 (o formato do <c>chdman</c> do MAME), só para leitura: cabeçalho, mapa, hunks e metadados.
/// Lê hunks sem compressão, os codecs de CD <c>cdlz</c>, <c>cdzl</c>, <c>cdzs</c>, <c>cdfl</c> e os de DVD
/// <c>lzma</c>, <c>zlib</c>, <c>zstd</c>, <c>huff</c> e <c>flac</c>. As versões 3 e 4 e os CHDs com pai
/// (delta) dão <see cref="NotSupportedException"/>. O subcódigo não é descomprimido (a identificação não usa) e o
/// ECC dos setores não é refeito: os 2048 bytes de dado de cada setor chegam intactos.
/// </summary>
internal sealed class ArquivoChd
{
    /// <summary>Quadro de CD no CHD: 2352 bytes do setor bruto + 96 de subcódigo.</summary>
    public const int BytesPorQuadro = 2448;
    public const int BytesSetorBruto = 2352;
    private const int BytesCabecalhoV5 = 124;
    private const int TetoBytesPorHunk = 1 << 24;
    private const int TetoHunks = 1 << 21;
    private const int TetoMetadados = 4096;
    private const int TetoSaltosProprio = 64;

    private const uint CodecFlac = 0x666C6163; // flac
    private const uint CodecHuff = 0x68756666; // huff
    private const uint CodecLzma = 0x6C7A6D61; // lzma
    private const uint CodecZlib = 0x7A6C6962; // zlib
    private const uint CodecZstd = 0x7A737464; // zstd
    private const uint CodecCdFlac = 0x6364666C; // cdfl
    private const uint CodecCdLzma = 0x63646C7A; // cdlz
    private const uint CodecCdZlib = 0x63647A6C; // cdzl
    private const uint CodecCdZstd = 0x63647A73; // cdzs

    private readonly Stream _arquivo;
    private readonly uint[] _codecs;
    private readonly byte[] _mapa;
    private readonly bool _comprimido;
    private readonly long _deslocamentoMetadados;
    private int _hunkEmCache = -1;
    private byte[]? _cache;

    private ArquivoChd(Stream arquivo, uint[] codecs, byte[] mapa, long metadados, uint bytesPorHunk, uint bytesPorUnidade, long bytesLogicos)
    {
        _arquivo = arquivo;
        _codecs = codecs;
        _mapa = mapa;
        _comprimido = codecs[0] != 0;
        _deslocamentoMetadados = metadados;
        BytesPorHunk = (int)bytesPorHunk;
        BytesPorUnidade = bytesPorUnidade;
        BytesLogicos = bytesLogicos;
        Hunks = (int)((bytesLogicos + bytesPorHunk - 1) / bytesPorHunk);
    }

    public int BytesPorHunk { get; }

    public uint BytesPorUnidade { get; }

    public long BytesLogicos { get; }

    public int Hunks { get; }

    /// <summary>Lê o cabeçalho e o mapa. O fluxo fica com quem chamou (precisa de busca e fica aberto durante o uso).</summary>
    /// <exception cref="InvalidDataException">Não é CHD ou está corrompido.</exception>
    /// <exception cref="NotSupportedException">CHD de outra versão.</exception>
    public static ArquivoChd Abrir(Stream arquivo)
    {
        Span<byte> cabecalho = stackalloc byte[BytesCabecalhoV5];
        arquivo.Position = 0;
        if (arquivo.ReadAtLeast(cabecalho, 16, throwOnEndOfStream: false) < 16 || !cabecalho[..8].SequenceEqual("MComprHD"u8))
        {
            throw new InvalidDataException("Não é um CHD.");
        }
        var versao = BinaryPrimitives.ReadUInt32BigEndian(cabecalho[12..]);
        if (versao != 5)
        {
            throw new NotSupportedException($"CHD versão {versao}: só a 5 é lida.");
        }
        arquivo.Position = 0;
        arquivo.ReadExactly(cabecalho);

        var codecs = new uint[4];
        for (var i = 0; i < 4; i++)
        {
            codecs[i] = BinaryPrimitives.ReadUInt32BigEndian(cabecalho[(16 + (i * 4))..]);
        }
        var bytesLogicos = (long)BinaryPrimitives.ReadUInt64BigEndian(cabecalho[32..]);
        var deslocamentoMapa = (long)BinaryPrimitives.ReadUInt64BigEndian(cabecalho[40..]);
        var deslocamentoMetadados = (long)BinaryPrimitives.ReadUInt64BigEndian(cabecalho[48..]);
        var bytesPorHunk = BinaryPrimitives.ReadUInt32BigEndian(cabecalho[56..]);
        var bytesPorUnidade = BinaryPrimitives.ReadUInt32BigEndian(cabecalho[60..]);
        if (bytesPorHunk is 0 or > TetoBytesPorHunk || bytesLogicos < 0 || deslocamentoMapa < 0 || deslocamentoMapa >= arquivo.Length)
        {
            throw new InvalidDataException("CHD: cabeçalho inválido.");
        }
        var hunks = (bytesLogicos + bytesPorHunk - 1) / bytesPorHunk;
        if (hunks > TetoHunks)
        {
            throw new InvalidDataException("CHD: hunks demais.");
        }

        byte[] mapa;
        if (codecs[0] == 0)
        {
            // Sem compressão: 4 bytes por hunk, o deslocamento dividido por bytesPorHunk.
            mapa = new byte[hunks * 4];
            arquivo.Position = deslocamentoMapa;
            arquivo.ReadExactly(mapa);
        }
        else
        {
            Span<byte> cabecalhoMapa = stackalloc byte[16];
            arquivo.Position = deslocamentoMapa;
            arquivo.ReadExactly(cabecalhoMapa);
            var bytesMapa = BinaryPrimitives.ReadUInt32BigEndian(cabecalhoMapa);
            if (deslocamentoMapa + 16 + bytesMapa > arquivo.Length)
            {
                throw new InvalidDataException("CHD: mapa além do fim do arquivo.");
            }
            var comprimido = new byte[bytesMapa];
            arquivo.ReadExactly(comprimido);
            mapa = MapaChd.Descomprimir(cabecalhoMapa, comprimido, (int)hunks, bytesPorHunk, bytesPorUnidade);
        }
        return new ArquivoChd(arquivo, codecs, mapa, deslocamentoMetadados, bytesPorHunk, bytesPorUnidade, bytesLogicos);
    }

    /// <summary>Os metadados em ordem: etiqueta de 4 letras (<c>CHT2</c>...) e os bytes.</summary>
    public IEnumerable<(string Etiqueta, byte[] Dados)> Metadados()
    {
        var deslocamento = _deslocamentoMetadados;
        var cabecalho = new byte[16];
        for (var n = 0; deslocamento != 0 && n < TetoMetadados; n++)
        {
            if (deslocamento < 0 || deslocamento + 16 > _arquivo.Length)
            {
                throw new InvalidDataException("CHD: metadado além do fim do arquivo.");
            }
            _arquivo.Position = deslocamento;
            _arquivo.ReadExactly(cabecalho);
            var etiqueta = Encoding.ASCII.GetString(cabecalho, 0, 4);
            var tamanho = (int)(BinaryPrimitives.ReadUInt32BigEndian(cabecalho.AsSpan(4)) & 0x00FFFFFF);
            var proximo = (long)BinaryPrimitives.ReadUInt64BigEndian(cabecalho.AsSpan(8));
            if (deslocamento + 16 + tamanho > _arquivo.Length)
            {
                throw new InvalidDataException("CHD: metadado além do fim do arquivo.");
            }
            var dados = new byte[tamanho];
            _arquivo.ReadExactly(dados);
            yield return (etiqueta, dados);
            deslocamento = proximo;
        }
    }

    /// <summary>Copia bytes lógicos (a imagem inteira, hunk após hunk) para <paramref name="destino"/>.</summary>
    public void Ler(long deslocamento, Span<byte> destino)
    {
        while (!destino.IsEmpty)
        {
            if (deslocamento < 0 || deslocamento >= BytesLogicos)
            {
                throw new InvalidDataException("CHD: leitura além do fim da imagem.");
            }
            var hunk = (int)(deslocamento / BytesPorHunk);
            var dentro = (int)(deslocamento % BytesPorHunk);
            var parte = Math.Min(destino.Length, BytesPorHunk - dentro);
            Hunk(hunk).AsSpan(dentro, parte).CopyTo(destino);
            destino = destino[parte..];
            deslocamento += parte;
        }
    }

    /// <summary>O hunk descomprimido (o último lido fica em cache: o ISO 9660 lê setores vizinhos).</summary>
    public byte[] Hunk(int numero)
    {
        for (var saltos = 0; saltos < TetoSaltosProprio; saltos++)
        {
            if (numero < 0 || numero >= Hunks)
            {
                throw new InvalidDataException("CHD: hunk fora do mapa.");
            }
            if (numero == _hunkEmCache && _cache is not null)
            {
                return _cache;
            }
            if (!_comprimido)
            {
                return Guardar(numero, HunkSemCompressao(numero));
            }

            var entrada = _mapa.AsSpan(numero * MapaChd.BytesPorEntrada, MapaChd.BytesPorEntrada);
            var tamanho = (entrada[1] << 16) | (entrada[2] << 8) | entrada[3];
            var deslocamento = (long)MapaChd.Ler48(entrada[4..]);
            switch (entrada[0])
            {
                case <= TipoHunk.Codec3:
                    return Guardar(numero, Descomprimir(_codecs[entrada[0]], LerBruto(deslocamento, tamanho)));
                case TipoHunk.Nenhuma:
                    return Guardar(numero, LerBruto(deslocamento, BytesPorHunk));
                case TipoHunk.Proprio:
                    if (deslocamento == numero)
                    {
                        throw new InvalidDataException("CHD: hunk que aponta para ele mesmo.");
                    }
                    numero = (int)Math.Min(deslocamento, int.MaxValue);
                    continue;
                case TipoHunk.Pai:
                    throw new NotSupportedException("CHD com pai (delta): não lido.");
                default:
                    throw new InvalidDataException($"CHD: tipo de hunk {entrada[0]} desconhecido.");
            }
        }
        throw new InvalidDataException("CHD: referências entre hunks em ciclo.");
    }

    /// <summary>Dicionário do LZMA do CHD (o decodificador refaz o do codificador a partir do tamanho do hunk).</summary>
    internal static uint DicionarioLzma(uint bytesPorHunk)
    {
        // LzmaEncProps_Normalize com nível 6 (64 MB, reduzido ao tamanho do hunk, nunca abaixo de 4 KB)...
        var dicionario = 1u << 26;
        if (dicionario > bytesPorHunk)
        {
            dicionario = Math.Min(dicionario, Math.Max(bytesPorHunk, 1u << 12));
        }
        // ... e LzmaEnc_WriteProperties, que arredonda para o próximo tamanho representável.
        if (dicionario >= 1u << 21)
        {
            const uint Mascara = (1u << 20) - 1;
            return Math.Max((dicionario + Mascara) & ~Mascara, dicionario);
        }
        for (var i = 11 * 2; ; i++)
        {
            var alinhado = (uint)(2 + (i & 1)) << (i >> 1);
            if (alinhado >= dicionario)
            {
                return alinhado;
            }
        }
    }

    private byte[] Guardar(int numero, byte[] dados)
    {
        _hunkEmCache = numero;
        _cache = dados;
        return dados;
    }

    private byte[] HunkSemCompressao(int numero)
    {
        var bloco = BinaryPrimitives.ReadUInt32BigEndian(_mapa.AsSpan(numero * 4));
        return bloco == 0 ? new byte[BytesPorHunk] : LerBruto((long)bloco * BytesPorHunk, BytesPorHunk);
    }

    private byte[] LerBruto(long deslocamento, int tamanho)
    {
        if (deslocamento <= 0 || tamanho < 0 || deslocamento + tamanho > _arquivo.Length)
        {
            throw new InvalidDataException("CHD: hunk além do fim do arquivo.");
        }
        var dados = new byte[tamanho];
        _arquivo.Position = deslocamento;
        _arquivo.ReadExactly(dados);
        return dados;
    }

    /// <summary>
    /// Codecs de CD (o <c>cd_codec_decompress</c>): mapa de ECC (1 bit por quadro), tamanho comprimido da parte
    /// de setores (2 bytes, ou 3 em hunk de 64 KB ou mais), setores comprimidos e subcódigo comprimido.
    /// </summary>
    private byte[] Descomprimir(uint codec, byte[] origem)
    {
        if (codec == CodecFlac)
        {
            if (origem.Length < 2 || origem[0] is not ((byte)'B' or (byte)'L'))
            {
                throw new InvalidDataException("CHD: ordem de bytes FLAC inválida.");
            }
            return FlacChd.Descomprimir(origem[1..], BytesPorHunk, bigEndian: origem[0] == 'B');
        }
        if (codec == CodecHuff)
        {
            return HuffmanChd.Descomprimir(origem, BytesPorHunk);
        }
        if (codec is CodecLzma or CodecZlib or CodecZstd)
        {
            var bruto = new byte[BytesPorHunk];
            using var entrada = new MemoryStream(origem, writable: false);
            using var descompressor = Descompressor(codec, entrada, origem.Length, bruto.Length);
            descompressor.ReadExactly(bruto);
            return bruto;
        }
        if (codec is not (CodecCdLzma or CodecCdZlib or CodecCdZstd or CodecCdFlac))
        {
            throw new NotSupportedException($"CHD: codec {Fourcc(codec)} não lido.");
        }
        if (BytesPorHunk % BytesPorQuadro != 0)
        {
            throw new InvalidDataException("CHD: hunk de CD que não é múltiplo do quadro.");
        }
        var quadros = BytesPorHunk / BytesPorQuadro;
        if (codec == CodecCdFlac)
        {
            // O FLAC guarda os setores em ordem big-endian; o subcódigo comprimido que vem depois só interessa ao emulador.
            return IntercalarSetores(FlacChd.Descomprimir(origem, quadros * BytesSetorBruto, bigEndian: true), quadros);
        }
        var bytesTamanho = BytesPorHunk < 65536 ? 2 : 3;
        var bytesEcc = (quadros + 7) / 8;
        var bytesCabecalho = bytesEcc + bytesTamanho;
        if (origem.Length < bytesCabecalho)
        {
            throw new InvalidDataException("CHD: hunk truncado.");
        }
        var tamanhoSetores = (origem[bytesEcc] << 8) | origem[bytesEcc + 1];
        if (bytesTamanho > 2)
        {
            tamanhoSetores = (tamanhoSetores << 8) | origem[bytesEcc + 2];
        }
        if (origem.Length < bytesCabecalho + tamanhoSetores)
        {
            throw new InvalidDataException("CHD: hunk truncado.");
        }

        var setores = new byte[quadros * BytesSetorBruto];
        using (var entrada = new MemoryStream(origem, bytesCabecalho, tamanhoSetores, writable: false))
        using (var descompressor = Descompressor(codec, entrada, tamanhoSetores, setores.Length))
        {
            descompressor.ReadExactly(setores);
        }

        return IntercalarSetores(setores, quadros);
    }

    private byte[] IntercalarSetores(byte[] setores, int quadros)
    {
        var hunk = new byte[BytesPorHunk];
        for (var q = 0; q < quadros; q++)
        {
            setores.AsSpan(q * BytesSetorBruto, BytesSetorBruto).CopyTo(hunk.AsSpan(q * BytesPorQuadro));
        }
        return hunk;
    }

    private static Stream Descompressor(uint codec, MemoryStream entrada, int tamanhoEntrada, int tamanhoSaida) => codec switch
    {
        CodecCdLzma or CodecLzma => LzmaStream.Create(PropriedadesLzma((uint)tamanhoSaida), entrada, tamanhoEntrada, tamanhoSaida, leaveOpen: true),
        CodecCdZlib or CodecZlib => new DeflateStream(entrada, CompressionMode.Decompress, leaveOpen: true),
        _ => new DecompressionStream(entrada, 0, false, true),
    };

    /// <summary>lc 3, lp 0, pb 2 (o padrão do LZMA SDK) e o dicionário refeito do tamanho da parte de setores.</summary>
    private static byte[] PropriedadesLzma(uint bytesSetores)
    {
        var propriedades = new byte[5];
        propriedades[0] = (2 * 5 * 9) + 3;
        BinaryPrimitives.WriteUInt32LittleEndian(propriedades.AsSpan(1), DicionarioLzma(bytesSetores));
        return propriedades;
    }

    private static string Fourcc(uint codec) =>
        Encoding.ASCII.GetString([(byte)(codec >> 24), (byte)(codec >> 16), (byte)(codec >> 8), (byte)codec]);
}

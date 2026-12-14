// SPDX-License-Identifier: BSD-3-Clause
// Mapa comprimido do CHD v5, traduzido do libchdr (libchdr_chd.c, libchdr_huffman.c e libchdr_bitstream.c),
// Copyright Romain Tisserand e Aaron Giles. Licença e aviso completos em LICENSE-libchdr.txt, nesta pasta.
using System.Buffers.Binary;

namespace Arkyn.Core.Identificacao.Chd;

/// <summary>Tipos de compressão de um hunk no mapa do CHD v5 (os de 7 em diante só existem no mapa comprimido).</summary>
internal static class TipoHunk
{
    public const byte Codec0 = 0;
    public const byte Codec3 = 3;
    public const byte Nenhuma = 4;
    public const byte Proprio = 5;
    public const byte Pai = 6;
    public const byte RleCurto = 7;
    public const byte RleLongo = 8;
    public const byte Proprio0 = 9;
    public const byte Proprio1 = 10;
    public const byte PaiProprio = 11;
    public const byte Pai0 = 12;
    public const byte Pai1 = 13;
}

/// <summary>
/// O mapa do CHD v5 já aberto: 12 bytes por hunk (tipo, tamanho comprimido em 24 bits, deslocamento em 48 bits e
/// CRC16), o mesmo formato do <c>rawmap</c> do libchdr. O mapa sem compressão (4 bytes por hunk) é lido à parte em
/// <see cref="ArquivoChd"/>.
/// </summary>
internal static class MapaChd
{
    public const int BytesPorEntrada = 12;

    /// <summary>Abre o mapa comprimido (Huffman dos tipos + campos de largura fixa) e confere o CRC16 dele.</summary>
    /// <param name="cabecalho">Os 16 bytes em <c>mapoffset</c>.</param>
    /// <param name="comprimido">Os <c>mapbytes</c> seguintes.</param>
    public static byte[] Descomprimir(ReadOnlySpan<byte> cabecalho, byte[] comprimido, int hunks, uint bytesPorHunk, uint bytesPorUnidade)
    {
        var primeiroDeslocamento = (long)Ler48(cabecalho[4..]);
        var crcMapa = BinaryPrimitives.ReadUInt16BigEndian(cabecalho[10..]);
        int bitsTamanho = cabecalho[12], bitsProprio = cabecalho[13], bitsPai = cabecalho[14];
        if (bitsTamanho > 32 || bitsProprio > 32 || bitsPai > 32)
        {
            throw new InvalidDataException("CHD: mapa com larguras de campo inválidas.");
        }

        var bits = new LeitorBits(comprimido);
        var huffman = HuffmanChd.ImportarRle(bits);
        var mapa = new byte[hunks * BytesPorEntrada];

        // 1ª passada: o tipo de cada hunk, com as repetições (RLE) do último tipo.
        int repeticoes = 0;
        byte ultimo = 0;
        for (var h = 0; h < hunks; h++)
        {
            if (repeticoes > 0)
            {
                mapa[h * BytesPorEntrada] = ultimo;
                repeticoes--;
                continue;
            }
            if (bits.Estourou)
            {
                throw new InvalidDataException("CHD: mapa truncado.");
            }
            var valor = (byte)huffman.Decodificar(bits);
            if (valor == TipoHunk.RleCurto)
            {
                mapa[h * BytesPorEntrada] = ultimo;
                repeticoes = 2 + huffman.Decodificar(bits);
            }
            else if (valor == TipoHunk.RleLongo)
            {
                mapa[h * BytesPorEntrada] = ultimo;
                repeticoes = 2 + 16 + (huffman.Decodificar(bits) << 4);
                repeticoes += huffman.Decodificar(bits);
            }
            else
            {
                mapa[h * BytesPorEntrada] = ultimo = valor;
            }
        }

        // 2ª passada: tamanho, deslocamento e CRC de cada hunk; os pseudotipos viram tipos de base.
        var deslocamentoAtual = primeiroDeslocamento;
        long ultimoProprio = 0, ultimoPai = 0;
        for (var h = 0; h < hunks; h++)
        {
            var entrada = mapa.AsSpan(h * BytesPorEntrada, BytesPorEntrada);
            var deslocamento = deslocamentoAtual;
            uint tamanho = 0;
            ushort crc = 0;
            switch (entrada[0])
            {
                case <= TipoHunk.Codec3:
                    tamanho = bits.Ler(bitsTamanho);
                    deslocamentoAtual += tamanho;
                    crc = (ushort)bits.Ler(16);
                    break;
                case TipoHunk.Nenhuma:
                    tamanho = bytesPorHunk;
                    deslocamentoAtual += tamanho;
                    crc = (ushort)bits.Ler(16);
                    break;
                case TipoHunk.Proprio:
                    deslocamento = ultimoProprio = bits.Ler(bitsProprio);
                    break;
                case TipoHunk.Pai:
                    deslocamento = ultimoPai = bits.Ler(bitsPai);
                    break;
                case TipoHunk.Proprio1:
                    ultimoProprio++;
                    entrada[0] = TipoHunk.Proprio;
                    deslocamento = ultimoProprio;
                    break;
                case TipoHunk.Proprio0:
                    entrada[0] = TipoHunk.Proprio;
                    deslocamento = ultimoProprio;
                    break;
                case TipoHunk.PaiProprio:
                    entrada[0] = TipoHunk.Pai;
                    deslocamento = ultimoPai = (long)h * bytesPorHunk / Math.Max(1u, bytesPorUnidade);
                    break;
                case TipoHunk.Pai1:
                    ultimoPai += bytesPorHunk / Math.Max(1u, bytesPorUnidade);
                    entrada[0] = TipoHunk.Pai;
                    deslocamento = ultimoPai;
                    break;
                case TipoHunk.Pai0:
                    entrada[0] = TipoHunk.Pai;
                    deslocamento = ultimoPai;
                    break;
                default:
                    throw new InvalidDataException($"CHD: tipo de hunk {entrada[0]} desconhecido.");
            }
            entrada[1] = (byte)(tamanho >> 16);
            entrada[2] = (byte)(tamanho >> 8);
            entrada[3] = (byte)tamanho;
            Escrever48(entrada[4..], (ulong)deslocamento);
            BinaryPrimitives.WriteUInt16BigEndian(entrada[10..], crc);
        }

        if (Crc16(mapa) != crcMapa)
        {
            throw new InvalidDataException("CHD: CRC do mapa não confere.");
        }
        return mapa;
    }

    /// <summary>CRC-16/CCITT (polinômio 0x1021, início 0xFFFF), o do <c>chd_crc16</c>.</summary>
    public static ushort Crc16(ReadOnlySpan<byte> dados)
    {
        ushort crc = 0xFFFF;
        foreach (var b in dados)
        {
            crc ^= (ushort)(b << 8);
            for (var i = 0; i < 8; i++)
            {
                crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x1021) : (ushort)(crc << 1);
            }
        }
        return crc;
    }

    public static ulong Ler48(ReadOnlySpan<byte> b) =>
        ((ulong)BinaryPrimitives.ReadUInt16BigEndian(b) << 32) | BinaryPrimitives.ReadUInt32BigEndian(b[2..]);

    public static void Escrever48(Span<byte> b, ulong valor)
    {
        BinaryPrimitives.WriteUInt16BigEndian(b, (ushort)(valor >> 32));
        BinaryPrimitives.WriteUInt32BigEndian(b[2..], (uint)valor);
    }
}

/// <summary>Leitura de bits do mais significativo para o menos; depois do fim, lê zeros (como o libchdr).</summary>
internal sealed class LeitorBits(byte[] dados)
{
    private ulong _acumulado;
    private int _bits;
    private int _posicao;

    /// <summary>Leu além do fim dos dados (o <c>bitstream_overflow</c>).</summary>
    public bool Estourou => _posicao - (_bits / 8) > dados.Length;

    public uint Espiar(int quantos)
    {
        if (quantos == 0)
        {
            return 0;
        }
        while (_bits < quantos)
        {
            var b = _posicao < dados.Length ? dados[_posicao] : (byte)0;
            _posicao++;
            _acumulado |= (ulong)b << (56 - _bits);
            _bits += 8;
        }
        return (uint)(_acumulado >> (64 - quantos));
    }

    public void Remover(int quantos)
    {
        _acumulado <<= quantos;
        _bits -= quantos;
    }

    public void AlinharByte() => Remover(_bits & 7);

    public uint Ler(int quantos)
    {
        var valor = Espiar(quantos);
        Remover(quantos);
        return valor;
    }
}

/// <summary>
/// Decodificador Huffman do mapa: 16 símbolos, códigos de até 8 bits, árvore exportada em RLE e códigos canônicos
/// no esquema do MAME (os mais longos recebem os menores valores).
/// </summary>
internal sealed class HuffmanChd
{
    private const int Simbolos = 16;
    private const int MaxBits = 8;
    private readonly int _maxBits;
    private readonly ushort[] _tabela;

    private HuffmanChd(int maxBits)
    {
        _maxBits = maxBits;
        _tabela = new ushort[1 << maxBits];
    }

    public static HuffmanChd ImportarRle(LeitorBits bits)
    {
        const int BitsPorEntrada = 4; // maxbits 8 → 4 bits por comprimento
        var comprimentos = new int[Simbolos];
        var atual = 0;
        while (atual < Simbolos)
        {
            var valor = (int)bits.Ler(BitsPorEntrada);
            if (valor != 1)
            {
                comprimentos[atual++] = valor;
                continue;
            }
            valor = (int)bits.Ler(BitsPorEntrada);
            if (valor == 1)
            {
                comprimentos[atual++] = 1;
                continue;
            }
            var repeticoes = (int)bits.Ler(BitsPorEntrada) + 3;
            if (atual + repeticoes > Simbolos)
            {
                throw new InvalidDataException("CHD: árvore Huffman do mapa inválida.");
            }
            for (; repeticoes > 0; repeticoes--)
            {
                comprimentos[atual++] = valor;
            }
        }

        if (bits.Estourou)
        {
            throw new InvalidDataException("CHD: mapa truncado.");
        }
        return Criar(comprimentos, MaxBits);
    }

    public static byte[] Descomprimir(byte[] dados, int tamanho)
    {
        var bits = new LeitorBits(dados);
        var comprimentos = new int[24];
        comprimentos[0] = (int)bits.Ler(3);
        var inicio = (int)bits.Ler(3) + 1;
        for (var i = inicio; i < comprimentos.Length; i++)
        {
            var comprimento = (int)bits.Ler(3);
            if (comprimento == 7)
            {
                break;
            }
            comprimentos[i] = comprimento;
        }

        var arvore = Criar(comprimentos, 6);
        var principal = new int[256];
        var anterior = 0;
        for (var i = 0; i < principal.Length;)
        {
            var simbolo = arvore.Decodificar(bits);
            if (simbolo != 0)
            {
                anterior = simbolo - 1;
                principal[i++] = anterior;
                continue;
            }
            var quantidade = (int)bits.Ler(3) + 2;
            if (quantidade == 9)
            {
                quantidade += (int)bits.Ler(8);
            }
            if (quantidade > principal.Length - i)
            {
                throw new InvalidDataException("CHD: repetição Huffman além da árvore.");
            }
            principal.AsSpan(i, quantidade).Fill(anterior);
            i += quantidade;
        }

        var decodificador = Criar(principal, 16);
        var resultado = new byte[tamanho];
        for (var i = 0; i < resultado.Length; i++)
        {
            resultado[i] = (byte)decodificador.Decodificar(bits);
        }
        if (bits.Estourou)
        {
            throw new InvalidDataException("CHD: hunk Huffman truncado.");
        }
        return resultado;
    }

    private static HuffmanChd Criar(int[] comprimentos, int maxBits)
    {
        var huffman = new HuffmanChd(maxBits);
        var codigos = CodigosCanonicos(comprimentos, maxBits);
        for (var s = 0; s < comprimentos.Length; s++)
        {
            if (comprimentos[s] == 0)
            {
                continue;
            }
            var deslocamento = maxBits - comprimentos[s];
            var valor = (ushort)((s << 5) | comprimentos[s]);
            var inicio = (int)codigos[s] << deslocamento;
            var fim = ((int)(codigos[s] + 1) << deslocamento) - 1;
            for (var i = inicio; i <= fim; i++)
            {
                huffman._tabela[i] = valor;
            }
        }
        return huffman;
    }

    public int Decodificar(LeitorBits bits)
    {
        var entrada = _tabela[bits.Espiar(_maxBits)];
        if (entrada == 0)
        {
            throw new InvalidDataException("CHD: símbolo Huffman inválido.");
        }
        bits.Remover(entrada & 0x1F);
        return entrada >> 5;
    }

    /// <summary>O <c>huffman_assign_canonical_codes</c>: a árvore tem de ser completa, senão é arquivo inválido.</summary>
    internal static uint[] CodigosCanonicos(IReadOnlyList<int> comprimentos, int maxBits = MaxBits)
    {
        var histograma = new uint[33];
        foreach (var c in comprimentos)
        {
            if (c > maxBits)
            {
                throw new InvalidDataException("CHD: código Huffman longo demais.");
            }
            histograma[c]++;
        }
        uint inicioAtual = 0;
        for (var c = 32; c > 0; c--)
        {
            var proximo = (inicioAtual + histograma[c]) >> 1;
            if (c != 1 && proximo * 2 != inicioAtual + histograma[c])
            {
                throw new InvalidDataException("CHD: árvore Huffman do mapa incompleta.");
            }
            histograma[c] = inicioAtual;
            inicioAtual = proximo;
        }
        var codigos = new uint[comprimentos.Count];
        for (var s = 0; s < comprimentos.Count; s++)
        {
            if (comprimentos[s] > 0)
            {
                codigos[s] = histograma[comprimentos[s]]++;
            }
        }
        return codigos;
    }
}

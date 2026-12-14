// SPDX-License-Identifier: MIT
using System.Buffers.Binary;

namespace Arkyn.Core.Identificacao.Chd;

/// <summary>Frames FLAC do CHD sem STREAMINFO, com dois canais intercalados de 16 bits.</summary>
internal static class FlacChd
{
    public static byte[] Descomprimir(byte[] origem, int tamanho, bool bigEndian)
    {
        if (tamanho % 4 != 0)
        {
            throw Invalido();
        }

        var bits = new LeitorBits(origem);
        var destino = new byte[tamanho];
        for (var posicao = 0; posicao < destino.Length;)
        {
            var (quantidade, canais) = LerCabecalho(bits);
            if (quantidade > (destino.Length - posicao) / 4)
            {
                throw Invalido();
            }
            var a = LerCanal(bits, quantidade, canais == 9 ? 17 : 16);
            var b = LerCanal(bits, quantidade, canais is 8 or 10 ? 17 : 16);
            bits.AlinharByte();
            bits.Ler(16); // CRC do frame
            if (bits.Estourou)
            {
                throw Invalido();
            }

            for (var i = 0; i < quantidade; i++, posicao += 4)
            {
                var (esquerda, direita) = canais switch
                {
                    8 => (a[i], a[i] - b[i]),
                    9 => (a[i] + b[i], b[i]),
                    10 => (a[i] + ((b[i] + 1) >> 1), a[i] - (b[i] >> 1)),
                    _ => (a[i], b[i]),
                };
                if (esquerda is < short.MinValue or > short.MaxValue || direita is < short.MinValue or > short.MaxValue)
                {
                    throw Invalido();
                }
                if (bigEndian)
                {
                    BinaryPrimitives.WriteInt16BigEndian(destino.AsSpan(posicao), (short)esquerda);
                    BinaryPrimitives.WriteInt16BigEndian(destino.AsSpan(posicao + 2), (short)direita);
                }
                else
                {
                    BinaryPrimitives.WriteInt16LittleEndian(destino.AsSpan(posicao), (short)esquerda);
                    BinaryPrimitives.WriteInt16LittleEndian(destino.AsSpan(posicao + 2), (short)direita);
                }
            }
        }
        return destino;
    }

    private static (int Quantidade, uint Canais) LerCabecalho(LeitorBits bits)
    {
        if (bits.Ler(15) != 0x7FFC)
        {
            throw Invalido();
        }
        bits.Ler(1); // estratégia de blocos
        var bloco = (int)bits.Ler(4);
        var taxa = bits.Ler(4);
        var canais = bits.Ler(4);
        var resolucao = bits.Ler(3);
        if (bits.Ler(1) != 0 || canais is not (1 or 8 or 9 or 10) || resolucao is not (0 or 4) || taxa == 15)
        {
            throw Invalido();
        }

        // Índice do frame ou da amostra, codificado como um inteiro UTF-8.
        var indice = bits.Ler(8);
        if (indice is 0x80 or 0xFF || (indice & 0xC0) == 0x80)
        {
            throw Invalido();
        }
        if ((indice & 0x80) != 0)
        {
            for (var mascara = 0x40u; (indice & mascara) != 0; mascara >>= 1)
            {
                if ((bits.Ler(8) & 0xC0) != 0x80)
                {
                    throw Invalido();
                }
            }
        }

        var quantidade = bloco switch
        {
            0 => throw Invalido(),
            1 => 192,
            <= 5 => 576 << (bloco - 2),
            6 => (int)bits.Ler(8) + 1,
            7 => (int)bits.Ler(16) + 1,
            _ => 256 << (bloco - 8),
        };
        bits.Ler(taxa switch { 12 => 8, 13 or 14 => 16, _ => 0 });
        bits.Ler(8); // CRC do cabeçalho
        return (quantidade, canais);
    }

    private static int[] LerCanal(LeitorBits bits, int quantidade, int precisao)
    {
        if (bits.Ler(1) != 0)
        {
            throw Invalido();
        }
        var tipo = (int)bits.Ler(6);
        var zeros = bits.Ler(1) != 0 ? LerUnario(bits) + 1 : 0;
        precisao -= zeros;
        if (precisao <= 0)
        {
            throw Invalido();
        }
        var dados = new int[quantidade];
        switch (tipo)
        {
            case 0:
                Array.Fill(dados, LerComSinal(bits, precisao));
                break;
            case 1:
                for (var i = 0; i < dados.Length; i++)
                {
                    dados[i] = LerComSinal(bits, precisao);
                }
                break;
            case >= 8 and <= 12:
            case >= 32:
                LerPredicao(bits, dados, precisao, tipo);
                break;
            default:
                throw Invalido();
        }

        if (zeros != 0)
        {
            for (var i = 0; i < dados.Length; i++)
            {
                dados[i] <<= zeros;
            }
        }
        return dados;
    }

    private static void LerPredicao(LeitorBits bits, int[] dados, int precisao, int tipo)
    {
        var linear = tipo >= 32;
        var ordem = linear ? tipo - 31 : tipo - 8;
        if (ordem > dados.Length)
        {
            throw Invalido();
        }
        for (var i = 0; i < ordem; i++)
        {
            dados[i] = LerComSinal(bits, precisao);
        }

        Span<int> coeficientes = stackalloc int[32];
        var deslocamento = 0;
        if (linear)
        {
            var largura = (int)bits.Ler(4) + 1;
            deslocamento = LerComSinal(bits, 5);
            if (largura == 16 || deslocamento < 0)
            {
                throw Invalido();
            }
            for (var i = 0; i < ordem; i++)
            {
                coeficientes[i] = LerComSinal(bits, largura);
            }
        }
        else
        {
            ReadOnlySpan<int> fixos = ordem switch { 1 => [1], 2 => [2, -1], 3 => [3, -3, 1], 4 => [4, -6, 4, -1], _ => [] };
            fixos.CopyTo(coeficientes);
        }

        var metodo = (int)bits.Ler(2);
        var partes = 1 << (int)bits.Ler(4);
        var porParte = dados.Length / partes;
        if (metodo > 1 || dados.Length % partes != 0 || porParte <= ordem)
        {
            throw Invalido();
        }
        var larguraRice = metodo + 4;
        var escape = (1 << larguraRice) - 1;
        var posicao = ordem;
        for (var parte = 0; parte < partes; parte++)
        {
            var k = (int)bits.Ler(larguraRice);
            var largura = k == escape ? (int)bits.Ler(5) : 0;
            var fim = (parte + 1) * porParte;
            for (; posicao < fim; posicao++)
            {
                var residuo = k == escape ? LerComSinal(bits, largura) : LerRice(bits, k);
                var soma = 0L;
                for (var i = 0; i < ordem; i++)
                {
                    soma += (long)coeficientes[i] * dados[posicao - i - 1];
                }
                var amostra = (soma >> deslocamento) + residuo;
                if (amostra < -(1 << (precisao - 1)) || amostra >= (1 << (precisao - 1)))
                {
                    throw Invalido();
                }
                dados[posicao] = (int)amostra;
            }
        }
    }

    private static long LerRice(LeitorBits bits, int k)
    {
        var codigo = ((long)LerUnario(bits) << k) | bits.Ler(k);
        return (codigo >> 1) ^ -(codigo & 1);
    }

    private static int LerUnario(LeitorBits bits)
    {
        var quantidade = 0;
        while (bits.Ler(1) == 0)
        {
            if (bits.Estourou)
            {
                throw Invalido();
            }
            quantidade++;
        }
        return quantidade;
    }

    private static int LerComSinal(LeitorBits bits, int quantos) =>
        quantos == 0 ? 0 : (int)(bits.Ler(quantos) << (32 - quantos)) >> (32 - quantos);

    private static InvalidDataException Invalido() => new("CHD: frame FLAC inválido.");
}

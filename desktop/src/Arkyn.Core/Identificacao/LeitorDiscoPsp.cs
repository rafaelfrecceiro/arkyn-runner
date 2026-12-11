// SPDX-License-Identifier: MIT
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Arkyn.Core.Contrato.Ponte;

namespace Arkyn.Core.Identificacao;

internal static class LeitorDiscoPsp
{
    private const int Setor = 2048;

    public static ImpressaoRom Ler(string caminho, bool comprimido)
    {
        using var fluxo = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.RandomAccess);
        var cso = comprimido ? Cso.Abrir(fluxo) : null;
        if (comprimido && cso is null)
        {
            return ImpressaoRom.NaoEJogo;
        }
        var tamanho = cso?.Tamanho ?? fluxo.Length;
        byte[]? Extensao(long lba, int bytes)
        {
            var posicao = lba * Setor;
            if (bytes <= 0 || posicao > tamanho - bytes)
            {
                return null;
            }
            var dados = new byte[bytes];
            if (cso is null)
            {
                return LerEm(fluxo, posicao, dados) ? dados : null;
            }
            return cso.Ler(posicao, dados) ? dados : null;
        }

        var descritor = Extensao(16, Setor);
        var sfo = descritor is null ? null
            : LeitorIsoPs1.LerArquivo(descritor, Extensao, ["PSP_GAME", "PARAM.SFO"], 64 * 1024);
        if (sfo is null || sfo.Length < 20 || !sfo.AsSpan(0, 4).SequenceEqual("\0PSF"u8))
        {
            return ImpressaoRom.NaoEJogo;
        }
        return new ImpressaoRom(SistemaId.Psp, null, tamanho, Serial(sfo));
    }

    private static string? Serial(ReadOnlySpan<byte> sfo)
    {
        var chaves = U32(sfo[8..]);
        var valores = U32(sfo[12..]);
        var entradas = U32(sfo[16..]);
        if (entradas > (sfo.Length - 20) / 16 || chaves < 20 + entradas * 16 || chaves > valores || valores > sfo.Length)
        {
            return null;
        }
        for (var i = 0; i < entradas; i++)
        {
            var registro = sfo[(20 + i * 16)..];
            var chave = (long)chaves + BinaryPrimitives.ReadUInt16LittleEndian(registro);
            var posicao = (long)valores + U32(registro[12..]);
            var tamanho = U32(registro[4..]);
            if (chave + 8 > valores || !sfo.Slice((int)chave, 8).SequenceEqual("DISC_ID\0"u8)
                || posicao + tamanho > sfo.Length || tamanho is 0 or > 16)
            {
                continue;
            }
            return Normalizacao.ChaveSerial(Encoding.ASCII.GetString(sfo.Slice((int)posicao, (int)tamanho)).TrimEnd('\0'));
        }
        return null;
    }

    private static uint U32(ReadOnlySpan<byte> dados) => BinaryPrimitives.ReadUInt32LittleEndian(dados);

    private static bool LerEm(FileStream fluxo, long posicao, Span<byte> dados)
    {
        if (posicao < 0 || posicao > fluxo.Length - dados.Length)
        {
            return false;
        }
        fluxo.Position = posicao;
        return fluxo.ReadAtLeast(dados, dados.Length, throwOnEndOfStream: false) == dados.Length;
    }

    // O PPSSPP aceita CISO v0/v1. O índice dá acesso aos poucos blocos que contêm o ISO9660 e o SFO.
    private sealed class Cso(FileStream fluxo, long tamanho, int bloco, int alinhamento)
    {
        private const int TamanhoCabecalho = 24;
        private long _blocoEmMemoria = -1;
        private readonly byte[] _dados = new byte[bloco];
        private readonly long _fimIndice = TamanhoCabecalho + ((tamanho + bloco - 1) / bloco + 1) * 4;

        public long Tamanho => tamanho;

        public static Cso? Abrir(FileStream fluxo)
        {
            Span<byte> cabecalho = stackalloc byte[TamanhoCabecalho];
            if (!LerEm(fluxo, 0, cabecalho) || !cabecalho[..4].SequenceEqual("CISO"u8) || cabecalho[20] > 1)
            {
                return null;
            }
            var bytes = BinaryPrimitives.ReadUInt64LittleEndian(cabecalho[8..]);
            var bloco = U32(cabecalho[16..]);
            var alinhamento = cabecalho[21];
            if (bytes is 0 or > 16UL * 1024 * 1024 * 1024 || bytes % Setor != 0
                || bloco is < Setor or > 1024 * 1024 || (bloco & (bloco - 1)) != 0 || alinhamento > 20)
            {
                return null;
            }
            var cso = new Cso(fluxo, (long)bytes, (int)bloco, alinhamento);
            return cso._fimIndice <= fluxo.Length ? cso : null;
        }

        public bool Ler(long posicao, Span<byte> destino)
        {
            while (!destino.IsEmpty)
            {
                var numero = posicao / bloco;
                var deslocamento = (int)(posicao % bloco);
                var parte = Math.Min(destino.Length, bloco - deslocamento);
                if (numero != _blocoEmMemoria && !LerBloco(numero))
                {
                    return false;
                }
                _dados.AsSpan(deslocamento, parte).CopyTo(destino);
                posicao += parte;
                destino = destino[parte..];
            }
            return true;
        }

        private bool LerBloco(long numero)
        {
            Span<byte> indices = stackalloc byte[8];
            if (!LerEm(fluxo, TamanhoCabecalho + numero * 4, indices))
            {
                return false;
            }
            var indice = U32(indices);
            var inicio = (long)(indice & 0x7fffffff) << alinhamento;
            var fim = (long)(U32(indices[4..]) & 0x7fffffff) << alinhamento;
            var esperado = (int)Math.Min(bloco, tamanho - numero * bloco);
            if (inicio < _fimIndice || fim <= inicio || fim > fluxo.Length)
            {
                return false;
            }

            _blocoEmMemoria = -1;
            if ((indice & 0x80000000) != 0)
            {
                if (fim - inicio < esperado || !LerEm(fluxo, inicio, _dados.AsSpan(0, esperado)))
                {
                    return false;
                }
            }
            else
            {
                if (fim - inicio > bloco + (1 << alinhamento))
                {
                    return false;
                }
                var compactado = new byte[(int)(fim - inicio)];
                if (!LerEm(fluxo, inicio, compactado))
                {
                    return false;
                }
                using var entrada = new MemoryStream(compactado, writable: false);
                using var deflate = new DeflateStream(entrada, CompressionMode.Decompress);
                if (deflate.ReadAtLeast(_dados.AsSpan(0, esperado), esperado, throwOnEndOfStream: false) != esperado)
                {
                    return false;
                }
            }
            _blocoEmMemoria = numero;
            return true;
        }
    }
}

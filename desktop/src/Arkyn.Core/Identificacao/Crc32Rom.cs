// SPDX-License-Identifier: MIT
using System.Buffers;
using System.Buffers.Binary;
using System.IO.Hashing;
using Arkyn.Core.Contrato.Ponte;

namespace Arkyn.Core.Identificacao;

/// <summary>
/// CRC32 do conteúdo de um cartucho como os DATs No-Intro o registram (ADR-007): sem o cabeçalho iNES de
/// 16 bytes no NES e sem o cabeçalho de copiadora de 512 bytes no SNES. No Mega Drive (B-017), o conteúdo é
/// convertido para binário antes: o <c>.smd</c> da Super Magic Drive (cabeçalho de 512 bytes + blocos de 16 KB
/// entrelaçados), o <c>.md</c> da Multi Game Doctor (metades entrelaçadas) e o <c>.bin</c> com o cabeçalho de 512
/// bytes. Os outros sistemas não têm cabeçalho.
/// </summary>
public static class Crc32Rom
{
    public const int TamanhoINes = 16;
    public const int TamanhoCopiadoraSnes = 512;

    /// <summary>Bloco da Super Magic Drive: 8 KB dos bytes ímpares e depois 8 KB dos pares.</summary>
    public const int BlocoSmd = 16 * 1024;

    /// <summary>Mega Drive acima disto (nenhum cartucho chega perto) é lido como está, sem conversão.</summary>
    public const int LimiteMd = 16 * 1024 * 1024;

    private const int TamanhoBloco = 1 << 20;

    private static (uint Crc, long Tamanho) CalcularN64(Stream fluxo, long tamanho, CancellationToken ct)
    {
        if (tamanho < 64 || tamanho % 4 != 0)
        {
            throw new InvalidDataException("Tamanho de cartucho N64 inválido.");
        }
        var bloco = ArrayPool<byte>.Shared.Rent(TamanhoBloco);
        try
        {
            var crc = new Crc32();
            var mascara = 0;
            for (long lidos = 0; lidos < tamanho;)
            {
                ct.ThrowIfCancellationRequested();
                var dados = bloco.AsSpan(0, (int)Math.Min(TamanhoBloco, tamanho - lidos));
                if (fluxo.ReadAtLeast(dados, dados.Length, throwOnEndOfStream: false) != dados.Length)
                {
                    throw new InvalidDataException("Cartucho N64 truncado.");
                }
                if (lidos == 0)
                {
                    mascara = BinaryPrimitives.ReadUInt32BigEndian(dados) switch
                    {
                        0x80371240 => 0, // Z64
                        0x37804012 => 1, // V64
                        0x40123780 => 3, // N64
                        _ => throw new InvalidDataException("Cabeçalho de cartucho N64 inválido."),
                    };
                }
                if (mascara != 0)
                {
                    for (var i = 0; i < dados.Length; i++)
                    {
                        var par = i ^ mascara;
                        if (i < par)
                        {
                            (dados[i], dados[par]) = (dados[par], dados[i]);
                        }
                    }
                }
                crc.Append(dados);
                lidos += dados.Length;
            }
            return (crc.GetCurrentHashAsUInt32(), tamanho);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(bloco);
        }
    }

    /// <summary>Quantos bytes do começo não entram no CRC.</summary>
    /// <param name="inicio">Os primeiros bytes do arquivo (pelo menos 4 para o NES).</param>
    /// <param name="tamanho">Tamanho total do arquivo.</param>
    public static int Cabecalho(SistemaId sistema, ReadOnlySpan<byte> inicio, long tamanho) => sistema switch
    {
        SistemaId.Nes when tamanho > TamanhoINes && TemINes(inicio) => TamanhoINes,
        SistemaId.Snes when tamanho % 1024 == TamanhoCopiadoraSnes => TamanhoCopiadoraSnes,
        _ => 0,
    };

    /// <summary><c>NES\x1A</c>: iNES e NES 2.0 começam assim.</summary>
    public static bool TemINes(ReadOnlySpan<byte> inicio) =>
        inicio.Length >= 4 && inicio[0] == (byte)'N' && inicio[1] == (byte)'E' && inicio[2] == (byte)'S' && inicio[3] == 0x1A;

    /// <summary>Lê o fluxo até o fim (sem precisar de seek: serve para a entrada de um zip).</summary>
    /// <param name="tamanho">Tamanho total do conteúdo (a regra do SNES depende dele).</param>
    /// <returns>CRC32 e tamanho do conteúdo sem o cabeçalho.</returns>
    public static (uint Crc, long Tamanho) Calcular(Stream fluxo, SistemaId sistema, long tamanho, CancellationToken ct = default)
    {
        if (sistema == SistemaId.N64)
        {
            return CalcularN64(fluxo, tamanho, ct);
        }
        if (sistema == SistemaId.Md && tamanho is > 0 and <= LimiteMd)
        {
            return CalcularMd(fluxo, (int)tamanho, ct);
        }
        var crc = new Crc32();
        var bloco = ArrayPool<byte>.Shared.Rent(TamanhoBloco);
        try
        {
            // O primeiro bloco decide o cabeçalho; o 512 do SNES sempre cabe nele.
            var lidos = fluxo.ReadAtLeast(bloco, (int)Math.Min(TamanhoBloco, tamanho), throwOnEndOfStream: false);
            var pular = Math.Min(Cabecalho(sistema, bloco.AsSpan(0, lidos), tamanho), lidos);
            crc.Append(bloco.AsSpan(pular, lidos - pular));
            long conteudo = lidos - pular;
            while ((lidos = fluxo.Read(bloco, 0, TamanhoBloco)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                crc.Append(bloco.AsSpan(0, lidos));
                conteudo += lidos;
            }
            return (crc.GetCurrentHashAsUInt32(), conteudo);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(bloco);
        }
    }

    /// <summary>
    /// Se um Mega Drive guardado como está (nome e tamanho) pode precisar de conversão: <c>.smd</c>, <c>.md</c> ou
    /// tamanho com 512 bytes a mais que um múltiplo de 16 KB. O zip usa isso para decidir se o CRC gravado nele serve.
    /// </summary>
    public static bool MdPodeEstarConvertido(long tamanho, string extensao) =>
        tamanho % BlocoSmd == TamanhoCopiadoraSnes
        || extensao.Equals(".smd", StringComparison.OrdinalIgnoreCase)
        || extensao.Equals(".md", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// O binário de um cartucho de Mega Drive (como o No-Intro registra) a partir do arquivo como veio. Regras, nesta
    /// ordem (as mesmas do Genesis Plus GX, mais a conferência do <c>SEGA</c> em 0x100):
    /// <list type="number">
    /// <item>tamanho = 512 + múltiplo de 16 KB e sem <c>SEGA</c> em 0x100: tira os 512 bytes do cabeçalho;</item>
    /// <item>com <c>SEGA</c> em 0x100: já é binário;</item>
    /// <item>desentrelaçado em blocos de 16 KB (SMD) com <c>SEGA</c> em 0x100: é o SMD;</item>
    /// <item>desentrelaçado pelas metades (MGD) com <c>SEGA</c> em 0x100: é o MGD;</item>
    /// <item>sem <c>SEGA</c> em lugar nenhum: com cabeçalho tirado, assume SMD (como o Genesis Plus GX); senão, como está.</item>
    /// </list>
    /// </summary>
    public static byte[] BinarioMd(ReadOnlySpan<byte> arquivo)
    {
        var comCabecalho = arquivo.Length > TamanhoCopiadoraSnes && arquivo.Length % BlocoSmd == TamanhoCopiadoraSnes && !TemSega(arquivo);
        var corpo = comCabecalho ? arquivo[TamanhoCopiadoraSnes..] : arquivo;
        if (TemSega(corpo))
        {
            return corpo.ToArray();
        }
        if (corpo.Length >= BlocoSmd && corpo.Length % BlocoSmd == 0)
        {
            var smd = DesentrelacarSmd(corpo);
            if (TemSega(smd) || comCabecalho)
            {
                return smd;
            }
        }
        if (corpo.Length % 2 == 0 && corpo.Length >= 0x200)
        {
            var mgd = DesentrelacarMgd(corpo);
            if (TemSega(mgd))
            {
                return mgd;
            }
        }
        return corpo.ToArray();
    }

    /// <summary>Super Magic Drive: em cada bloco de 16 KB, os primeiros 8 KB são os bytes ímpares e os outros 8 KB os pares.</summary>
    public static byte[] DesentrelacarSmd(ReadOnlySpan<byte> corpo)
    {
        var saida = new byte[corpo.Length];
        const int Metade = BlocoSmd / 2;
        for (var b = 0; b + BlocoSmd <= corpo.Length; b += BlocoSmd)
        {
            for (var i = 0; i < Metade; i++)
            {
                saida[b + (i * 2)] = corpo[b + Metade + i];
                saida[b + (i * 2) + 1] = corpo[b + i];
            }
        }
        return saida;
    }

    /// <summary>Multi Game Doctor: a 1ª metade do arquivo são os bytes ímpares e a 2ª os pares.</summary>
    public static byte[] DesentrelacarMgd(ReadOnlySpan<byte> corpo)
    {
        var saida = new byte[corpo.Length];
        var metade = corpo.Length / 2;
        for (var i = 0; i < metade; i++)
        {
            saida[i * 2] = corpo[metade + i];
            saida[(i * 2) + 1] = corpo[i];
        }
        return saida;
    }

    /// <summary><c>SEGA</c> no começo do cabeçalho do cartucho (0x100–0x10F: alguns jogos põem um espaço antes).</summary>
    public static bool TemSega(ReadOnlySpan<byte> rom) =>
        rom.Length >= 0x110 && rom.Slice(0x100, 0x10).IndexOf("SEGA"u8) is >= 0 and <= 1;

    private static (uint Crc, long Tamanho) CalcularMd(Stream fluxo, int tamanho, CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(tamanho);
        try
        {
            var lidos = 0;
            int n;
            while (lidos < tamanho && (n = fluxo.Read(buffer, lidos, Math.Min(TamanhoBloco, tamanho - lidos))) > 0)
            {
                ct.ThrowIfCancellationRequested();
                lidos += n;
            }
            var binario = BinarioMd(buffer.AsSpan(0, lidos));
            return (Crc32.HashToUInt32(binario), binario.Length);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}

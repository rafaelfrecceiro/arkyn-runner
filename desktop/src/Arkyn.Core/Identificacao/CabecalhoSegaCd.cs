// SPDX-License-Identifier: MIT
using System.Text;
using System.Text.RegularExpressions;

namespace Arkyn.Core.Identificacao;

/// <summary>
/// (v21, ADR-025, §6.3, T-175) O setor 0 da trilha 1 de um disco: o Sega CD começa com <c>SEGADISCSYSTEM</c> e traz o
/// serial no cabeçalho, em <c>0x180</c> (<c>GM T-93175 -00</c>), como o cabeçalho do cartucho do Mega Drive. Sem a
/// assinatura, o disco é de PS1 (o padrão de antes). Só leitura (RN-04).
/// </summary>
public static partial class CabecalhoSegaCd
{
    /// <summary>Bytes do início dos dados do setor 0 que a identificação lê (assinatura e serial).</summary>
    public const int BytesLidos = 0x200;

    private const int PosicaoSerial = 0x180;
    private const int TamanhoSerial = 16;

    private static readonly byte[] Assinatura = "SEGADISCSYSTEM"u8.ToArray();

    /// <summary>Formatos de setor de um <c>.bin</c> de CD, com o deslocamento dos dados do usuário (como no PS1).</summary>
    private static readonly (string Modo, int Setor, int Dados)[] Formatos =
    [
        ("MODE1/2352", 2352, 16),
        ("MODE2/2352", 2352, 24),
        ("MODE1/2048", 2048, 0),
        ("MODE2/2336", 2336, 8),
    ];

    /// <summary>O disco é de Sega CD? <paramref name="serial"/> = a chave do serial do cabeçalho, se houver.</summary>
    public static bool Ler(FaixaDados faixa, out string? serial)
    {
        using var fluxo = new FileStream(faixa.Arquivo, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.RandomAccess);
        return Ler(fluxo, faixa.Modo, faixa.InicioSetor, out serial);
    }

    /// <inheritdoc cref="Ler(FaixaDados, out string?)"/>
    /// <param name="imagem">A trilha como um <c>.bin</c> (setores seguidos).</param>
    /// <param name="modo">O modo do <c>.cue</c> (tentado primeiro; os outros formatos depois).</param>
    public static bool Ler(Stream imagem, string modo, long inicioSetor, out string? serial)
    {
        serial = null;
        Span<byte> dados = stackalloc byte[BytesLidos];
        foreach (var formato in Formatos.OrderBy(f => f.Modo == modo ? 0 : 1))
        {
            var posicao = (inicioSetor * formato.Setor) + formato.Dados;
            if (posicao < 0 || posicao + BytesLidos > imagem.Length)
            {
                continue;
            }
            imagem.Position = posicao;
            imagem.ReadExactly(dados);
            if (dados.StartsWith(Assinatura))
            {
                serial = ChaveSerial(Encoding.ASCII.GetString(dados.Slice(PosicaoSerial, TamanhoSerial)));
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// A chave do serial do Sega CD, igual para o cabeçalho e para o DAT Redump (que escreve <c>T-93175</c>,
    /// <c>T-93175-01</c>, <c>G-6031</c> ou só <c>4407</c>): maiúsculas, sem o <c>GM</c> do tipo, sem o <c>MK-</c> dos
    /// títulos da Sega (o DAT só traz os números), sem a revisão no fim (<c>-00</c>, <c>-50</c>), sem zeros à esquerda
    /// num serial só de dígitos e sem separadores. <c>GM T-93175 -00</c> → <c>T93175</c>; <c>GM MK-4407 -00</c> e
    /// <c>GM 00004407-00</c> → <c>4407</c>. Null se não sobrar um serial (3 a 12 letras e dígitos, com algum dígito).
    /// </summary>
    public static string? ChaveSerial(string? bruto)
    {
        if (string.IsNullOrWhiteSpace(bruto))
        {
            return null;
        }
        var s = bruto.Trim().ToUpperInvariant().Replace('_', '-');
        s = Tipo().Replace(s, "");
        // Revisões no fim: um ou mais grupos "-NN" (com espaço antes, no cabeçalho).
        string antes;
        do
        {
            antes = s;
            s = Revisao().Replace(s, "").TrimEnd();
        }
        while (s != antes);
        s = Sega().Replace(s, "");
        var chave = new string([.. s.Where(char.IsAsciiLetterOrDigit)]);
        if (chave.All(char.IsAsciiDigit))
        {
            chave = chave.TrimStart('0');
        }
        return chave.Length is >= 3 and <= 12 && chave.Any(char.IsAsciiDigit) ? chave : null;
    }

    [GeneratedRegex(@"^(?:GM|AI|BR|OS)\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Tipo();

    [GeneratedRegex(@"(?<=\S)\s*-\s*\d{1,2}$", RegexOptions.CultureInvariant)]
    private static partial Regex Revisao();

    [GeneratedRegex(@"^MK\s*-?\s*", RegexOptions.CultureInvariant)]
    private static partial Regex Sega();
}

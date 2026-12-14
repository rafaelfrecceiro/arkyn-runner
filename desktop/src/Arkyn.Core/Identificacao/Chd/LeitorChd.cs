// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Arkyn.Core.Identificacao.Chd;

/// <summary>Primeira faixa de um CD dentro do CHD, no formato que o <see cref="LeitorIsoPs1"/> entende.</summary>
/// <param name="Modo">Como num <c>.cue</c>: <c>MODE2/2352</c>, <c>MODE1/2048</c>...</param>
/// <param name="BytesPorSetor">Bytes do setor guardados em cada quadro de 2448 (2352, 2336 ou 2048).</param>
/// <param name="Quadros">Quadros da faixa no CHD, com a pré-lacuna quando ela está guardada.</param>
/// <param name="InicioSetor">Onde o <c>INDEX 01</c> começa: a pré-lacuna guardada, ou 0.</param>
internal sealed record FaixaChd(string Modo, int BytesPorSetor, long Quadros, long InicioSetor);

/// <summary>(v21, T-175) Um CHD de Sega CD, com a chave do serial do cabeçalho (<see cref="CabecalhoSegaCd.ChaveSerial"/>).</summary>
public sealed record DiscoSegaCd(string? Serial);

/// <summary>
/// Lê o serial de PlayStation no <c>SYSTEM.CNF</c> de um CHD v5. Em CDs, usa a primeira faixa de dados indicada
/// pelos metadados <c>CHT2</c> ou <c>CHTR</c>. Em DVDs de PS2, usa os setores de 2048 bytes.
/// </summary>
public static partial class LeitorChd
{
    /// <summary>
    /// Serial normalizado (<c>SLUS00594</c>), ou null quando o CHD não tem <c>SYSTEM.CNF</c> legível, está
    /// corrompido ou usa o que este leitor não lê (versão 3/4 ou CHD com pai). Erro de E/S ao abrir o
    /// arquivo (preso, sem permissão) sobe, como no resto da varredura.
    /// </summary>
    public static string? LerSerial(string caminho)
    {
        using var fluxo = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.RandomAccess);
        return LerSerial(fluxo);
    }

    /// <inheritdoc cref="LerSerial(string)"/>
    public static string? LerSerial(Stream fluxo) => LerPlayStation(fluxo, permitePs2: false).Serial;

    internal static (bool Ps2, string? Serial) LerPlayStation(string caminho, bool permitePs2)
    {
        using var fluxo = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.RandomAccess);
        return LerPlayStation(fluxo, permitePs2);
    }

    private static (bool Ps2, string? Serial) LerPlayStation(Stream fluxo, bool permitePs2)
    {
        try
        {
            var chd = ArquivoChd.Abrir(fluxo);
            const int setorDvd = 2048;
            var dvd = chd.BytesPorUnidade == setorDvd;
            var faixa = permitePs2 && dvd
                ? new FaixaChd("MODE1/2048", setorDvd, chd.BytesLogicos / setorDvd, 0)
                : PrimeiraFaixa(chd);
            if (faixa is null)
            {
                return default;
            }
            using var vista = new VistaFaixa(chd, faixa);
            if (permitePs2 && LeitorIsoPs1.LerSerial(vista, faixa.Modo, faixa.InicioSetor, "BOOT2") is { } serial)
            {
                return (true, serial);
            }
            return (false, dvd ? null : LeitorIsoPs1.LerSerial(vista, faixa.Modo, faixa.InicioSetor));
        }
        catch (Exception e) when (ArquivoRuim(e))
        {
            return default;
        }
    }

    /// <summary>
    /// (v21, T-175) O CHD é de Sega CD (<c>SEGADISCSYSTEM</c> no setor 0 da trilha 1, <see cref="CabecalhoSegaCd"/>)? Com o
    /// serial do cabeçalho, se houver. Null quando não é, ou quando o CHD não é legível por este leitor (segue PS1).
    /// </summary>
    public static DiscoSegaCd? LerSegaCd(string caminho)
    {
        using var fluxo = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.RandomAccess);
        return LerSegaCd(fluxo);
    }

    /// <inheritdoc cref="LerSegaCd(string)"/>
    public static DiscoSegaCd? LerSegaCd(Stream fluxo)
    {
        try
        {
            var chd = ArquivoChd.Abrir(fluxo);
            if (PrimeiraFaixa(chd) is not { } faixa)
            {
                return null;
            }
            using var vista = new VistaFaixa(chd, faixa);
            return CabecalhoSegaCd.Ler(vista, faixa.Modo, faixa.InicioSetor, out var serial) ? new DiscoSegaCd(serial) : null;
        }
        catch (Exception e) when (ArquivoRuim(e))
        {
            return null;
        }
    }

    /// <summary>
    /// Arquivo malformado (qualquer exceção da leitura do formato e dos descompressores), e não falha do disco: essa
    /// sobe e a varredura tenta de novo na próxima vez.
    /// </summary>
    private static bool ArquivoRuim(Exception e) =>
        e is not (OutOfMemoryException or OperationCanceledException) && (e is not IOException || e is EndOfStreamException);

    /// <summary>A trilha 1, se for de dados; os quadros dela começam no quadro 0 do CHD.</summary>
    internal static FaixaChd? PrimeiraFaixa(ArquivoChd chd)
    {
        foreach (var (etiqueta, dados) in chd.Metadados())
        {
            if (etiqueta is not ("CHT2" or "CHTR"))
            {
                continue;
            }
            var texto = Encoding.ASCII.GetString(dados).TrimEnd('\0');
            var m = Trilha().Match(texto);
            if (!m.Success || m.Groups["trilha"].Value != "1")
            {
                continue;
            }
            var (modo, bytes) = m.Groups["tipo"].Value switch
            {
                "MODE2_RAW" => ("MODE2/2352", 2352),
                "MODE1_RAW" => ("MODE1/2352", 2352),
                "MODE2" or "MODE2_FORM_MIX" => ("MODE2/2336", 2336),
                "MODE1" or "MODE2_FORM1" => ("MODE1/2048", 2048),
                _ => (null, 0), // AUDIO, MODE2_FORM2: sem ISO 9660
            };
            if (modo is null)
            {
                return null;
            }
            var quadros = long.Parse(m.Groups["quadros"].Value, CultureInfo.InvariantCulture);
            // A pré-lacuna só ocupa quadros no CHD quando o tipo dela começa com V ("guardada no arquivo").
            var preLacuna = m.Groups["pgtipo"].Value.StartsWith('V')
                ? long.Parse(m.Groups["pregap"].Value, CultureInfo.InvariantCulture)
                : 0;
            return new FaixaChd(modo, bytes, quadros, preLacuna);
        }
        return null;
    }

    [GeneratedRegex(@"TRACK:(?<trilha>\d+) TYPE:(?<tipo>\S+) SUBTYPE:\S+ FRAMES:(?<quadros>\d+)(?: PREGAP:(?<pregap>\d+) PGTYPE:(?<pgtipo>\S+))?", RegexOptions.CultureInvariant)]
    private static partial Regex Trilha();

    /// <summary>A faixa como um <c>.bin</c>: setores de <see cref="FaixaChd.BytesPorSetor"/> seguidos, sem o subcódigo.</summary>
    private sealed class VistaFaixa(ArquivoChd chd, FaixaChd faixa) : Stream
    {
        private readonly long _quadros = Math.Min(faixa.Quadros, chd.BytesLogicos / chd.BytesPorUnidade);
        private long _posicao;

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => _quadros * faixa.BytesPorSetor;

        public override long Position
        {
            get => _posicao;
            set => _posicao = value;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var lidos = 0;
            while (lidos < buffer.Length && _posicao < Length)
            {
                var quadro = _posicao / faixa.BytesPorSetor;
                var dentro = (int)(_posicao % faixa.BytesPorSetor);
                var parte = (int)Math.Min(buffer.Length - lidos, faixa.BytesPorSetor - dentro);
                chd.Ler((quadro * chd.BytesPorUnidade) + dentro, buffer.Slice(lidos, parte));
                lidos += parte;
                _posicao += parte;
            }
            return lidos;
        }

        public override long Seek(long offset, SeekOrigin origin) => _posicao = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _posicao + offset,
            _ => Length + offset,
        };

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

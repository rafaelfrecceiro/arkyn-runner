// SPDX-License-Identifier: MIT
using System.Buffers.Binary;
using System.Text;

namespace Arkyn.Core.Identificacao;

/// <summary>
/// Serial de um disco de PS1 lido do <c>SYSTEM.CNF</c> (linha <c>BOOT = cdrom:\SLUS_005.94;1</c>) no ISO 9660 da
/// faixa de dados (ADR-007). Lê só o necessário: o descritor primário (setor 16), a pasta raiz e o próprio
/// <c>SYSTEM.CNF</c>, sempre com <see cref="FileAccess.Read"/>.
/// </summary>
public static class LeitorIsoPs1
{
    private const int DadosPorSetor = 2048;
    private const int SetorDescritor = 16;
    private const int TetoPastaRaiz = 64 * 1024;
    private const int TetoSystemCnf = 16 * 1024;

    /// <summary>Formatos de setor tentados: o do <c>.cue</c> primeiro, depois os outros (há <c>.cue</c> com o modo errado).</summary>
    private static readonly (string Modo, int Setor, int Dados)[] Formatos =
    [
        ("MODE2/2352", 2352, 24),
        ("MODE1/2352", 2352, 16),
        ("MODE1/2048", 2048, 0),
        ("MODE2/2336", 2336, 8),
    ];

    /// <summary>Serial normalizado (<c>SLUS00594</c>, ver <see cref="Normalizacao.ChaveSerial"/>), ou null sem <c>SYSTEM.CNF</c> legível.</summary>
    public static string? LerSerial(FaixaDados faixa)
    {
        using var fluxo = new FileStream(faixa.Arquivo, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.RandomAccess);
        return LerSerial(fluxo, faixa.Modo, faixa.InicioSetor);
    }

    public static string? LerSerial(Stream imagem, string modo, long inicioSetor) =>
        LerSerial(imagem, modo, inicioSetor, "BOOT");

    internal static string? LerSerial(Stream imagem, string modo, long inicioSetor, string chaveBoot)
    {
        foreach (var formato in Formatos.OrderBy(f => f.Modo == modo ? 0 : 1))
        {
            var leitor = new Leitor(imagem, formato.Setor, formato.Dados, inicioSetor);
            var descritor = leitor.Setor(SetorDescritor);
            if (descritor is null || descritor[0] != 1 || Encoding.ASCII.GetString(descritor, 1, 5) != "CD001")
            {
                continue;
            }
            var texto = LerArquivo(descritor, leitor.Extensao, ["SYSTEM.CNF"], TetoSystemCnf);
            return texto is null ? null : SerialDoBoot(Encoding.ASCII.GetString(texto), chaveBoot);
        }
        return null;
    }

    /// <summary>A linha <c>BOOT</c> do <c>SYSTEM.CNF</c> → serial normalizado. <c>cdrom:\SLUS_005.94;1</c> → <c>SLUS00594</c>.</summary>
    public static string? SerialDoBoot(string systemCnf) => SerialDoBoot(systemCnf, "BOOT");

    private static string? SerialDoBoot(string systemCnf, string chaveBoot)
    {
        foreach (var bruta in systemCnf.Split('\n'))
        {
            var linha = bruta.Trim();
            var igual = linha.IndexOf('=');
            if (igual < 0 || !linha[..igual].Trim().Equals(chaveBoot, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            var valor = linha[(igual + 1)..].Trim();
            var corte = valor.LastIndexOfAny(['\\', '/', ':']);
            return Normalizacao.ChaveSerial(valor[(corte + 1)..]);
        }
        return null;
    }

    // ISO 9660 é comum aos discos de PS1 e PSP. O chamador fornece a leitura de setores de seu formato.
    internal static byte[]? LerArquivo(
        byte[] descritor, Func<long, int, byte[]?> ler, string[] caminho, int limite)
    {
        if (descritor.Length != DadosPorSetor || descritor[0] != 1
            || !descritor.AsSpan(1, 5).SequenceEqual("CD001"u8)
            || descritor[156] < 34)
        {
            return null;
        }
        var raiz = descritor.AsSpan(156, 34);
        var extensao = (Lba: Lba(raiz), Tamanho: TamanhoDe(raiz));
        foreach (var nome in caminho)
        {
            var pasta = ler(extensao.Lba, Math.Min(extensao.Tamanho, TetoPastaRaiz));
            if (pasta is null || AcharArquivo(pasta, nome) is not { } registro)
            {
                return null;
            }
            extensao = registro;
        }
        return ler(extensao.Lba, Math.Min(extensao.Tamanho, limite));
    }

    private static long Lba(ReadOnlySpan<byte> registro) => BinaryPrimitives.ReadUInt32LittleEndian(registro[2..]);

    private static int TamanhoDe(ReadOnlySpan<byte> registro) =>
        (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(registro[10..]), int.MaxValue);

    private static (long Lba, int Tamanho)? AcharArquivo(byte[] pasta, string nome)
    {
        var i = 0;
        while (i < pasta.Length)
        {
            int tamanho = pasta[i];
            if (tamanho == 0)
            {
                // Registros não atravessam setores: o resto do setor fica zerado.
                i = ((i / DadosPorSetor) + 1) * DadosPorSetor;
                continue;
            }
            if (tamanho < 34 || i + tamanho > pasta.Length)
            {
                return null;
            }
            var registro = pasta.AsSpan(i, tamanho);
            int tamanhoNome = registro[32];
            if (33 + tamanhoNome <= tamanho)
            {
                var id = Encoding.ASCII.GetString(registro.Slice(33, tamanhoNome));
                var semVersao = id.Split(';')[0];
                if (semVersao.Equals(nome, StringComparison.OrdinalIgnoreCase))
                {
                    return (Lba(registro), TamanhoDe(registro));
                }
            }
            i += tamanho;
        }
        return null;
    }

    /// <summary>Lê os 2048 bytes de dados de cada setor, seja qual for o formato bruto da imagem.</summary>
    private sealed class Leitor(Stream imagem, int tamanhoSetor, int deslocamentoDados, long inicioSetor)
    {
        public byte[]? Setor(long lba) => Extensao(lba, DadosPorSetor);

        public byte[]? Extensao(long lba, int tamanho)
        {
            if (tamanho <= 0)
            {
                return null;
            }
            var saida = new byte[tamanho];
            var feitos = 0;
            for (var setor = lba; feitos < tamanho; setor++)
            {
                var posicao = ((inicioSetor + setor) * tamanhoSetor) + deslocamentoDados;
                if (posicao < 0 || posicao + DadosPorSetor > imagem.Length)
                {
                    return null;
                }
                imagem.Position = posicao;
                var parte = Math.Min(DadosPorSetor, tamanho - feitos);
                imagem.ReadExactly(saida, feitos, parte);
                feitos += parte;
            }
            return saida;
        }
    }
}

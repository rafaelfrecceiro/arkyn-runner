// SPDX-License-Identifier: MIT
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Core.Slots;

namespace Arkyn.Core.Catalogo;

/// <summary>
/// <c>bios.importar</c> (§7.1 v9, U-04, T-143): confere o MD5 de um arquivo escolhido pelo dono contra o <c>bios[]</c>
/// do sistema no catálogo e, se bater, copia para a pasta de BIOS com o nome que o catálogo espera, de forma atômica.
/// </summary>
/// <remarks>
/// O app nunca fornece nem baixa BIOS (§9): só copia o que o dono escolheu. Os bytes são lidos uma vez para a memória
/// (nenhuma BIOS do catálogo passa de 4 MB; acima de <see cref="ConferenciaBios.TamanhoMaximo"/> nem é lido), e o MD5
/// conferido é o dos mesmos bytes gravados: trocar o arquivo de origem no meio não passa uma BIOS errada. A gravação
/// é a dos saves (<see cref="GravacaoAtomica"/>: <c>.tmp</c> ao lado, para o disco e troca), então a pasta nunca fica
/// com meia BIOS; o <c>.tmp</c> que sobrar de uma falha é apagado. Uma importação por vez (o <c>.tmp</c> é por nome).
/// </remarks>
public sealed class ImportadorBios(ConferenciaBios conferencia)
{
    private readonly Lock _um = new();

    /// <summary>Importa e devolve a entrada do catálogo que casou (o nome gravado é o <c>Arquivo</c> dela).</summary>
    /// <exception cref="ErroPonte">
    /// <c>NAO_ENCONTRADO</c> (o arquivo não existe); <c>INVALIDO</c> (MD5 desconhecido, com <c>detalhe.esperado</c>; ou
    /// caminho malformado, sistema sem BIOS, arquivo que o Windows não deixa ler ou pasta de BIOS sem gravação);
    /// <c>DISCO_CHEIO</c>.
    /// </exception>
    public BiosCatalogo Importar(SistemaCatalogo sistema, string caminho)
    {
        var origem = Origem(caminho);
        var bytes = Ler(origem);
        var md5 = Md5(bytes);
        var casou = sistema.Bios.FirstOrDefault(b => b.Md5.Contains(md5, StringComparer.OrdinalIgnoreCase))
            ?? throw Desconhecida(sistema);

        var pasta = conferencia.Pasta;
        if (string.IsNullOrWhiteSpace(pasta) || !Path.IsPathFullyQualified(pasta))
        {
            throw new ErroPonte(CodigoErro.Invalido, "Escolha a pasta de BIOS nas configurações antes de importar.");
        }
        var destino = Path.Combine(pasta, casou.Arquivo);
        lock (_um)
        {
            try
            {
                GravacaoAtomica.Gravar(destino, bytes);
            }
            catch (IOException e) when (GravacaoAtomica.DiscoCheio(e))
            {
                ApagarTemporario(destino);
                throw new ErroPonte(CodigoErro.DiscoCheio, "O disco está cheio: não deu para copiar a BIOS.");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                ApagarTemporario(destino);
                throw new ErroPonte(CodigoErro.Invalido,
                    "Não deu para gravar na pasta de BIOS. Feche o jogo, confira a pasta nas configurações e tente de novo.");
            }
            finally
            {
                conferencia.Esquecer(destino);
            }
        }
        return casou;
    }

    /// <summary>
    /// <c>detalhe.esperado</c> do MD5 desconhecido: as BIOS obrigatórias do sistema (o que falta para abrir); num
    /// sistema de BIOS só opcionais, todas.
    /// </summary>
    public static IReadOnlyList<string> Esperado(SistemaCatalogo sistema) =>
        [.. (sistema.ExigeBios ? sistema.Bios.Where(b => b.Obrigatoria) : sistema.Bios).Select(b => b.Arquivo)];

    private static ErroPonte Desconhecida(SistemaCatalogo sistema)
    {
        var esperado = new JsonArray([.. Esperado(sistema).Select(a => JsonValue.Create(a))]);
        var mensagem = sistema.Bios.Count == 0
            ? $"O {sistema.Nome} não usa BIOS."
            : $"Esse arquivo não é uma BIOS do {sistema.Nome} que o Arkyn conheça.";
        return new ErroPonte(CodigoErro.Invalido, mensagem, new JsonObject { ["esperado"] = esperado });
    }

    private static FileInfo Origem(string caminho)
    {
        if (string.IsNullOrWhiteSpace(caminho) || !Path.IsPathFullyQualified(caminho))
        {
            throw new ErroPonte(CodigoErro.Invalido, "Escolha o arquivo pelo caminho completo.");
        }
        try
        {
            var arquivo = new FileInfo(Path.GetFullPath(caminho));
            return arquivo.Exists ? arquivo : throw new ErroPonte(CodigoErro.NaoEncontrado, "Esse arquivo não existe mais.");
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new ErroPonte(CodigoErro.Invalido, "Esse caminho de arquivo não é válido.");
        }
    }

    /// <summary>Os bytes do arquivo, ou vazio quando ele passa do tamanho de qualquer BIOS (o MD5 não vai bater).</summary>
    private static byte[] Ler(FileInfo origem)
    {
        try
        {
            if (origem.Length > ConferenciaBios.TamanhoMaximo)
            {
                return [];
            }
            using var fluxo = new FileStream(origem.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var bytes = new byte[fluxo.Length];
            fluxo.ReadExactly(bytes);
            return bytes;
        }
        catch (FileNotFoundException)
        {
            throw new ErroPonte(CodigoErro.NaoEncontrado, "Esse arquivo não existe mais.");
        }
        catch (DirectoryNotFoundException)
        {
            throw new ErroPonte(CodigoErro.NaoEncontrado, "Esse arquivo não existe mais.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ErroPonte(CodigoErro.Invalido, "O Windows não deixa o Arkyn ler esse arquivo agora.");
        }
    }

    // MD5 aqui não é segurança: é a identidade que o catálogo (e o mundo dos emuladores) usa para cada BIOS.
#pragma warning disable CA5351
    private static string Md5(byte[] bytes) => Convert.ToHexStringLower(MD5.HashData(bytes));
#pragma warning restore CA5351

    private static void ApagarTemporario(string destino)
    {
        try
        {
            File.Delete(destino + ".tmp");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Preso ou sem permissão: o próximo import sobrescreve (o .tmp é ignorado pela conferência).
        }
    }
}

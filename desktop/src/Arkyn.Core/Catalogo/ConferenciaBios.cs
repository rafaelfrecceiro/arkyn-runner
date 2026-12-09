// SPDX-License-Identifier: MIT
using System.Collections.Concurrent;
using System.Security.Cryptography;
using Arkyn.Core.Contrato.Ponte;

namespace Arkyn.Core.Catalogo;

/// <summary>Onde o dono põe as BIOS (§4.1). Lido a cada conferência: a pasta pode mudar nas configurações.</summary>
public interface IPastaBios
{
    string Caminho { get; }
}

/// <summary>Pasta de BIOS fixa (a padrão, <c>Saved Games\Arkyn\bios</c>, até o <c>config.pastaBios</c>; e os testes).</summary>
public sealed record PastaBiosFixa(string Caminho) : IPastaBios;

/// <summary>A BIOS obrigatória que impede o jogo de abrir.</summary>
/// <param name="Arquivo">O nome que o catálogo espera (<c>scph5501.bin</c>), que vai em <c>detalhe.arquivo</c>.</param>
/// <param name="Diferente">O arquivo está na pasta, mas o MD5 não é nenhum dos aceitos (cópia errada ou corrompida).</param>
public sealed record BiosFaltando(string Arquivo, bool Diferente);

/// <summary>
/// Conferência das BIOS pelo MD5 do catálogo (RN-06, T-037): um arquivo só conta como presente se está na pasta com
/// o nome do <c>bios[]</c> e o MD5 bate com um dos aceitos. Serve ao <c>Sistema.bios</c> do <c>biblioteca.listar</c> e
/// ao <c>BIOS_AUSENTE</c> do <c>jogo.abrir</c>, com a mesma regra.
/// </summary>
/// <remarks>
/// O app nunca fornece nem baixa BIOS (§9): aqui só se lê o que o dono pôs. O MD5 de cada arquivo fica em memória
/// pela chave caminho + tamanho + data de gravação, então listar a biblioteca de novo não relê nada; trocar o arquivo
/// muda a data e força a releitura. Arquivo maior que <see cref="TamanhoMaximo"/> nem é lido (nenhuma BIOS do
/// catálogo passa de 4 MB). Arquivo ilegível (preso, sem permissão) conta como ausente.
/// </remarks>
public sealed class ConferenciaBios(IPastaBios pasta)
{
    public const long TamanhoMaximo = 16 * 1024 * 1024;

    private readonly ConcurrentDictionary<string, (long Tamanho, DateTime GravadoEm, string Md5)> _md5s =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A pasta conferida agora (vai também no pedido do Runner, <c>pastas.sistema</c>).</summary>
    public string Pasta => pasta.Caminho;

    /// <summary>
    /// <c>Sistema.bios</c> (§7.1): cada arquivo do catálogo com <c>ok</c> pelo MD5; <c>ok</c> do sistema = todas as
    /// obrigatórias certas (sistema que não exige nenhuma é sempre ok).
    /// </summary>
    public BiosSistema Estado(SistemaCatalogo sistema)
    {
        var pastaAgora = Pasta;
        var arquivos = sistema.Bios.Select(b => new ArquivoBios(b.Arquivo, Situacao(b, pastaAgora) == SituacaoBios.Certa, b.Obrigatoria)).ToList();
        return new BiosSistema(sistema.ExigeBios, arquivos.All(a => a.Ok || !a.Obrigatoria), arquivos);
    }

    /// <summary>
    /// A primeira BIOS exigida ausente ou diferente, ou nulo se o jogo pode abrir. (v21, T-176) Com
    /// <paramref name="regiaoJogo"/>, as BIOS por região valem pela do jogo (<see cref="SistemaCatalogo.BiosExigidas"/>):
    /// um disco europeu de Sega CD pede a <c>bios_CD_E.bin</c>.
    /// </summary>
    public BiosFaltando? PrimeiraFaltando(SistemaCatalogo sistema, string? regiaoJogo = null)
    {
        var pastaAgora = Pasta;
        foreach (var bios in sistema.BiosExigidas(regiaoJogo))
        {
            var situacao = Situacao(bios, pastaAgora);
            if (situacao != SituacaoBios.Certa)
            {
                return new BiosFaltando(bios.Arquivo, situacao == SituacaoBios.Diferente);
            }
        }
        return null;
    }

    /// <summary>
    /// (v21, §6.3, T-177) O <c>nucleo.opcoes</c> do pedido: as do catálogo mais o <c>opcaoSemArquivo</c> de cada BIOS que não
    /// está certa na pasta (no 5200 sem <c>5200.rom</c>, <c>a5200_bios = internal</c>; com ela, o padrão do núcleo).
    /// </summary>
    public IReadOnlyDictionary<string, string> OpcoesDoNucleo(SistemaCatalogo sistema)
    {
        var pastaAgora = Pasta;
        var semArquivo = sistema.Bios.Where(b => b.OpcaoSemArquivo is not null && Situacao(b, pastaAgora) != SituacaoBios.Certa).ToList();
        if (semArquivo.Count == 0)
        {
            return sistema.Nucleo.Opcoes;
        }
        var opcoes = new Dictionary<string, string>(sistema.Nucleo.Opcoes, StringComparer.Ordinal);
        foreach (var (chave, valor) in semArquivo.SelectMany(b => b.OpcaoSemArquivo!))
        {
            opcoes[chave] = valor;
        }
        return opcoes;
    }

    /// <summary>
    /// Esquece o MD5 guardado de um arquivo (T-143: o <c>bios.importar</c> acabou de trocá-lo). A data de gravação já
    /// mudaria a chave, mas não dependemos da resolução do relógio do disco.
    /// </summary>
    public void Esquecer(string caminho) => _md5s.TryRemove(Path.GetFullPath(caminho), out _);

    private SituacaoBios Situacao(BiosCatalogo bios, string pastaAgora)
    {
        if (string.IsNullOrWhiteSpace(pastaAgora))
        {
            return SituacaoBios.Ausente;
        }
        try
        {
            var arquivo = new FileInfo(Path.Combine(pastaAgora, bios.Arquivo));
            if (!arquivo.Exists)
            {
                return SituacaoBios.Ausente;
            }
            if (arquivo.Length > TamanhoMaximo)
            {
                return SituacaoBios.Diferente;
            }
            var md5 = Md5(arquivo);
            return bios.Md5.Contains(md5, StringComparer.OrdinalIgnoreCase) ? SituacaoBios.Certa : SituacaoBios.Diferente;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return SituacaoBios.Ausente;
        }
    }

    private string Md5(FileInfo arquivo)
    {
        var gravadoEm = arquivo.LastWriteTimeUtc;
        if (_md5s.TryGetValue(arquivo.FullName, out var guardado) && guardado.Tamanho == arquivo.Length && guardado.GravadoEm == gravadoEm)
        {
            return guardado.Md5;
        }
        using var fluxo = new FileStream(arquivo.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        // MD5 aqui não é segurança: é a identidade que o catálogo (e o mundo dos emuladores) usa para cada BIOS.
#pragma warning disable CA5351
        var md5 = Convert.ToHexStringLower(MD5.HashData(fluxo));
#pragma warning restore CA5351
        _md5s[arquivo.FullName] = (arquivo.Length, gravadoEm, md5);
        return md5;
    }

    private enum SituacaoBios { Ausente, Diferente, Certa }
}

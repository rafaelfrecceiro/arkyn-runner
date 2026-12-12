// SPDX-License-Identifier: MIT
using System.Globalization;
using Arkyn.Core.Contrato.Ponte;
using TipoIdentificacao = Arkyn.Core.Contrato.Ponte.Identificacao;

namespace Arkyn.Core.Identificacao;

/// <summary>Resultado da identificação: o que vai para a linha do <c>jogo</c>.</summary>
/// <param name="Crc32">8 dígitos hexadecimais minúsculos (cartuchos).</param>
/// <param name="Serial">Forma do DAT, com hífen (<c>SLUS-00594</c>).</param>
/// <param name="Metadados">(T-110) Ano, gênero (normalizado), desenvolvedora e jogadores do <c>metadat</c> do jogo
/// achado no índice; nulo se o índice não diz nada (ou o jogo não foi achado).</param>
public sealed record JogoIdentificado(
    SistemaId Sistema,
    string Chave,
    string Nome,
    string? Regiao,
    TipoIdentificacao Identificacao,
    string? Crc32,
    string? Serial,
    MetadadosDat? Metadados = null);

/// <summary>
/// Identificação offline (ADR-007), sem tocar no disco: recebe a <see cref="ImpressaoRom"/> e consulta o índice
/// dos DATs. Ordem: <c>crc32+tamanho</c> (cartucho) ou serial (disco); senão o nome do arquivo comparado com o
/// DAT; senão o nome do arquivo limpo, com identificação <c>nao</c>.
/// </summary>
public sealed class Identificador(IndiceIdentificacao indice)
{
    /// <summary>(v21, §6.3) Os sistemas do <c>.bin</c> de cartucho, na ordem em que o CRC é procurado.</summary>
    private static readonly SistemaId[] BinAmbiguo = [SistemaId.Md, SistemaId.A2600, SistemaId.A5200];

    /// <param name="caminho">Caminho do arquivo do jogo (o nome dele é o plano B).</param>
    /// <returns>null se a impressão diz que o arquivo não é jogo.</returns>
    public JogoIdentificado? Identificar(ImpressaoRom impressao, string caminho)
    {
        if (impressao.Sistema is not { } sistema)
        {
            return null;
        }
        var nomeArquivo = Path.GetFileName(caminho);
        var semExtensao = Path.GetFileNameWithoutExtension(caminho);

        if (sistema is SistemaId.Arcade or SistemaId.Mame)
        {
            var baseArcade = sistema == SistemaId.Mame ? BaseArcade.Mame : BaseArcade.Fbneo;
            var set = indice.PorSetArcade(baseArcade, impressao.Serial ?? semExtensao);
            var confirmado = impressao.Serial is not null && set is not null;
            var nomeSet = set?.Nome ?? semExtensao;
            var chave = ChaveJogo.SetArcade(nomeSet);
            var ano = int.TryParse(set?.Ano, NumberStyles.None, CultureInfo.InvariantCulture, out var lido) ? lido : (int?)null;
            return new(sistema, chave, set?.Descricao ?? NomeLimpo(semExtensao), null,
                confirmado ? TipoIdentificacao.Dat : TipoIdentificacao.Nao, null, null,
                set is null ? null : new MetadadosDat(ano, null, set.Fabricante, null));
        }

        if (impressao.Crc32 is { } crc)
        {
            var crcTexto = crc.ToString("x8", CultureInfo.InvariantCulture);
            var chave = ChaveJogo.Cartucho(crc);
            var porCrc = indice.PorCrc(crc, impressao.TamanhoConteudo, sistema);
            // .bin é ambíguo por natureza (ADR-007; v21, §6.3): sem achar no sistema que o conteúdo sugeriu, o CRC nos
            // DATs do Mega Drive, do Atari 2600 e do 5200 decide (o .bin solto ou dentro do zip) e, por fim, em qualquer
            // DAT (um .bin de Master System, como antes).
            if (porCrc is null && BinAmbiguo.Contains(sistema) && Path.GetExtension(caminho).ToLowerInvariant() is ".bin" or ".zip")
            {
                porCrc = BinAmbiguo.Where(s => s != sistema).Select(s => indice.PorCrc(crc, impressao.TamanhoConteudo, s)).FirstOrDefault(i => i is not null)
                    ?? (Path.GetExtension(caminho).Equals(".bin", StringComparison.OrdinalIgnoreCase) ? indice.PorCrc(crc, impressao.TamanhoConteudo) : null);
            }
            if (porCrc is not null)
            {
                return new(porCrc.Sistema, chave, porCrc.Nome, porCrc.Regiao, TipoIdentificacao.Dat, crcTexto, null, porCrc.Metadados);
            }
            return PorNome(sistema, semExtensao, chave, crcTexto, null);
        }

        // Disco.
        if (impressao.Serial is { } serial)
        {
            var disco = Path.GetExtension(caminho).Equals(".m3u", StringComparison.OrdinalIgnoreCase)
                ? null
                : ChaveJogo.NumeroDoDisco(nomeArquivo);
            var chave = ChaveJogo.Disco(serial, disco);
            var serialTexto = ChaveJogo.SerialComHifen(serial);
            if (indice.PorSerial(serial, sistema) is { } porSerial)
            {
                return new(sistema, chave, porSerial.Nome, porSerial.Regiao, TipoIdentificacao.Serial, null, porSerial.Serial ?? serialTexto, porSerial.Metadados);
            }
            return PorNome(sistema, semExtensao, chave, null, serialTexto);
        }
        return PorNome(sistema, semExtensao, ChaveJogo.SemSerial(nomeArquivo, impressao.TamanhoConteudo), null, null);
    }

    /// <summary>Nome do arquivo para exibir: sem extensão, sem grupos entre parênteses e com espaço no lugar de <c>_</c>.</summary>
    public static string NomeLimpo(string nomeSemExtensao)
    {
        var nome = Normalizacao.NomeExibicao(nomeSemExtensao.Replace('_', ' '));
        return nome.Length == 0 ? nomeSemExtensao : nome;
    }

    private JogoIdentificado PorNome(SistemaId sistema, string semExtensao, string chave, string? crc, string? serial) =>
        indice.PorNome(sistema, semExtensao) is { } porNome
            // Disco achado pelo nome guarda o serial do DAT; a chave continua a do que foi lido (§4.2).
            ? new(sistema, chave, porNome.Nome, porNome.Regiao, TipoIdentificacao.Nome, crc, serial ?? (crc is null ? porNome.Serial : null), porNome.Metadados)
            : new(sistema, chave, NomeLimpo(semExtensao), null, TipoIdentificacao.Nao, crc, serial);
}

// SPDX-License-Identifier: GPL-2.0-or-later
using System.Globalization;
using System.Text;
using Arkyn.Runner.Diagnostico.Entrada;

namespace Arkyn.Runner.Diagnostico.Hid;

/// <summary>
/// O arquivo que o dono manda de volta (T-091): cabeçalho com as coleções, uma linha por passo do roteiro, por
/// relatório HID que mudou e por evento da SDL e do Raw Input, todas com os segundos desde o início, e o resumo por
/// passo no fim. Gravado em <c>%LOCALAPPDATA%\Arkyn\logs\diagnostico-hid-AAAAMMDD-HHMMSS.txt</c>, a cada quadro
/// (se o programa cair no meio, o que já foi visto fica).
/// </summary>
internal sealed class ArquivoHid : IDisposable
{
    /// <summary>Teto de linhas de HID (um controle com ruído nas alavancas não enche o disco).</summary>
    public const int MaxLinhasHid = 200_000;

    private readonly StreamWriter _w;
    private int _linhasHid;

    public ArquivoHid(string caminho)
    {
        Caminho = Path.GetFullPath(caminho);
        Directory.CreateDirectory(Path.GetDirectoryName(Caminho)!);
        _w = new StreamWriter(Caminho, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    public string Caminho { get; }

    public static string CaminhoPadrao(DateTime agora) =>
        Path.Combine(Log.PastaPadrao, $"diagnostico-hid-{agora.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.txt");

    public void Cabecalho(string versao, ushort vid, IReadOnlyList<(ColecaoHid Colecao, string Situacao)> colecoes, IEnumerable<string> rawInput)
    {
        Linha($"# Arkyn · diagnóstico HID (T-091) · só leitura: nada é escrito no aparelho");
        Linha(string.Create(CultureInfo.InvariantCulture, $"# Arkyn.Runner {versao} · {Environment.OSVersion.VersionString} · início {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}"));
        Linha("#");
        foreach (var l in LinhasColecoes(vid, colecoes))
        {
            Linha("# " + l);
        }
        Linha("#");
        Linha("# Raw Input (teclas com o aparelho de origem e HID da ASUS fora do gamepad):");
        foreach (var r in rawInput)
        {
            Linha("#   " + r);
        }
        Linha("#");
        Linha("# Linhas: segundos desde o início · fonte · código · descrição [aparelho]");
        Linha("#   passo     = começo de um passo do roteiro na tela");
        Linha("#   hid       = relatório que mudou: coleção, id (byte 0), tamanho, bytes que mudaram (bNN:antes>depois) | relatório inteiro em hexa");
        Linha("#   botao-sdl, eixo-sdl, joy-sdl = controle pela SDL (paddles e Guide incluídos); tecla-raw, tecla-sdl = teclado; hid-asus = Raw Input");
        Linha("");
        Linha("## Eventos");
        _w.Flush();
    }

    /// <summary>As linhas do cabeçalho sobre as coleções (ou "nenhum dispositivo ASUS encontrado").</summary>
    public static IEnumerable<string> LinhasColecoes(ushort vid, IReadOnlyList<(ColecaoHid Colecao, string Situacao)> colecoes)
    {
        if (colecoes.Count == 0)
        {
            yield return vid == TextoEntrada.VidAsus
                ? "Nenhum dispositivo ASUS encontrado (nenhuma coleção HID com VID 0B05)."
                : string.Create(CultureInfo.InvariantCulture, $"Nenhuma coleção HID com VID {vid:X4}.");
            yield break;
        }
        yield return string.Create(CultureInfo.InvariantCulture, $"Coleções HID do VID {vid:X4}{(vid == TextoEntrada.VidAsus ? " (ASUS)" : "")}: {colecoes.Count}");
        foreach (var (c, situacao) in colecoes)
        {
            yield return $"  {c.Descricao} · {situacao}";
        }
    }

    public void Passo(double t, int indice, int total, PassoRoteiro passo) =>
        Linha(LinhaPasso(t, indice, total, passo.Texto));

    public void Fim(double t, string motivo) => Linha(Prefixo(t, "fim", motivo));

    public void Aviso(double t, string texto) => Linha(Prefixo(t, "aviso", texto));

    public void Relatorio(double t, ColecaoHid c, ReadOnlySpan<byte> dados, Diferenca d)
    {
        if (_linhasHid == MaxLinhasHid)
        {
            Aviso(t, $"passou de {MaxLinhasHid} linhas de HID; as próximas ficam fora do arquivo (o resumo segue contando)");
        }
        if (_linhasHid++ < MaxLinhasHid)
        {
            Linha(LinhaRelatorio(t, c, dados, d));
        }
    }

    public void Evento(double t, EventoEntrada e) => Linha(LinhaEvento(t, e));

    public void Resumo(IEnumerable<string> linhas)
    {
        Linha("");
        Linha("## Resumo por passo (fonte: vezes que apareceu · no HID, os bytes que mudaram)");
        foreach (var l in linhas)
        {
            Linha(l);
        }
        _w.Flush();
    }

    public void Descarregar() => _w.Flush();

    public static string LinhaPasso(double t, int indice, int total, string texto) =>
        Prefixo(t, "passo", string.Create(CultureInfo.InvariantCulture, $"{indice + 1}/{total} {texto}"));

    public static string LinhaRelatorio(double t, ColecaoHid c, ReadOnlySpan<byte> dados, Diferenca d) =>
        Prefixo(t, "hid", string.Create(CultureInfo.InvariantCulture,
            $"{c.Rotulo,-24} id={(dados.Length > 0 ? dados[0] : 0):X2} {dados.Length} B {d.Texto()} | {TextoEntrada.Hex(dados, int.MaxValue)}"));

    public static string LinhaEvento(double t, EventoEntrada e) =>
        Prefixo(t, EventoEntrada.Rotulos[e.Fonte], string.Create(CultureInfo.InvariantCulture,
            $"{e.Codigo,-24} {e.Descricao}{(e.Aparelho.Length > 0 ? $" [{e.Aparelho}]" : "")}"));

    private static string Prefixo(double t, string fonte, string resto) =>
        string.Create(CultureInfo.InvariantCulture, $"{t,9:0.000} {fonte,-9} {resto}");

    private void Linha(string texto) => _w.WriteLine(texto);

    public void Dispose() => _w.Dispose();
}

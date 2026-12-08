// SPDX-License-Identifier: GPL-2.0-or-later
using System.Globalization;
using System.Runtime.InteropServices;
using Arkyn.Runner.Diagnostico.Entrada;

namespace Arkyn.Runner.Diagnostico.Hid;

/// <summary>
/// Uma coleção HID (o Windows cria uma por coleção de topo do descritor): página e uso dizem o que ela é, e os
/// tamanhos dizem se há relatório de entrada para ler (T-091).
/// </summary>
internal sealed record ColecaoHid(int Numero, string Caminho, ushort Vid, ushort Pid, ushort Pagina, ushort Uso, int Entrada, int Saida, int Recurso, string? Produto)
{
    /// <summary>Interface USB (<c>MI_02</c>) e coleção (<c>Col01</c>) tiradas do caminho; vazio se não houver.</summary>
    public string Interface => Trecho(Caminho, "&MI_", 2, "MI_");

    public string Subcolecao => Trecho(Caminho, "&COL", 2, "Col");

    /// <summary><c>#2 PID_1ABE MI_02 Col01 FF31/0080</c>: identifica a coleção em todas as linhas do arquivo.</summary>
    public string Rotulo => string.Create(CultureInfo.InvariantCulture,
        $"#{Numero} PID_{Pid:X4}{Prefixo(Interface)}{Prefixo(Subcolecao)} {Pagina:X4}/{Uso:X2}");

    public string Tipo => DescreverTipo(Pagina, Uso);

    /// <summary>Teclado e mouse: o Windows abre exclusivo, ninguém mais lê os relatórios (as teclas chegam pelo Raw Input).</summary>
    public bool ReservadaPeloWindows => Pagina == 0x01 && Uso is 0x02 or 0x06;

    public string Descricao => string.Create(CultureInfo.InvariantCulture,
        $"{Rotulo} {Tipo} · entrada {Entrada} B · saída {Saida} B · recurso {Recurso} B{(Produto is null ? "" : $" · \"{Produto}\"")}");

    public static string DescreverTipo(ushort pagina, ushort uso) => (pagina, uso) switch
    {
        (0x01, 0x02) => "mouse",
        (0x01, 0x04) => "joystick",
        (0x01, 0x05) => "gamepad",
        (0x01, 0x06) => "teclado",
        (0x01, 0x08) => "multi-eixo",
        (0x01, 0x80) => "controle do sistema",
        (0x0C, _) => "consumidor",
        ( >= 0xFF00, _) => "fornecedor",
        _ => "outro",
    };

    private static string Prefixo(string s) => s.Length == 0 ? "" : " " + s;

    private static string Trecho(string caminho, string marca, int digitos, string rotulo)
    {
        var u = caminho.ToUpperInvariant();
        var i = u.IndexOf(marca, StringComparison.Ordinal);
        if (i < 0 || i + marca.Length + digitos > u.Length)
        {
            return "";
        }
        var valor = u.Substring(i + marca.Length, digitos);
        return valor.All(char.IsAsciiHexDigit) ? rotulo + valor : "";
    }
}

/// <summary>Lista as coleções HID de um fornecedor sem abrir as dos outros (o VID vem do caminho).</summary>
internal static class ColecoesHid
{
    public static List<ColecaoHid> Listar(ushort vid)
    {
        var lista = new List<ColecaoHid>();
        foreach (var caminho in NativoHid.Caminhos().Where(c => TextoEntrada.IdHardware(c)?.Vid == vid).Order(StringComparer.OrdinalIgnoreCase))
        {
            using var h = NativoHid.Abrir(caminho, NativoHid.SemAcesso);
            if (h.IsInvalid)
            {
                Log.Aviso($"HID: não consultou {caminho}: erro {Marshal.GetLastPInvokeError()}");
                continue;
            }
            if (!NativoHid.Consultar(h, out var a, out var c, out var produto))
            {
                Log.Aviso($"HID: sem capacidades para {caminho}");
                continue;
            }
            lista.Add(new ColecaoHid(lista.Count + 1, caminho, a.VendorId, a.ProductId, c.UsagePage, c.Usage,
                c.InputReportByteLength, c.OutputReportByteLength, c.FeatureReportByteLength, produto));
        }
        return lista;
    }
}

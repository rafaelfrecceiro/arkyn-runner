// SPDX-License-Identifier: GPL-2.0-or-later
using System.Globalization;
using System.Text;

namespace Arkyn.Runner.Diagnostico.Entrada;

/// <summary>De onde veio o evento no <c>--diagnostico</c> (T-008).</summary>
internal enum FonteEntrada
{
    /// <summary>Tecla vista pela SDL (o que o Runner usa hoje para F5/F8/Esc).</summary>
    TeclaSdl,

    /// <summary>Tecla vista pelo Raw Input (com o aparelho de origem; chega mesmo sem foco).</summary>
    TeclaRaw,

    /// <summary>Botão de gamepad da SDL (inclui Guide, Misc1 e paddles).</summary>
    BotaoSdl,

    /// <summary>Eixo de gamepad da SDL cruzando 50% (gatilhos e alavancas).</summary>
    EixoSdl,

    /// <summary>Botão de joystick que a SDL não reconhece como gamepad.</summary>
    JoystickSdl,

    /// <summary>Relatório HID bruto de um aparelho da ASUS (página de fornecedor ou consumidor).</summary>
    HidAsus,

    /// <summary>Aparelho conectado ou desconectado.</summary>
    Aparelho,
}

/// <summary>Um evento de entrada, com horário, para a tela e o log do diagnóstico.</summary>
internal sealed record EventoEntrada(DateTime Hora, FonteEntrada Fonte, string Codigo, string Descricao, string Aparelho)
{
    public static readonly IReadOnlyDictionary<FonteEntrada, string> Rotulos = new Dictionary<FonteEntrada, string>
    {
        [FonteEntrada.TeclaSdl] = "tecla-sdl",
        [FonteEntrada.TeclaRaw] = "tecla-raw",
        [FonteEntrada.BotaoSdl] = "botao-sdl",
        [FonteEntrada.EixoSdl] = "eixo-sdl",
        [FonteEntrada.JoystickSdl] = "joy-sdl",
        [FonteEntrada.HidAsus] = "hid-asus",
        [FonteEntrada.Aparelho] = "aparelho",
    };

    /// <summary>Uma linha: <c>12:03:04.567 tecla-raw  VK_F13 0x7C   apertou [HID VID_0B05 PID_1ABE]</c>.</summary>
    public string Linha() => string.Create(CultureInfo.InvariantCulture,
        $"{Hora:HH:mm:ss.fff} {Rotulos[Fonte],-9} {Codigo,-24} {Descricao}{(Aparelho.Length > 0 ? $" [{Aparelho}]" : "")}");
}

/// <summary>As últimas N linhas, da mais antiga para a mais nova.</summary>
internal sealed class ListaEventos(int capacidade)
{
    private readonly Queue<EventoEntrada> _fila = new(capacidade);

    public int Total { get; private set; }

    public IEnumerable<EventoEntrada> Itens => _fila;

    public void Add(EventoEntrada e)
    {
        if (_fila.Count == capacidade)
        {
            _fila.Dequeue();
        }
        _fila.Enqueue(e);
        Total++;
    }
}

/// <summary>
/// Acompanha quem está apertado para dizer, ao soltar, quanto tempo ficou apertado (toque curto ≤ 250 ms abre o
/// painel; segurar ≥ 150 ms faz rewind/acelerar, ADR-006) e para ignorar a repetição automática do teclado.
/// </summary>
internal sealed class Toques
{
    public const double ToqueCurtoMs = 250;

    private readonly Dictionary<string, DateTime> _apertados = new(StringComparer.Ordinal);

    /// <summary>Falso se a chave já estava apertada (repetição): o chamador não registra de novo.</summary>
    public bool Apertou(string chave, DateTime hora) => _apertados.TryAdd(chave, hora);

    /// <summary>Duração em ms, ou nulo se não havia registro de apertar (ex.: apertou antes de abrir o diagnóstico).</summary>
    public double? Soltou(string chave, DateTime hora)
    {
        if (!_apertados.Remove(chave, out var inicio))
        {
            return null;
        }
        return (hora - inicio).TotalMilliseconds;
    }

    public static string Descrever(double? ms) => ms switch
    {
        null => "soltou",
        <= ToqueCurtoMs => string.Create(CultureInfo.InvariantCulture, $"soltou após {ms:0} ms (toque curto)"),
        _ => string.Create(CultureInfo.InvariantCulture, $"soltou após {ms:0} ms (segurou)"),
    };
}

/// <summary>Transforma o eixo contínuo em "passou de 50%" / "voltou", sem inundar a tela.</summary>
internal sealed class FiltroEixo
{
    public const short Limiar = 16384;

    private readonly Dictionary<(uint Aparelho, byte Eixo), int> _estado = [];

    /// <summary>−1, 0 ou +1 quando o eixo muda de faixa; nulo se ficou na mesma.</summary>
    public int? Atualizar(uint aparelho, byte eixo, short valor)
    {
        var faixa = valor >= Limiar ? 1 : valor <= -Limiar ? -1 : 0;
        var chave = (aparelho, eixo);
        var anterior = _estado.GetValueOrDefault(chave);
        if (faixa == anterior)
        {
            return null;
        }
        _estado[chave] = faixa;
        return faixa;
    }
}

/// <summary>Textos auxiliares do diagnóstico.</summary>
internal static class TextoEntrada
{
    /// <summary>A fonte de depuração da SDL só tem ASCII: tira acentos e troca o resto por '?'.</summary>
    public static string Ascii(string texto)
    {
        var d = texto.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }
            sb.Append(c is >= ' ' and <= '~' ? c : c == '×' ? 'x' : '?');
        }
        return sb.ToString();
    }

    /// <summary>VID/PID de um caminho de aparelho do Windows (<c>\\?\HID#VID_0B05&amp;PID_1ABE&amp;MI_02#...</c>).</summary>
    public static (ushort Vid, ushort Pid)? IdHardware(string caminho)
    {
        var u = caminho.ToUpperInvariant();
        var iv = u.IndexOf("VID_", StringComparison.Ordinal);
        var ip = u.IndexOf("PID_", StringComparison.Ordinal);
        if (iv < 0 || ip < 0 || iv + 8 > u.Length || ip + 8 > u.Length)
        {
            return null;
        }
        if (ushort.TryParse(u.AsSpan(iv + 4, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var vid)
            && ushort.TryParse(u.AsSpan(ip + 4, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var pid))
        {
            return (vid, pid);
        }
        return null;
    }

    public const ushort VidAsus = 0x0B05;

    /// <summary>Nome curto para a tela: "VID_0B05 PID_1ABE" ou o próprio caminho encurtado.</summary>
    public static string NomeCurto(string caminho)
    {
        if (caminho.Length == 0)
        {
            return "sem aparelho (injetado)";
        }
        var id = IdHardware(caminho);
        var tipo = caminho.Contains("HID#", StringComparison.OrdinalIgnoreCase) ? "HID" : caminho.Contains("ACPI#", StringComparison.OrdinalIgnoreCase) ? "ACPI" : "?";
        return id is { } v ? string.Create(CultureInfo.InvariantCulture, $"{tipo} VID_{v.Vid:X4} PID_{v.Pid:X4}{(v.Vid == VidAsus ? " ASUS" : "")}") : $"{tipo} {caminho[..Math.Min(caminho.Length, 40)]}";
    }

    public static string Hex(ReadOnlySpan<byte> dados, int max = 24)
    {
        var n = Math.Min(dados.Length, max);
        var s = Convert.ToHexString(dados[..n]);
        var sb = new StringBuilder((n * 3) + 4);
        for (var i = 0; i < s.Length; i += 2)
        {
            if (i > 0)
            {
                sb.Append(' ');
            }
            sb.Append(s, i, 2);
        }
        if (dados.Length > max)
        {
            sb.Append(" ...");
        }
        return sb.ToString();
    }

    /// <summary>Nome da tecla virtual do Windows (VK_*), com F13–F24 e as teclas sem nome comum em hexa.</summary>
    public static string NomeVk(ushort vk) => vk switch
    {
        >= 0x70 and <= 0x87 => $"VK_F{vk - 0x6F}",
        >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A => $"VK_{(char)vk}",
        >= 0x60 and <= 0x69 => $"VK_NUMPAD{vk - 0x60}",
        0x08 => "VK_BACK",
        0x09 => "VK_TAB",
        0x0D => "VK_RETURN",
        0x10 => "VK_SHIFT",
        0x11 => "VK_CONTROL",
        0x12 => "VK_MENU",
        0x13 => "VK_PAUSE",
        0x14 => "VK_CAPITAL",
        0x1B => "VK_ESCAPE",
        0x20 => "VK_SPACE",
        0x21 => "VK_PRIOR",
        0x22 => "VK_NEXT",
        0x23 => "VK_END",
        0x24 => "VK_HOME",
        0x25 => "VK_LEFT",
        0x26 => "VK_UP",
        0x27 => "VK_RIGHT",
        0x28 => "VK_DOWN",
        0x2C => "VK_SNAPSHOT",
        0x2D => "VK_INSERT",
        0x2E => "VK_DELETE",
        0x5B => "VK_LWIN",
        0x5C => "VK_RWIN",
        0x5D => "VK_APPS",
        0xA0 => "VK_LSHIFT",
        0xA1 => "VK_RSHIFT",
        0xA2 => "VK_LCONTROL",
        0xA3 => "VK_RCONTROL",
        0xA4 => "VK_LMENU",
        0xA5 => "VK_RMENU",
        0xAD => "VK_VOLUME_MUTE",
        0xAE => "VK_VOLUME_DOWN",
        0xAF => "VK_VOLUME_UP",
        0xB0 => "VK_MEDIA_NEXT_TRACK",
        0xB1 => "VK_MEDIA_PREV_TRACK",
        0xB3 => "VK_MEDIA_PLAY_PAUSE",
        _ => string.Create(CultureInfo.InvariantCulture, $"VK_0x{vk:X2}"),
    };
}

// SPDX-License-Identifier: GPL-2.0-or-later
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Arkyn.Runner.Libretro;

/// <summary>
/// Subconjunto de printf para o <c>retro_log_printf_t</c>, que é variádico.
/// No Windows x64 os argumentos variádicos ocupam slots de 64 bits (registradores e pilha), então o
/// callback recebe uma lista fixa de <c>nint</c> e este formatador interpreta cada slot conforme o especificador.
/// Na convenção LLP64 do Windows, <c>%ld</c> é 32 bits; <c>%lld</c>, <c>%zu</c> e <c>%I64d</c> são 64.
/// </summary>
internal static unsafe class FormatoC
{
    public static string Formatar(byte* formato, ReadOnlySpan<nint> args)
    {
        if (formato == null)
        {
            return string.Empty;
        }
        var texto = Marshal.PtrToStringUTF8((nint)formato) ?? string.Empty;
        return Formatar(texto, args);
    }

    public static string Formatar(string fmt, ReadOnlySpan<nint> args)
    {
        var sb = new StringBuilder(fmt.Length + 32);
        var arg = 0;
        nint Proximo(ReadOnlySpan<nint> a) => arg < a.Length ? a[arg++] : 0;

        for (var i = 0; i < fmt.Length; i++)
        {
            var c = fmt[i];
            if (c != '%')
            {
                sb.Append(c);
                continue;
            }
            if (++i >= fmt.Length)
            {
                break;
            }
            if (fmt[i] == '%')
            {
                sb.Append('%');
                continue;
            }

            // flags
            bool esquerda = false, zeros = false, sinal = false;
            for (; i < fmt.Length && "-+ #0".Contains(fmt[i]); i++)
            {
                esquerda |= fmt[i] == '-';
                zeros |= fmt[i] == '0';
                sinal |= fmt[i] == '+';
            }
            // largura
            var largura = 0;
            if (i < fmt.Length && fmt[i] == '*')
            {
                largura = (int)Proximo(args);
                i++;
            }
            for (; i < fmt.Length && char.IsAsciiDigit(fmt[i]); i++)
            {
                largura = (largura * 10) + (fmt[i] - '0');
            }
            // precisão
            var precisao = -1;
            if (i < fmt.Length && fmt[i] == '.')
            {
                i++;
                precisao = 0;
                if (i < fmt.Length && fmt[i] == '*')
                {
                    precisao = (int)Proximo(args);
                    i++;
                }
                for (; i < fmt.Length && char.IsAsciiDigit(fmt[i]); i++)
                {
                    precisao = (precisao * 10) + (fmt[i] - '0');
                }
            }
            // tamanho
            var bits64 = false;
            while (i < fmt.Length)
            {
                if (fmt[i] is 'h' or 'L')
                {
                    i++;
                }
                else if (fmt[i] == 'l')
                {
                    if (i + 1 < fmt.Length && fmt[i + 1] == 'l')
                    {
                        bits64 = true;
                        i++;
                    }
                    i++;
                }
                else if (fmt[i] is 'z' or 'j' or 't')
                {
                    bits64 = true;
                    i++;
                }
                else if (fmt[i] == 'I')
                {
                    if (string.CompareOrdinal(fmt, i + 1, "64", 0, 2) == 0)
                    {
                        bits64 = true;
                        i += 3;
                    }
                    else if (string.CompareOrdinal(fmt, i + 1, "32", 0, 2) == 0)
                    {
                        i += 3;
                    }
                    else
                    {
                        bits64 = true;
                        i++;
                    }
                }
                else
                {
                    break;
                }
            }
            if (i >= fmt.Length)
            {
                break;
            }

            var conv = fmt[i];
            var valor = conv switch
            {
                'd' or 'i' => (bits64 ? (long)Proximo(args) : (int)Proximo(args)).ToString(CultureInfo.InvariantCulture),
                'u' => (bits64 ? (ulong)Proximo(args) : (uint)Proximo(args)).ToString(CultureInfo.InvariantCulture),
                'x' => (bits64 ? (ulong)Proximo(args) : (uint)Proximo(args)).ToString("x", CultureInfo.InvariantCulture),
                'X' => (bits64 ? (ulong)Proximo(args) : (uint)Proximo(args)).ToString("X", CultureInfo.InvariantCulture),
                'o' => Convert.ToString(bits64 ? (long)Proximo(args) : (uint)Proximo(args), 8),
                'c' => ((char)(byte)Proximo(args)).ToString(),
                'p' => "0x" + ((ulong)Proximo(args)).ToString("x", CultureInfo.InvariantCulture),
                's' => Texto(Proximo(args), precisao),
                'f' or 'F' => BitConverter.Int64BitsToDouble(Proximo(args)).ToString("F" + (precisao < 0 ? 6 : precisao), CultureInfo.InvariantCulture),
                'e' or 'E' => BitConverter.Int64BitsToDouble(Proximo(args)).ToString((conv == 'e' ? "e" : "E") + (precisao < 0 ? 6 : precisao), CultureInfo.InvariantCulture),
                'g' or 'G' => BitConverter.Int64BitsToDouble(Proximo(args)).ToString(CultureInfo.InvariantCulture),
                _ => "%" + conv,
            };
            if (sinal && conv is 'd' or 'i' or 'f' && !valor.StartsWith('-'))
            {
                valor = "+" + valor;
            }
            if (valor.Length < largura)
            {
                if (esquerda)
                {
                    valor = valor.PadRight(largura);
                }
                else if (zeros && conv is not 's' and not 'c')
                {
                    var negativo = valor.StartsWith('-') || valor.StartsWith('+');
                    valor = negativo ? valor[0] + valor[1..].PadLeft(largura - 1, '0') : valor.PadLeft(largura, '0');
                }
                else
                {
                    valor = valor.PadLeft(largura);
                }
            }
            sb.Append(valor);
        }
        return sb.ToString();
    }

    private static string Texto(nint ptr, int precisao)
    {
        if (ptr == 0)
        {
            return "(null)";
        }
        var s = Marshal.PtrToStringUTF8(ptr) ?? string.Empty;
        return precisao >= 0 && s.Length > precisao ? s[..precisao] : s;
    }
}

// SPDX-License-Identifier: GPL-2.0-or-later
using System.Globalization;
using System.Text;

namespace Arkyn.Dats;

/// <summary>Um <c>game ( ... )</c> do DAT.</summary>
internal sealed record JogoDat(string Nome, string? Regiao, string? Serial, IReadOnlyList<RomDat> Roms);

/// <summary>Um <c>rom ( ... )</c>: nome do arquivo, tamanho e CRC32; serial quando o DAT põe na rom.</summary>
internal sealed record RomDat(string Nome, long Tamanho, uint Crc32, string? Serial);

/// <summary>
/// Leitor do formato clrmamepro que o libretro-database usa (<c>clrmamepro ( ... )</c> seguido de
/// <c>game ( name "..." region "..." serial "..." rom ( name "..." size N crc XXXXXXXX ... ) )</c>).
/// Tokens: palavra, texto entre aspas, <c>(</c> e <c>)</c>. Blocos que não são <c>game</c> são pulados.
/// </summary>
internal static class LeitorDat
{
    public static IEnumerable<JogoDat> Ler(TextReader texto)
    {
        using var tokens = Tokens(texto).GetEnumerator();
        while (tokens.MoveNext())
        {
            var bloco = tokens.Current.Texto;
            if (!Proximo(tokens).Abre)
            {
                throw new FormatException($"Esperava '(' depois de '{bloco}'.");
            }
            var campos = LerBloco(tokens);
            if (bloco == "game")
            {
                yield return ParaJogo(campos);
            }
        }
    }

    private static JogoDat ParaJogo(List<(string Chave, object Valor)> campos)
    {
        string? nome = null, regiao = null, serial = null;
        var roms = new List<RomDat>();
        foreach (var (chave, valor) in campos)
        {
            switch (chave, valor)
            {
                case ("name", string v): nome = v; break;
                case ("region", string v): regiao = v; break;
                case ("serial", string v): serial = v; break;
                case ("rom", List<(string, object)> rom): roms.Add(ParaRom(rom)); break;
            }
        }
        return new JogoDat(nome ?? throw new FormatException("game sem name."), regiao, serial, roms);
    }

    private static RomDat ParaRom(List<(string Chave, object Valor)> campos)
    {
        string? nome = null, serial = null;
        long? tamanho = null;
        uint? crc = null;
        foreach (var (chave, valor) in campos)
        {
            if (valor is not string v)
            {
                continue;
            }
            switch (chave)
            {
                case "name": nome = v; break;
                case "size": tamanho = long.Parse(v, CultureInfo.InvariantCulture); break;
                case "crc": crc = uint.Parse(v, NumberStyles.HexNumber, CultureInfo.InvariantCulture); break;
                case "serial": serial = v; break;
            }
        }
        return new RomDat(
            nome ?? throw new FormatException("rom sem name."),
            tamanho ?? throw new FormatException($"rom {nome} sem size."),
            crc ?? throw new FormatException($"rom {nome} sem crc."),
            serial);
    }

    // Lê "chave valor" até o ')' que fecha o bloco; valor "(" abre um sub-bloco.
    private static List<(string, object)> LerBloco(IEnumerator<Token> tokens)
    {
        var campos = new List<(string, object)>();
        while (true)
        {
            var chave = Proximo(tokens);
            if (chave.Fecha)
            {
                return campos;
            }
            var valor = Proximo(tokens);
            campos.Add((chave.Texto, valor.Abre ? LerBloco(tokens) : valor.Texto));
        }
    }

    // Texto entre aspas nunca é parêntese, mesmo que seja "(".
    private readonly record struct Token(string Texto, bool Aspas)
    {
        public bool Abre => !Aspas && Texto == "(";
        public bool Fecha => !Aspas && Texto == ")";
    }

    private static Token Proximo(IEnumerator<Token> tokens) =>
        tokens.MoveNext() ? tokens.Current : throw new FormatException("DAT terminou no meio de um bloco.");

    private static IEnumerable<Token> Tokens(TextReader texto)
    {
        var atual = new StringBuilder();
        int c;
        while ((c = texto.Read()) != -1)
        {
            var ch = (char)c;
            if (ch == '"')
            {
                atual.Clear();
                while ((c = texto.Read()) != -1 && c != '"')
                {
                    atual.Append((char)c);
                }
                if (c == -1)
                {
                    throw new FormatException("Aspas sem fechar no DAT.");
                }
                yield return new Token(atual.ToString(), true);
                atual.Clear();
            }
            else if (char.IsWhiteSpace(ch) || ch is '(' or ')')
            {
                if (atual.Length > 0)
                {
                    yield return new Token(atual.ToString(), false);
                    atual.Clear();
                }
                if (ch is '(' or ')')
                {
                    yield return new Token(ch.ToString(), false);
                }
            }
            else
            {
                atual.Append(ch);
            }
        }
        if (atual.Length > 0)
        {
            yield return new Token(atual.ToString(), false);
        }
    }
}

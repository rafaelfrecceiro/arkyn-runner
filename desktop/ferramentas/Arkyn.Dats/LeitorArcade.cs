// SPDX-License-Identifier: GPL-2.0-or-later
using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Arkyn.Core.Identificacao;

namespace Arkyn.Dats;

/// <summary>Lê o DAT XML do FBNeo ou a saída de <c>mame -listxml</c>, um set por vez.</summary>
internal static class LeitorArcade
{
    public static IEnumerable<SetArcade> Ler(Stream fonte, BaseArcade baseArcade)
    {
        // O MAME inclui um DTD interno enorme. Os atributos usados aqui têm defaults explícitos.
        using var xml = XmlReader.Create(fonte, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore });
        var (raiz, elemento) = baseArcade == BaseArcade.Fbneo ? ("datafile", "game") : ("mame", "machine");
        if (xml.MoveToContent() != XmlNodeType.Element || xml.Name != raiz)
        {
            throw new InvalidDataException($"Esperava o elemento <{raiz}> no XML de {baseArcade}.");
        }

        while (xml.Read())
        {
            if (xml.NodeType != XmlNodeType.Element || xml.Depth != 1 || xml.Name != elemento)
            {
                continue;
            }

            using var trecho = xml.ReadSubtree();
            var item = XElement.Load(trecho);
            var nome = (string?)item.Attribute("name");
            if (string.IsNullOrWhiteSpace(nome))
            {
                throw new InvalidDataException($"<{elemento}> sem nome em {baseArcade}.");
            }

            var tipo = TipoSetArcade.Jogo;
            if ((string?)item.Attribute("isbios") == "yes")
            {
                tipo = TipoSetArcade.Bios;
            }
            else if ((string?)item.Attribute("isdevice") == "yes" || (string?)item.Attribute("ismechanical") == "yes"
                || (string?)item.Attribute("runnable") == "no")
            {
                tipo = TipoSetArcade.Outro;
            }

            var crcs = new SortedSet<uint>();
            foreach (var rom in item.Elements("rom"))
            {
                if ((string?)rom.Attribute("status") != "nodump"
                    && uint.TryParse((string?)rom.Attribute("crc"), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var crc))
                {
                    crcs.Add(crc);
                }
            }

            var rotacao = (int?)item.Element("display")?.Attribute("rotate");
            bool? vertical = (string?)item.Element("video")?.Attribute("orientation") switch
            {
                "vertical" => true,
                "horizontal" => false,
                _ => rotacao is { } graus ? graus is 90 or 270 : null,
            };
            bool? salvaEstado = (string?)item.Element("driver")?.Attribute("savestate") switch
            {
                "supported" => true,
                "unsupported" => false,
                _ => null,
            };

            yield return new SetArcade(baseArcade, nome, (string?)item.Element("description") ?? nome,
                (string?)item.Element("year"), (string?)item.Element("manufacturer"),
                (string?)item.Attribute("cloneof"), (string?)item.Attribute("romof"),
                rotacao, vertical, salvaEstado, [.. crcs], tipo);
        }
    }
}

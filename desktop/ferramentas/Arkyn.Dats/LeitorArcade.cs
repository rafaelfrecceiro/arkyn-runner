// SPDX-License-Identifier: GPL-2.0-or-later
using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Arkyn.Core.Identificacao;

namespace Arkyn.Dats;

/// <summary>Lê o DAT XML do FBNeo ou a saída de <c>mame -listxml</c>.</summary>
/// <remarks>
/// (B-117) O <c>-listxml</c> moderno põe as ROMs de dispositivo (o <c>dl-1425.bin</c> do QSound, por exemplo) na
/// <c>machine</c> do dispositivo, e o jogo só traz um <c>&lt;device_ref name=...&gt;</c>. Um ZIP non-merged traz essas
/// ROMs junto, por isso cada set ganha <see cref="SetArcade.CrcsDispositivo"/>: os CRCs dos dispositivos que ele
/// referencia, resolvidos recursivamente, sem os que já são do próprio set. Para isso a leitura guarda todas as
/// máquinas antes de devolver a primeira.
/// </remarks>
internal static class LeitorArcade
{
    public static IEnumerable<SetArcade> Ler(Stream fonte, BaseArcade baseArcade)
    {
        var lidos = LerMaquinas(fonte, baseArcade).ToList();
        var porNome = new Dictionary<string, (SetArcade Set, string[] Dispositivos)>(StringComparer.Ordinal);
        foreach (var lido in lidos)
        {
            porNome.TryAdd(lido.Set.Nome, lido);
        }

        var resolvidos = new Dictionary<string, SortedSet<uint>>(StringComparer.Ordinal);
        foreach (var (set, dispositivos) in lidos)
        {
            if (dispositivos.Length == 0)
            {
                yield return set;
                continue;
            }

            var crcs = new SortedSet<uint>();
            foreach (var dispositivo in dispositivos)
            {
                crcs.UnionWith(RomsDoDispositivo(dispositivo, porNome, resolvidos, []));
            }
            crcs.ExceptWith(set.Crcs);
            yield return crcs.Count == 0 ? set : set with { CrcsDispositivo = [.. crcs] };
        }
    }

    /// <summary>As ROMs de um dispositivo e dos dispositivos que ele referencia (memorizadas; ciclo não entra duas vezes).</summary>
    private static SortedSet<uint> RomsDoDispositivo(string nome, Dictionary<string, (SetArcade Set, string[] Dispositivos)> porNome,
        Dictionary<string, SortedSet<uint>> resolvidos, HashSet<string> emCurso)
    {
        if (resolvidos.TryGetValue(nome, out var pronto))
        {
            return pronto;
        }
        if (!porNome.TryGetValue(nome, out var maquina) || !emCurso.Add(nome))
        {
            return [];
        }

        var crcs = new SortedSet<uint>(maquina.Set.Crcs);
        foreach (var filho in maquina.Dispositivos)
        {
            crcs.UnionWith(RomsDoDispositivo(filho, porNome, resolvidos, emCurso));
        }
        emCurso.Remove(nome);
        resolvidos[nome] = crcs;
        return crcs;
    }

    private static IEnumerable<(SetArcade Set, string[] Dispositivos)> LerMaquinas(Stream fonte, BaseArcade baseArcade)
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

            var dispositivos = item.Elements("device_ref").Select(d => (string?)d.Attribute("name"))
                .OfType<string>().Where(d => d.Length > 0 && d != nome).Distinct(StringComparer.Ordinal).ToArray();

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

            yield return (new SetArcade(baseArcade, nome, (string?)item.Element("description") ?? nome,
                (string?)item.Element("year"), (string?)item.Element("manufacturer"),
                (string?)item.Attribute("cloneof"), (string?)item.Attribute("romof"),
                rotacao, vertical, salvaEstado, [.. crcs], tipo), dispositivos);
        }
    }
}

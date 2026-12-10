// SPDX-License-Identifier: GPL-2.0-or-later
namespace Arkyn.Runner.Spike.Video;

/// <summary>
/// (T-193) Um candidato a preset de um filtro do catálogo (<c>FiltroId</c> do contrato v12): o <c>.slangp</c> relativo
/// à raiz do <c>libretro/slang-shaders</c> no commit fixado, os parâmetros e a licença lida nos arquivos.
/// </summary>
internal sealed record Candidato(string Id, string Filtro, string Preset, int Passes, string Licenca, IReadOnlyDictionary<string, float>? Parametros = null);

/// <summary>Os candidatos medidos na bancada (2 ou 3 por filtro; os pesados como o crt-royale ficam de fora pelo §11).</summary>
internal static class Candidatos
{
    /// <summary>Commit fixado do <c>libretro/slang-shaders</c> (master de 2026-12-04).</summary>
    public const string CommitShaders = "04d615b86b236e391a12306cb5feefc68d408e3c";

    public static readonly IReadOnlyList<Candidato> Todos =
    [
        // CRT (tela plana): a curvatura dos que têm vai a zero.
        new("crt-lottes", "crt", "crt/crt-lottes.slangp", 1, "domínio público (cabeçalho do crt-lottes.slang)",
            new Dictionary<string, float> { ["warpX"] = 0f, ["warpY"] = 0f }),
        new("crt-easymode", "crt", "crt/crt-easymode.slangp", 1, "GPL (cabeçalho: \"License: GPL\")"),
        new("crt-hyllian", "crt", "crt/crt-hyllian.slangp", 5, "MIT (crt-hyllian-base.slang); passes de apoio e LUTs sem cabeçalho (mesmo autor)"),

        // CRT curvo.
        new("crt-geom", "crt-curvo", "crt/crt-geom.slangp", 1, "GPL-2.0-or-later (cgwg, Themaister e DOLLS)"),
        new("zfast-crt-curvature", "crt-curvo", "crt/zfast-crt-curvature.slangp", 1, "GPL-2.0-or-later (Greg Hogan)"),
        new("crt-guest-advanced-fast", "crt-curvo", "crt/crt-guest-advanced-fast.slangp", 9, "GPL-2.0-or-later (guest(r))"),

        // LCD (portáteis).
        new("lcd3x", "lcd", "handheld/lcd3x.slangp", 1, "domínio público (cabeçalho do lcd3x.slang)"),
        new("zfast-lcd", "lcd", "handheld/zfast-lcd.slangp", 1, "GPL-2.0-or-later (Greg Hogan)"),
        new("lcd-grid-v2", "lcd", "handheld/lcd-grid-v2.slangp", 1, "SEM LICENÇA no arquivo (cgwg): não redistribuível até confirmar"),

        // Suave.
        new("xbrz-freescale", "suave", "edge-smoothing/xbrz/xbrz-freescale.slangp", 1, "MIT (Hyllian)"),
        new("xbr-lv2", "suave", "edge-smoothing/xbr/xbr-lv2.slangp", 6, "MIT (Hyllian)"),
        new("catmull-rom", "suave", "interpolation/catmull-rom.slangp", 1, "MIT (MJP)"),
    ];

    public static Candidato? Achar(string id) => Todos.FirstOrDefault(c => c.Id == id);

    /// <summary>"todos", um filtro do catálogo (<c>crt</c>, <c>lcd</c>...) ou ids separados por vírgula.</summary>
    public static IReadOnlyList<Candidato> Escolher(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto) || texto == "todos")
        {
            return Todos;
        }
        var ids = texto.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return [.. Todos.Where(c => ids.Contains(c.Id) || ids.Contains(c.Filtro))];
    }
}

// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Arkyn.Runner.Tests;

[CollectionDefinition(nameof(AceleracaoNucleosTests), DisableParallelization = true)]
public class ColecaoAceleracao;

/// <summary>
/// T-031 com os núcleos de verdade, nos 8/16 bits: o exe roda 6 s a 12× (<c>--acelerar-sempre</c>) e mede a
/// velocidade depois do aquecimento. Sem tela (SDL offscreen + áudio dummy) e fora do paralelismo. O piso de 11× do
/// aceite só é cobrado com <c>ARKYN_MEDIR=1</c> (máquina livre): com a CPU dividida com outros builds, a mesma
/// execução que dá 12,0× sozinha caiu para 2,8×. Sem a variável, o teste confere que acelerou (≥ 2×) e voltou.
/// Sem os insumos do spike, fica como ignorado.
/// </summary>
[Collection(nameof(AceleracaoNucleosTests))]
public partial class AceleracaoNucleosTests
{
    [FactComInsumos("fceumm_libretro.dll", "thwaite.nes")]
    public void FCEUmm_12x() => Acelerado("fceumm_libretro.dll", "thwaite.nes");

    [FactComInsumos("snes9x_libretro.dll", "shmup.sfc")]
    public void Snes9x_12x() => Acelerado("snes9x_libretro.dll", "shmup.sfc");

    [FactComInsumos("genesis_plus_gx_libretro.dll", "alexvsbus.md")]
    public void Genesis_Plus_GX_12x() => Acelerado("genesis_plus_gx_libretro.dll", "alexvsbus.md");

    [FactComInsumos("gambatte_libretro.dll", "libbet.gb")]
    public void Gambatte_12x() => Acelerado("gambatte_libretro.dll", "libbet.gb");

    /// <summary>Segurar e soltar (o mesmo caminho do M2), a cada 1 s: cada aceleração mede ≥ <see cref="Piso"/> e o jogo volta a 1×.</summary>
    [FactComInsumos("snes9x_libretro.dll", "shmup.sfc")]
    public void Snes9x_segura_e_solta()
    {
        var saida = Rodar("snes9x_libretro.dll", "shmup.sfc", "--segundos", "9", "--alternar-aceleracao", "1");

        var medidas = Medidas(saida);
        Assert.True(medidas.Count >= 3, saida);
        Assert.All(medidas, m => Assert.True(m >= Piso, $"medida {m:0.00}x < {Piso}x\n{saida}"));
        Assert.Contains("velocidade 1x (M2 = 12x)", saida);
    }

    private static void Acelerado(string nucleo, string rom)
    {
        var saida = Rodar(nucleo, rom, "--segundos", "6", "--acelerar-sempre", "--velocidade", "12");

        var medida = Assert.Single(Medidas(saida));
        Assert.True(medida >= Piso, $"medida {medida:0.00}x < {Piso}x\n{saida}");
    }

    /// <summary>Aceite da T-031 (11×) só com <c>ARKYN_MEDIR=1</c>; senão, só "acelerou de verdade".</summary>
    private static double Piso => Environment.GetEnvironmentVariable("ARKYN_MEDIR") == "1" ? 11 : 2;

    private static List<double> Medidas(string saida) =>
        [.. RegexMedida().Matches(saida).Select(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))];

    private static string Rodar(string nucleo, string rom, params string[] extras)
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "Arkyn.Runner.exe");
        var log = Path.Combine(Path.GetTempPath(), "Arkyn", $"teste-aceleracao-{Path.GetFileNameWithoutExtension(rom)}.log");
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.Environment["SDL_VIDEO_DRIVER"] = "offscreen";
        psi.Environment["SDL_AUDIO_DRIVER"] = "dummy";
        foreach (var a in (string[])["--nucleo", InsumosSpike.Nucleo(nucleo), "--rom", InsumosSpike.Jogo(rom), "--log", log, .. extras])
        {
            psi.ArgumentList.Add(a);
        }
        using var p = Process.Start(psi)!;
        var erro = p.StandardError.ReadToEndAsync();
        var saida = p.StandardOutput.ReadToEnd();
        Assert.True(p.WaitForExit(60_000), "O Runner não terminou em 60 s.");
        _ = erro.Result;
        Assert.Equal(0, p.ExitCode);
        return saida;
    }

    [GeneratedRegex(@"Aceleração: pedida 12x, medida (\d+\.\d+)x")]
    private static partial Regex RegexMedida();
}

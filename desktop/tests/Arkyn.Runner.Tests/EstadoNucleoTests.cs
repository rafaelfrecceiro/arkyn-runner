// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;

namespace Arkyn.Runner.Tests;

/// <summary>
/// Aceite da T-005: <c>serialize</c> → 300 quadros → <c>unserialize</c> → 300 quadros dá o mesmo hash de
/// framebuffer. Roda o <c>Arkyn.Runner.exe --teste-estado</c> num processo à parte por núcleo (um núcleo por
/// processo, como em produção). Os núcleos e as ROMs não vão para o git: sem
/// <c>desktop\scripts\baixar-spike-runner.ps1</c>, o teste fica como ignorado.
/// </summary>
public class EstadoNucleoTests
{
    [FactComInsumos("gambatte_libretro.dll", "libbet.gb")]
    public void Gambatte_volta_ao_mesmo_framebuffer_depois_do_unserialize() =>
        Provar("gambatte_libretro.dll", "libbet.gb");

    [FactComInsumos("fceumm_libretro.dll", "thwaite.nes")]
    public void FCEUmm_volta_ao_mesmo_framebuffer_depois_do_unserialize() =>
        Provar("fceumm_libretro.dll", "thwaite.nes");

    private static void Provar(string nucleo, string rom)
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "Arkyn.Runner.exe");
        var log = Path.Combine(Path.GetTempPath(), "Arkyn", $"teste-estado-{Path.GetFileNameWithoutExtension(rom)}.log");
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in new[] { "--teste-estado", "--quadros", "300", "--nucleo", InsumosSpike.Nucleo(nucleo), "--rom", InsumosSpike.Jogo(rom), "--log", log })
        {
            psi.ArgumentList.Add(a);
        }
        using var p = Process.Start(psi)!;
        var saida = p.StandardOutput.ReadToEnd();
        Assert.True(p.WaitForExit(60_000), "O Runner não terminou em 60 s.");

        Assert.Contains("iguais=sim", saida);
        Assert.Contains("resultado=PASSOU", saida);
        Assert.Equal(0, p.ExitCode);
    }
}

/// <summary>Ignora o teste quando os insumos baixados do spike não existem nesta máquina.</summary>
public sealed class FactComInsumosAttribute : FactAttribute
{
    public FactComInsumosAttribute(string nucleo, string rom)
    {
        if (!File.Exists(InsumosSpike.Nucleo(nucleo)) || !File.Exists(InsumosSpike.Jogo(rom)))
        {
            Skip = $"Insumos do spike ausentes ({nucleo}, {rom}). Rode desktop\\scripts\\baixar-spike-runner.ps1.";
        }
    }
}

internal static class InsumosSpike
{
    private static readonly string Pasta = Path.Combine(RaizRepositorio(), "roms", "_spike");

    public static string Nucleo(string dll) => Path.Combine(Pasta, "nucleos", dll);

    public static string Jogo(string rom) => Path.Combine(Pasta, "jogos", rom);

    public static bool Existem(string nucleo, string rom) => File.Exists(Nucleo(nucleo)) && File.Exists(Jogo(rom));

    private static string RaizRepositorio()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            // Arkyn.slnx no repositório do app; Arkyn.Runner.slnx no fonte público do Runner (T-137).
            if (File.Exists(Path.Combine(d.FullName, "desktop", "Arkyn.slnx")) || File.Exists(Path.Combine(d.FullName, "desktop", "Arkyn.Runner.slnx")))
            {
                return d.FullName;
            }
        }
        return AppContext.BaseDirectory;
    }
}

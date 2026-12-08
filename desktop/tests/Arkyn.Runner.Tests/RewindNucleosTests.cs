// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;

namespace Arkyn.Runner.Tests;

/// <summary>
/// T-006 com os núcleos de verdade: 5 s de capturas no anel, depois desempilha tudo e confere cada estado pelo
/// SHA-256 guardado na captura (<c>Arkyn.Runner.exe --medir-rewind</c>, um processo por núcleo). Sem os insumos de
/// <c>desktop\scripts\baixar-spike-runner.ps1</c>, fica como ignorado.
/// </summary>
public class RewindNucleosTests
{
    [FactComInsumos("fceumm_libretro.dll", "thwaite.nes")]
    public void FCEUmm() => Provar("fceumm_libretro.dll", "thwaite.nes");

    [FactComInsumos("snes9x_libretro.dll", "shmup.sfc")]
    public void Snes9x() => Provar("snes9x_libretro.dll", "shmup.sfc");

    [FactComInsumos("genesis_plus_gx_libretro.dll", "alexvsbus.md")]
    public void Genesis_Plus_GX() => Provar("genesis_plus_gx_libretro.dll", "alexvsbus.md");

    [FactComInsumos("gambatte_libretro.dll", "libbet.gb")]
    public void Gambatte() => Provar("gambatte_libretro.dll", "libbet.gb");

    [FactComInsumos("mgba_libretro.dll", "BlindJump.gba")]
    public void MGBA() => Provar("mgba_libretro.dll", "BlindJump.gba");

    [FactComInsumos("pcsx_rearmed_libretro.dll", "TETRADE_PSX.cue")]
    public void PCSX_ReARMed() => Provar("pcsx_rearmed_libretro.dll", "TETRADE_PSX.cue", inicio: 900);

    private static void Provar(string nucleo, string rom, int inicio = 200)
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "Arkyn.Runner.exe");
        var log = Path.Combine(Path.GetTempPath(), "Arkyn", $"teste-rewind-{Path.GetFileNameWithoutExtension(rom)}.log");
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        string[] args = ["--medir-rewind", "--segundos", "5", "--chave", "30", "--ticks", "60", "--inicio", inicio.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "--nucleo", InsumosSpike.Nucleo(nucleo), "--rom", InsumosSpike.Jogo(rom), "--log", log];
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }
        using var p = Process.Start(psi)!;
        var saida = p.StandardOutput.ReadToEnd();
        Assert.True(p.WaitForExit(120_000), "O Runner não terminou em 120 s.");

        Assert.Contains("estados errados 0/300", saida);
        Assert.Contains("erradas=0", saida);
        Assert.Equal(0, p.ExitCode);
    }
}

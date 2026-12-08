// SPDX-License-Identifier: GPL-2.0-or-later
namespace Arkyn.Runner.Tests;

public class EsqueletoTests
{
    [Fact]
    public void SDL3_nativa_acompanha_o_Runner()
    {
        var sdl = Path.Combine(AppContext.BaseDirectory, "runtimes", "win-x64", "native", "SDL3.dll");
        Assert.True(File.Exists(sdl), $"SDL3.dll não encontrada em {sdl}");
    }
}

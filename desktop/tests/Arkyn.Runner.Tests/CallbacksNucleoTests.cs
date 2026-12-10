// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Arkyn.Runner.Libretro;

namespace Arkyn.Runner.Tests;

/// <summary>
/// T-147 (A-12): um callback do núcleo que lança não derruba o Runner. Com <c>--falhar-entrada</c>, a entrada que o
/// núcleo vê lança no <c>input_poll</c> e no <c>input_state</c> a cada quadro: a 1ª falha de cada um vira uma linha de
/// erro no log, as outras só contam, e o jogo segue até o fim pelo tempo (código 0). Sem tela (SDL offscreen + áudio
/// dummy) e fora do paralelismo, com as medições da aceleração.
/// </summary>
[Collection(nameof(AceleracaoNucleosTests))]
public partial class CallbacksNucleoTests
{
    [FactComInsumos("gambatte_libretro.dll", "libbet.gb")]
    public void Entrada_que_lanca_vira_linha_no_log_e_o_jogo_segue()
    {
        var (codigo, saida) = Rodar("gambatte_libretro.dll", "libbet.gb", "--janela", "--segundos", "4", "--falhar-entrada");

        Assert.Equal(0, codigo);
        // Uma linha por callback (a 1ª falha), com a causa; nada de FailFast.
        Assert.Single(Regex.Matches(saida, @"Callback de entrada \(poll\) do núcleo lançou exceção"));
        Assert.Contains("falha de teste no input_poll", saida);
        Assert.Single(Regex.Matches(saida, @"Callback de entrada \(estado\) do núcleo lançou exceção"));
        // O jogo seguiu: o laço chegou ao resumo, e o núcleo continuou chamando a entrada quadro a quadro.
        Assert.Contains("---- Resumo ----", saida);
        var falhas = RegexFalhasPoll().Match(saida);
        Assert.True(falhas.Success, saida);
        Assert.True(int.Parse(falhas.Groups[1].Value, CultureInfo.InvariantCulture) >= 30, falhas.Value);
    }

    [Fact]
    public void Registrar_conta_toda_falha_e_nunca_lanca()
    {
        FalhasCallback.Zerar();

        for (var i = 0; i < 3; i++)
        {
            FalhasCallback.Registrar(CallbackNucleo.Video, new InvalidOperationException("pitch inesperado"));
        }

        Assert.Equal(3, FalhasCallback.Vezes(CallbackNucleo.Video));
        Assert.Equal(0, FalhasCallback.Vezes(CallbackNucleo.AudioLote));
        FalhasCallback.Zerar();
    }

    private static (int Codigo, string Saida) Rodar(string nucleo, string rom, params string[] extras)
    {
        var psi = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "Arkyn.Runner.exe"))
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.Environment["SDL_VIDEO_DRIVER"] = "offscreen";
        psi.Environment["SDL_AUDIO_DRIVER"] = "dummy";
        var log = Path.Combine(Path.GetTempPath(), "Arkyn", $"teste-callbacks-{Guid.NewGuid():N}.log");
        foreach (var a in (string[])["--nucleo", InsumosSpike.Nucleo(nucleo), "--rom", InsumosSpike.Jogo(rom), "--volume", "0", "--log", log, .. extras])
        {
            psi.ArgumentList.Add(a);
        }
        using var p = Process.Start(psi)!;
        var erro = p.StandardError.ReadToEndAsync();
        var saida = p.StandardOutput.ReadToEnd();
        Assert.True(p.WaitForExit(60_000), "O Runner não terminou em 60 s.");
        _ = erro.Result;
        File.Delete(log);
        return (p.ExitCode, saida);
    }

    [GeneratedRegex(@"Callback de entrada \(poll\) do núcleo: (\d+) falha")]
    private static partial Regex RegexFalhasPoll();
}

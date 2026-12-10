// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Arkyn.Core.Contrato;
using Arkyn.Core.Contrato.Pipe;
using Arkyn.Core.Contrato.Ponte;

namespace Arkyn.Runner.Tests;

/// <summary>
/// T-030 no laço de verdade (exe do Runner pelo pedido, SDL offscreen + áudio dummy): o M1 segurado sozinho
/// (<c>--rewind-aos</c>, o mesmo caminho do aperto e do soltar) volta o que segurou, e sistema sem
/// <c>recursos.rewind</c> ignora o M1. Fora do paralelismo, junto com as medições da aceleração.
/// </summary>
[Collection(nameof(AceleracaoNucleosTests))]
public partial class RewindLacoNucleosTests : IDisposable
{
    private readonly string _pasta = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Arkyn", "testes-t030", Guid.NewGuid().ToString("N"))).FullName;

    [FactComInsumos("gambatte_libretro.dll", "libbet.gb")]
    public void Segurar_10s_volta_10s_de_jogo_e_soltar_retoma_a_1x()
    {
        var (codigo, saida) = Rodar(Pedido(rewind: true), "--segundos", "24", "--rewind-aos", "12", "--segurar-rewind", "10");

        Assert.Equal(0, codigo);
        Assert.Contains("Rewind: anel aquecido", saida);
        var m = RegexSoltou().Match(saida);
        Assert.True(m.Success, saida);
        var segurou = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        var voltou = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        Assert.InRange(segurou, 9.9, 10.1);
        Assert.True(Math.Abs(voltou - 10) <= 0.5, $"segurou {segurou:0.00} s e voltou {voltou:0.00} s de jogo\n{saida}");
        // Soltou: o jogo volta a capturar (o anel cresce de novo) até o fim.
        Assert.Matches(@"rewind=\d+cap/[1-9]", saida[m.Index..]);
    }

    [FactComInsumos("gambatte_libretro.dll", "libbet.gb")]
    public void Sistema_sem_rewind_ignora_o_M1()
    {
        var (codigo, saida) = Rodar(Pedido(rewind: false), "--segundos", "3", "--rewind-aos", "1", "--segurar-rewind", "1");

        Assert.Equal(0, codigo);
        Assert.Contains("M1 ignorado", saida);
        Assert.DoesNotContain("Rewind: voltando", saida);
        Assert.DoesNotContain("rewind=", saida);
    }

    private string Pedido(bool rewind)
    {
        var p = new PedidoJogo(
            new JogoPedido(1, InsumosSpike.Jogo("libbet.gb"), SistemaId.Gb, "c-teste", 0, "Jogo de teste"),
            new NucleoPedido(InsumosSpike.Nucleo("gambatte_libretro.dll"), "teste", new Dictionary<string, string>()),
            new PastasPedido(Path.Combine(_pasta, "bios"), Path.Combine(_pasta, "saves"), Path.Combine(_pasta, "tmp"), Path.Combine(_pasta, "capturas")),
            false,
            new Recursos(rewind, [1, 2, 4, 6, 8, 12], 10),
            new RewindPedido(30, 1, 512),
            Volume: 0,
            new EntradaPedido(AnalogicoNoDirecional: true),
            AjustesImagem.Padrao); // v12
        var arquivo = Path.Combine(_pasta, $"pedido-{Guid.NewGuid():N}.json");
        File.WriteAllText(arquivo, JsonSerializer.Serialize(p, JsonPonte.Opcoes));
        return arquivo;
    }

    private (int Codigo, string Saida) Rodar(string pedido, params string[] extras)
    {
        var psi = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "Arkyn.Runner.exe"))
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
        };
        foreach (var a in (string[])["--pedido", pedido, "--janela", "--log", Path.Combine(_pasta, "runner.log"), .. extras])
        {
            psi.ArgumentList.Add(a);
        }
        psi.Environment["SDL_VIDEO_DRIVER"] = "offscreen";
        psi.Environment["SDL_AUDIO_DRIVER"] = "dummy";
        using var p = Process.Start(psi)!;
        var saida = p.StandardOutput.ReadToEnd();
        Assert.True(p.WaitForExit(90_000), "O Runner não terminou em 90 s.");
        return (p.ExitCode, saida);
    }

    [GeneratedRegex(@"Rewind: soltou; segurou (\d+\.\d+) s, voltou (\d+\.\d+) s de jogo")]
    private static partial Regex RegexSoltou();

    public void Dispose()
    {
        try
        {
            Directory.Delete(_pasta, recursive: true);
        }
        catch (IOException)
        {
            // o Windows às vezes segura o arquivo de log por um instante depois de o processo sair
        }
    }
}

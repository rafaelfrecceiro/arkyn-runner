// SPDX-License-Identifier: GPL-2.0-or-later
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Arkyn.Core.Contrato;
using Arkyn.Core.Contrato.Pipe;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Runner.Energia;

namespace Arkyn.Runner.Tests;

/// <summary>
/// Aceite da T-034 com o <c>Arkyn.Runner.exe</c> de verdade (modo de produção, drivers <c>offscreen</c>/<c>dummy</c>),
/// sem apagar a tela nem suspender o PC: o teste manda para a janela de energia do Runner o mesmo
/// <c>WM_POWERBROADCAST</c> que o Windows manda (o <c>POWERBROADCAST_SETTING</c> do "tela apagou" o próprio Windows copia
/// para o Runner, como faz com o aviso de verdade). Quando o <c>SendMessage</c> volta, o auto-save já tem de estar no disco, com o jogo ainda aberto.
/// </summary>
[Collection(nameof(ColecaoRunnerEnergia))]
public sealed partial class RunnerEnergiaTests : IDisposable
{
    private readonly string _pasta = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Arkyn", "testes-t034", Guid.NewGuid().ToString("N"))).FullName;

    private string Saves => Path.Combine(_pasta, "saves");

    [FactComInsumos("gambatte_libretro.dll", "libbet.gb")]
    public void Tela_apagando_grava_o_auto_antes_e_pausa_ate_a_tela_voltar()
    {
        using var r = RunnerVivo.Abrir(Pedido(), _pasta);
        Assert.False(File.Exists(Path.Combine(Saves, "auto.state")));

        var resposta = r.MandarAjusteTela(0);

        Assert.Equal(1, resposta); // TRUE: tratado
        Assert.False(r.Processo.HasExited, "o Runner devia continuar aberto (só pausado)");
        AutoNoDisco();
        Assert.True(r.Esperar("Energia: tela apagando: jogo pausado; auto-save gravado"), r.Saida);

        r.MandarAjusteTela(1);
        Assert.True(r.Esperar("Energia: tela de volta: jogo retomado"), r.Saida);
        var (codigo, saida) = r.Fim();
        Assert.Equal(0, codigo);
        Assert.Contains("---- Resumo ----", saida);
    }

    [FactComInsumos("gambatte_libretro.dll", "libbet.gb")]
    public void Suspensao_grava_o_auto_antes_e_a_volta_retoma()
    {
        using var r = RunnerVivo.Abrir(Pedido(), _pasta);

        Assert.Equal(1, r.Mandar(TraducaoEnergia.PbtApmSuspend, 0));

        Assert.False(r.Processo.HasExited);
        AutoNoDisco();
        Assert.True(r.Esperar("Energia: suspendendo: jogo pausado; auto-save gravado"), r.Saida);
        r.Mandar(TraducaoEnergia.PbtApmResumeAutomatic, 0);
        Assert.True(r.Esperar("Energia: voltou da suspensão: jogo retomado"), r.Saida);
        Assert.Equal(0, r.Fim().Codigo);
    }

    [FactComInsumos("gambatte_libretro.dll", "libbet.gb")]
    public void Jogo_pausado_nao_roda_o_nucleo_nem_grava_de_novo()
    {
        using var r = RunnerVivo.Abrir(Pedido(), _pasta);
        r.MandarAjusteTela(0);
        var primeiro = File.ReadAllBytes(Path.Combine(Saves, "auto.state"));
        var gravadoEm = File.GetLastWriteTimeUtc(Path.Combine(Saves, "auto.state"));

        // Apagou de novo (o broadcast e o registro chegam os dois) e depois suspendeu: nada de novo no disco.
        r.MandarAjusteTela(0);
        r.Mandar(TraducaoEnergia.PbtApmSuspend, 0);
        Thread.Sleep(1500); // pausado: a linha de 1 s do laço (que só sai jogando) não aparece
        var linhasPausado = r.LinhasDoLaco;
        Thread.Sleep(1500);

        Assert.Equal(linhasPausado, r.LinhasDoLaco);
        Assert.Equal(gravadoEm, File.GetLastWriteTimeUtc(Path.Combine(Saves, "auto.state")));
        Assert.Equal(primeiro, File.ReadAllBytes(Path.Combine(Saves, "auto.state")));
        Assert.Single(Regex.Matches(r.Saida, "jogo pausado; auto-save gravado"));

        r.Mandar(TraducaoEnergia.PbtApmResumeAutomatic, 0);
        Assert.True(r.Esperar("jogo retomado"), r.Saida);
        Assert.Equal(0, r.Fim().Codigo);
    }

    private void AutoNoDisco()
    {
        foreach (var arquivo in new[] { "auto.state", "auto.json", "auto.png" })
        {
            Assert.True(File.Exists(Path.Combine(Saves, arquivo)), $"{arquivo} não estava no disco quando o aviso voltou ao Windows.");
        }
        var meta = JsonDocument.Parse(File.ReadAllText(Path.Combine(Saves, "auto.json"))).RootElement;
        Assert.Equal("gb", meta.GetProperty("sistema").GetString());
    }

    private string Pedido()
    {
        var p = new PedidoJogo(
            new JogoPedido(1, InsumosSpike.Jogo("libbet.gb"), SistemaId.Gb, "c-teste", 0, "Jogo de teste"),
            new NucleoPedido(InsumosSpike.Nucleo("gambatte_libretro.dll"), "teste", new Dictionary<string, string>()),
            new PastasPedido(Path.Combine(_pasta, "bios"), Saves, Path.Combine(_pasta, "tmp"), Path.Combine(_pasta, "capturas")),
            false,
            new Recursos(true, [1, 2, 4, 6, 8, 12], 10),
            new RewindPedido(30, 1, 512),
            Volume: 0,
            new EntradaPedido(AnalogicoNoDirecional: true),
            AjustesImagem.Padrao); // v12
        var arquivo = Path.Combine(_pasta, "pedido.json");
        File.WriteAllText(arquivo, JsonSerializer.Serialize(p, JsonPonte.Opcoes));
        return arquivo;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_pasta, recursive: true);
        }
        catch (IOException)
        {
            // o log pode ficar preso por um instante depois de o processo sair
        }
    }

    /// <summary>O Runner rodando, com a saída lida linha a linha e a janela de energia achada pelo log.</summary>
    private sealed partial class RunnerVivo : IDisposable
    {
        private readonly ConcurrentQueue<string> _linhas = new();
        private readonly ManualResetEventSlim _chegou = new();

        private RunnerVivo(Process p) => Processo = p;

        public Process Processo { get; }

        public nint Janela { get; private set; }

        public string Saida => string.Join('\n', _linhas);

        /// <summary>Linhas de 1 s do laço (<c>t=   N.0s voltas=...</c>): só saem com o jogo rodando.</summary>
        public int LinhasDoLaco => _linhas.Count(l => l.Contains(" voltas=", StringComparison.Ordinal));

        public static RunnerVivo Abrir(string pedido, string pasta)
        {
            var psi = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "Arkyn.Runner.exe"))
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
            };
            foreach (var a in new[] { "--pedido", pedido, "--segundos", "8", "--janela", "--log", Path.Combine(pasta, "runner.log") })
            {
                psi.ArgumentList.Add(a);
            }
            psi.Environment["SDL_VIDEO_DRIVER"] = "offscreen";
            psi.Environment["SDL_AUDIO_DRIVER"] = "dummy";
            var r = new RunnerVivo(Process.Start(psi)!);
            r.Processo.OutputDataReceived += (_, e) =>
            {
                if (e.Data is not null)
                {
                    r._linhas.Enqueue(e.Data);
                    r._chegou.Set();
                }
            };
            r.Processo.BeginOutputReadLine();
            Assert.True(r.Esperar("Energia: avisos de tela e suspensão registrados"), r.Saida);
            var m = JanelaNoLog().Match(r.Saida);
            r.Janela = nint.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            Assert.True(r.Esperar("Fim do aquecimento"), r.Saida); // laço rodando (e lendo a fila do Windows)
            return r;
        }

        public bool Esperar(string trecho, int ms = 20_000)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                if (_linhas.Any(l => l.Contains(trecho, StringComparison.Ordinal)))
                {
                    return true;
                }
                _chegou.Reset();
                _chegou.Wait(200);
            }
            return false;
        }

        public nint Mandar(nint wParam, nint lParam)
        {
            var ok = SendMessageTimeoutW(Janela, TraducaoEnergia.WmPowerBroadcast, wParam, lParam, SmtoAbortIfHung, 15_000, out var resultado);
            Assert.True(ok != 0, $"SendMessageTimeout falhou ({Marshal.GetLastPInvokeError()}).");
            return resultado;
        }

        /// <summary>
        /// O <c>PBT_POWERSETTINGCHANGE</c> da tela, com o <c>POWERBROADCAST_SETTING</c> na memória do teste: o Windows
        /// conhece essa mensagem e copia a estrutura para o Runner (um ponteiro do Runner faria o próprio teste cair).
        /// </summary>
        public unsafe nint MandarAjusteTela(uint estado)
        {
            fixed (byte* ajuste = TraducaoEnergia.AjusteTela(estado))
            {
                return Mandar(TraducaoEnergia.PbtPowerSettingChange, (nint)ajuste);
            }
        }
        public (int Codigo, string Saida) Fim()
        {
            Assert.True(Processo.WaitForExit(60_000), "O Runner não terminou em 60 s.");
            Processo.WaitForExit(); // esvazia a leitura assíncrona da saída
            return (Processo.ExitCode, Saida);
        }

        public void Dispose()
        {
            if (!Processo.HasExited)
            {
                Processo.Kill();
                Processo.WaitForExit(10_000);
            }
            Processo.Dispose();
            _chegou.Dispose();
        }

        [GeneratedRegex(@"janela 0x([0-9A-F]+)")]
        private static partial Regex JanelaNoLog();
    }

    private const uint SmtoAbortIfHung = 0x0002;

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint SendMessageTimeoutW(nint hwnd, uint msg, nint wParam, nint lParam, uint flags, uint timeoutMs, out nint resultado);
}

/// <summary>Os testes de energia com o exe rodam sozinhos (prazos de mensagem e de log).</summary>
[CollectionDefinition(nameof(ColecaoRunnerEnergia), DisableParallelization = true)]
public sealed class ColecaoRunnerEnergia;

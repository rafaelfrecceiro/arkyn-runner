// SPDX-License-Identifier: GPL-2.0-or-later
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Arkyn.Runner.Diagnostico.Hid;

/// <summary>Um relatório de entrada lido de uma coleção, com o carimbo do <see cref="Stopwatch"/>.</summary>
internal sealed record RelatorioHid(long Carimbo, ColecaoHid Colecao, byte[] Dados);

/// <summary>
/// Lê os relatórios de entrada das coleções HID, cada uma numa leitura assíncrona própria (T-091). Abre só para
/// leitura e em modo compartilhado: o Windows dá a cada identificador a sua própria fila de relatórios, então o
/// Armoury Crate, a SDL e o próprio Windows continuam recebendo tudo, e nada é mandado ao aparelho.
/// </summary>
internal sealed class LeitorHid : IDisposable
{
    private const int AcessoNegado = 5;
    private readonly CancellationTokenSource _cts = new();
    private readonly List<FileStream> _abertos = [];
    private readonly List<Task> _leituras = [];

    public ConcurrentQueue<RelatorioHid> Relatorios { get; } = new();

    /// <summary>Coleção que parou de ler (aparelho desconectado, erro do driver).</summary>
    public ConcurrentQueue<string> Avisos { get; } = new();

    /// <summary>Tenta abrir e começar a ler; devolve a situação para o cabeçalho do arquivo e a tela.</summary>
    public string Abrir(ColecaoHid c)
    {
        if (c.Entrada == 0)
        {
            return "sem relatório de entrada (nada para ler)";
        }
        var h = NativoHid.Abrir(c.Caminho, NativoHid.AcessoLeitura);
        if (h.IsInvalid)
        {
            var erro = Marshal.GetLastPInvokeError();
            h.Dispose();
            return erro == AcessoNegado && c.ReservadaPeloWindows
                ? (c.Uso == 0x06 ? "não abre: o Windows reserva o teclado (as teclas aparecem como tecla-raw)" : "não abre: o Windows reserva o mouse")
                : $"não abriu: erro {erro}{(erro == AcessoNegado ? " (acesso negado)" : "")}";
        }
        FileStream fs;
        try
        {
            fs = new FileStream(h, FileAccess.Read, bufferSize: 0, isAsync: true);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            h.Dispose();
            return "não abriu: " + ex.Message;
        }
        _abertos.Add(fs);
        _leituras.Add(Task.Run(() => Ler(c, fs, _cts.Token)));
        return "lendo (só leitura, compartilhado)";
    }

    private async Task Ler(ColecaoHid c, FileStream fs, CancellationToken ct)
    {
        var buf = new byte[c.Entrada];
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var n = await fs.ReadAsync(buf, ct).ConfigureAwait(false);
                if (n <= 0)
                {
                    Avisos.Enqueue($"{c.Rotulo}: a leitura terminou");
                    return;
                }
                Relatorios.Enqueue(new RelatorioHid(Stopwatch.GetTimestamp(), c, buf[..n]));
            }
        }
        catch (OperationCanceledException)
        {
            // fim normal
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or UnauthorizedAccessException)
        {
            if (!ct.IsCancellationRequested)
            {
                Avisos.Enqueue($"{c.Rotulo}: parou de ler ({ex.Message})");
            }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        try
        {
            Task.WaitAll([.. _leituras], TimeSpan.FromSeconds(1));
        }
        catch (AggregateException)
        {
            // as leituras já tratam os próprios erros
        }
        foreach (var fs in _abertos)
        {
            fs.Dispose();
        }
        _cts.Dispose();
    }
}

// SPDX-License-Identifier: GPL-2.0-or-later
using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Arkyn.Core.Contrato.Pipe;
using Arkyn.Runner.Diagnostico;

namespace Arkyn.Runner.Pipe;

/// <summary>
/// Lado do Runner no pipe (§7.2): cliente do pipe que o Shell criou, uma linha JSON por mensagem.
/// Uma thread lê os comandos para uma fila (a thread principal esvazia a cada volta) e outra escreve, para o laço
/// do jogo nunca esperar o pipe. O handle é assíncrono: com handle síncrono, o Windows serializa leitura e escrita
/// no mesmo pipe e a escrita esperaria a leitura bloqueada.
/// </summary>
internal sealed class CanalPipe : IDisposable
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly NamedPipeClientStream _pipe;
    private readonly ConcurrentQueue<ComandoShell> _comandos = new();
    private readonly BlockingCollection<string> _saida = new();
    private readonly Thread _leitora;
    private readonly Thread _escritora;
    private volatile bool _fechado;

    private CanalPipe(NamedPipeClientStream pipe)
    {
        _pipe = pipe;
        PidShell = Painel.Foco.PidDoServidor(pipe.SafePipeHandle);
        _leitora = new Thread(Ler) { IsBackground = true, Name = "pipe-leitura" };
        _escritora = new Thread(Escrever) { IsBackground = true, Name = "pipe-escrita" };
        _leitora.Start();
        _escritora.Start();
    }

    /// <summary>Processo do outro lado (o Shell), para o <c>AllowSetForegroundWindow</c>.</summary>
    public int PidShell { get; }

    /// <summary>O Shell fechou o pipe (ou morreu): o Runner deve sair.</summary>
    public bool Fechado => _fechado;

    /// <summary>Chamado na thread de leitura quando chega um comando (o laço acorda a SDL com um evento).</summary>
    /// <remarks>Desligado no <see cref="Dispose"/>; uma exceção dele vai para o log, nunca para fora da thread.</remarks>
    public Action? Chegou
    {
        get => Volatile.Read(ref _chegou);
        set => Volatile.Write(ref _chegou, value);
    }

    private Action? _chegou;

    public static CanalPipe Conectar(string nome, TimeSpan prazo)
    {
        var pipe = new NamedPipeClientStream(".", nome, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        pipe.Connect(prazo);
        return new CanalPipe(pipe);
    }

    public void Enviar(MensagemRunner mensagem)
    {
        try
        {
            _saida.Add(JsonPipe.Linha(mensagem));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            // canal já fechado (resposta de um salvar que terminou depois do fim): não há mais quem leia
        }
    }

    public bool TentarLer(out ComandoShell comando) => _comandos.TryDequeue(out comando!);

    private void Ler()
    {
        try
        {
            // Linha inválida, grande demais ou fora do contrato é bug nosso: log de erro e a sessão segue (§7.2 v2).
            var leitor = new LeitorLinhas(_pipe);
            while (leitor.Ler() is { } linha)
            {
                if (!linha.Valida)
                {
                    Log.Erro($"Pipe: {linha.Problema}, descartada.");
                    continue;
                }
                try
                {
                    _comandos.Enqueue(JsonPipe.LerDoShell(linha.Texto!));
                }
                catch (JsonException ex)
                {
                    Log.Erro($"Pipe: comando fora do contrato descartado ({ex.Message}): {Resumo(linha.Texto!)}");
                    continue;
                }
                Avisar();
            }
        }
        catch (IOException)
        {
            // pipe quebrado: o Shell foi embora
        }
        catch (ObjectDisposedException)
        {
        }
        _fechado = true;
        Avisar();
    }

    /// <summary>
    /// Chama o <see cref="Chegou"/> do dono, que roda nesta thread: uma exceção dele não pode derrubar o processo
    /// (B-004: o modo de teste já tinha descartado o evento do callback e o Runner saía com 0xE0434352).
    /// </summary>
    private void Avisar()
    {
        try
        {
            Volatile.Read(ref _chegou)?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Erro($"Pipe: o aviso de comando falhou ({ex.GetType().Name}: {ex.Message}).");
        }
    }

    private void Escrever()
    {
        try
        {
            using var escritor = new StreamWriter(_pipe, Utf8, leaveOpen: true) { NewLine = "\n", AutoFlush = true };
            foreach (var linha in _saida.GetConsumingEnumerable())
            {
                escritor.WriteLine(linha);
            }
        }
        catch (IOException)
        {
            _fechado = true;
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private static string Resumo(string linha) => linha.Length > 200 ? linha[..200] + "…" : linha;

    /// <summary>Esvazia a fila de saída (até o prazo) e fecha.</summary>
    public void Dispose()
    {
        // O dono pode descartar o que o Chegou usa logo depois disto: nenhum aviso sai daqui em diante (B-004).
        Volatile.Write(ref _chegou, null);
        _saida.CompleteAdding();
        _escritora.Join(TimeSpan.FromSeconds(2));
        _pipe.Dispose();
        _leitora.Join(TimeSpan.FromSeconds(1));
        _saida.Dispose();
    }
}

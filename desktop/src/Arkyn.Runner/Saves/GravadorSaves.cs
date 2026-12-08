// SPDX-License-Identifier: GPL-2.0-or-later
using System.Collections.Concurrent;
using Arkyn.Core.Slots;
using Arkyn.Runner.Diagnostico;

namespace Arkyn.Runner.Saves;

/// <summary>
/// Thread que grava os saves (§6.4): recebe cópias dos bytes (ou um trabalho com as cópias já feitas) e grava com
/// <see cref="GravacaoAtomica"/>, para o laço do jogo nunca esperar o disco. A fila é uma só e em ordem: um
/// <c>salvar</c> seguido de <c>carregar</c> do mesmo slot vê o arquivo novo depois de <see cref="Esvaziar"/>.
/// </summary>
internal sealed class GravadorSaves : IDisposable
{
    private readonly BlockingCollection<(Action Trabalho, TaskCompletionSource Feito)> _fila = new();
    private readonly Thread _thread;

    public GravadorSaves()
    {
        _thread = new Thread(Rodar) { IsBackground = true, Name = "saves" };
        _thread.Start();
    }

    /// <summary>Quantas gravações de arquivo terminaram (para os testes e o log).</summary>
    public int Gravados { get; private set; }

    /// <summary>Enfileira; <paramref name="dados"/> passa a ser do gravador (o chamador entrega uma cópia).</summary>
    public Task Enfileirar(string caminho, byte[] dados) => Executar(() =>
    {
        try
        {
            GravacaoAtomica.Gravar(caminho, dados);
            Gravados++;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Erro($"Save não gravado ({caminho}): {ex.Message}");
        }
    });

    /// <summary>
    /// Roda <paramref name="trabalho"/> na thread de saves, na ordem da fila. Exceção do trabalho vai para a
    /// <see cref="Task"/> devolvida (o gravador continua).
    /// </summary>
    public Task Executar(Action trabalho)
    {
        var feito = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _fila.Add((trabalho, feito));
        return feito.Task;
    }

    /// <summary>Espera o que já está na fila ser gravado (até o prazo).</summary>
    public bool Esvaziar(TimeSpan prazo) => Executar(() => { }).Wait(prazo);

    private void Rodar()
    {
        foreach (var (trabalho, feito) in _fila.GetConsumingEnumerable())
        {
            try
            {
                trabalho();
                feito.TrySetResult();
            }
            catch (Exception ex)
            {
                feito.TrySetException(ex);
            }
        }
    }

    public void Dispose()
    {
        _fila.CompleteAdding();
        if (!_thread.Join(TimeSpan.FromSeconds(5)))
        {
            Log.Erro("A gravação dos saves não terminou em 5 s.");
        }
        _fila.Dispose();
    }
}

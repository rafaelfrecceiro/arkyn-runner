// SPDX-License-Identifier: GPL-2.0-or-later
using System.IO.Pipes;
using Arkyn.Runner.Pipe;

namespace Arkyn.Runner.Tests;

/// <summary>
/// B-004: o Runner caía na saída (0xE0434352, <c>ObjectDisposedException</c> na thread do pipe) quando a thread de
/// leitura chamava o <c>Chegou</c> do dono depois de ele já ter descartado o que o callback usa.
/// </summary>
public class CanalPipeTests
{
    [Fact]
    public async Task Chegou_nao_e_chamado_depois_que_o_dono_pede_o_Dispose_B004()
    {
        var nome = $"arkyn-teste-{Guid.NewGuid():N}";
        await using var servidor = new NamedPipeServerStream(nome, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, 64 * 1024, 64 * 1024);
        var conexao = servidor.WaitForConnectionAsync();
        var canal = CanalPipe.Conectar(nome, TimeSpan.FromSeconds(5));
        await conexao.WaitAsync(TimeSpan.FromSeconds(5));
        var depoisDoDispose = 0;
        var descartando = false;
        canal.Chegou = () =>
        {
            if (Volatile.Read(ref descartando))
            {
                Interlocked.Increment(ref depoisDoDispose); // o dono já pode ter descartado o evento do callback
            }
        };

        Volatile.Write(ref descartando, true);
        canal.Dispose();

        Assert.Equal(0, depoisDoDispose);
    }

    [Fact]
    public async Task Excecao_no_Chegou_nao_derruba_a_thread_de_leitura()
    {
        var nome = $"arkyn-teste-{Guid.NewGuid():N}";
        await using var servidor = new NamedPipeServerStream(nome, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, 64 * 1024, 64 * 1024);
        var conexao = servidor.WaitForConnectionAsync();
        using var canal = CanalPipe.Conectar(nome, TimeSpan.FromSeconds(5));
        await conexao.WaitAsync(TimeSpan.FromSeconds(5));
        canal.Chegou = () => throw new ObjectDisposedException("evento");

        await servidor.WriteAsync("{\"c\":\"retomar\"}\n{\"c\":\"sair\"}\n"u8.ToArray());
        await servidor.FlushAsync();

        var comandos = new List<string>();
        for (var i = 0; i < 100 && comandos.Count < 2; i++)
        {
            while (canal.TentarLer(out var c))
            {
                comandos.Add(c.GetType().Name);
            }
            await Task.Delay(20);
        }
        Assert.Equal(["ShellRetomar", "ShellSair"], comandos); // a 2ª linha chegou: a thread sobreviveu à 1ª exceção
    }
}

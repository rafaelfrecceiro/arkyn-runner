// SPDX-License-Identifier: GPL-2.0-or-later
using System.Collections.Concurrent;
using Arkyn.Core.Contrato.Pipe;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Core.Slots;
using Arkyn.Runner.Pipe;
using Arkyn.Runner.Saves;

namespace Arkyn.Runner.Tests;

/// <summary>T-021: comandos do Shell no Runner (§7.2 v2) e as respostas <c>slot</c> (com a ação) e <c>erro</c>.</summary>
public sealed class TratadorComandosTests : IDisposable
{
    private readonly string _pasta = Path.Combine(Path.GetTempPath(), "Arkyn", "testes-tratador", Guid.NewGuid().ToString("N"));
    private readonly GravadorSaves _gravador = new();
    private readonly FonteEstadoFalsa _fonte = new();
    private readonly BlockingCollection<MensagemRunner> _enviadas = [];

    private TratadorComandos Tratador(bool comSlots = true) => new(
        _enviadas.Add,
        comSlots ? new SlotsJogo(new RepositorioSlots(_pasta, 10, new IdentidadeNucleo("Falso", "1", SistemaId.Snes)), _gravador, _fonte) : null,
        [1, 2, 4, 6, 8, 12],
        12);

    private static NumeroSlot S(int n) => NumeroSlot.De(n);

    [Fact]
    public void Salvar_responde_salvo_quando_o_trio_esta_no_disco()
    {
        var t = Tratador();

        Assert.Equal(AcaoLaco.Nada, t.Tratar(new ShellSalvar(S(3), Substituir: false)));

        Assert.Equal(new RunnerSlot(AcaoSlot.Salvo, S(3)), Proxima());
        Assert.True(File.Exists(Path.Combine(_pasta, "slot-03.json")));
    }

    [Fact]
    public void Salvar_ocupado_sem_substituir_responde_SLOT_OCUPADO()
    {
        var t = Tratador();
        t.Tratar(new ShellSalvar(S(3), Substituir: false));
        Proxima();

        t.Tratar(new ShellSalvar(S(3), Substituir: false));

        var erro = Assert.IsType<RunnerErro>(Proxima());
        Assert.Equal(CodigoErro.SlotOcupado, erro.Codigo);
        Assert.Equal("O slot 3 já tem um save. Confirme para substituir.", erro.Mensagem);
    }

    [Fact]
    public void Carregar_que_da_certo_responde_carregado_e_retoma()
    {
        var t = Tratador();
        _fonte.Estado = [5, 4, 3];
        t.Tratar(new ShellSalvar(S(1), Substituir: false));
        Proxima();

        Assert.Equal(AcaoLaco.Retomar, t.Tratar(new ShellCarregar(S(1))));

        Assert.Equal(new RunnerSlot(AcaoSlot.Carregado, S(1)), Proxima());
        Assert.Equal([5, 4, 3], _fonte.Desserializado);
    }

    [Fact]
    public void Carregar_que_falha_responde_erro_e_o_painel_fica_aberto()
    {
        var t = Tratador();

        Assert.Equal(AcaoLaco.Nada, t.Tratar(new ShellCarregar(NumeroSlot.Auto)));

        Assert.Equal(CodigoErro.Invalido, Assert.IsType<RunnerErro>(Proxima()).Codigo);
    }

    [Fact]
    public void Apagar_responde_apagado()
    {
        var t = Tratador();
        t.Tratar(new ShellSalvar(S(2), Substituir: false));
        Proxima();

        t.Tratar(new ShellApagar(S(2)));

        Assert.Equal(new RunnerSlot(AcaoSlot.Apagado, S(2)), Proxima());
        Assert.False(File.Exists(Path.Combine(_pasta, "slot-02.json")));
    }

    [Fact]
    public void Velocidade_so_entre_as_do_sistema()
    {
        var t = Tratador();

        t.Tratar(new ShellVelocidade(6));
        Assert.Equal(6, t.Velocidade);
        Assert.Empty(_enviadas);

        t.Tratar(new ShellVelocidade(3));
        Assert.Equal(6, t.Velocidade);
        Assert.Equal(CodigoErro.Invalido, Assert.IsType<RunnerErro>(Proxima()).Codigo);
    }

    [Fact]
    public void Retomar_e_sair_viram_acoes_do_laco_e_jogo_sem_slots_responde_INVALIDO()
    {
        Assert.Equal(AcaoLaco.Retomar, Tratador().Tratar(new ShellRetomar()));
        Assert.Equal(AcaoLaco.Sair, Tratador().Tratar(new ShellSair()));

        Tratador(comSlots: false).Tratar(new ShellSalvar(S(1), Substituir: true));

        Assert.Equal(CodigoErro.Invalido, Assert.IsType<RunnerErro>(Proxima()).Codigo);
    }

    [Fact]
    public void Reiniciar_vira_acao_do_laco_sem_resposta_no_pipe()
    {
        Assert.Equal(AcaoLaco.Reiniciar, Tratador().Tratar(new ShellReiniciar()));
        Assert.Equal(AcaoLaco.Reiniciar, Tratador(comSlots: false).Tratar(new ShellReiniciar())); // jogo sem saves também reinicia

        Assert.Empty(_enviadas);
    }

    private MensagemRunner Proxima() =>
        _enviadas.TryTake(out var m, TimeSpan.FromSeconds(5)) ? m : throw new TimeoutException("Nenhuma mensagem do Runner em 5 s.");

    public void Dispose()
    {
        _gravador.Dispose();
        _enviadas.Dispose();
        if (Directory.Exists(_pasta))
        {
            Directory.Delete(_pasta, recursive: true);
        }
    }
}

// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Core.Slots;
using Arkyn.Runner.Saves;

namespace Arkyn.Runner.Tests;

/// <summary>T-020: slots do Runner sobre o repositório do Core, com a gravação na thread de saves.</summary>
public sealed class SlotsJogoTests : IDisposable
{
    private readonly string _pasta = Path.Combine(Path.GetTempPath(), "Arkyn", "testes-slots-runner", Guid.NewGuid().ToString("N"));
    private readonly GravadorSaves _gravador = new();
    private readonly FonteEstadoFalsa _fonte = new();

    private SlotsJogo Slots(string versao = "1.0") =>
        new(new RepositorioSlots(_pasta, 10, new IdentidadeNucleo("Falso", versao, SistemaId.Gb)), _gravador, _fonte);

    private static NumeroSlot S(int n) => NumeroSlot.De(n);

    [Fact]
    public async Task TempoS_e_lido_no_momento_do_pedido_e_vai_para_o_slot_e_o_auto()
    {
        long tempo = 1000;
        var slots = new SlotsJogo(new RepositorioSlots(_pasta, 10, new IdentidadeNucleo("Falso", "1.0", SistemaId.Gb)), _gravador, _fonte, () => tempo);

        var salvar = slots.Salvar(S(1), substituir: false);
        tempo = 1500; // o que vale é o tempo do pedido, não o da gravação no disco
        Assert.Null(await salvar);
        Assert.Null(await slots.SalvarAuto());

        Assert.Equal(1000, slots.Repositorio.Ler(S(1))!.TempoS);
        Assert.Equal(1500, slots.Repositorio.Ler(NumeroSlot.Auto)!.TempoS);
        Assert.Null(Slots().Repositorio.Ler(S(2))?.TempoS);
    }

    [Fact]
    public async Task Salvar_em_segundo_plano_e_carregar_logo_depois_ve_o_arquivo_novo()
    {
        var slots = Slots();
        _fonte.Estado = [1, 2, 3];

        var salvar = slots.Salvar(S(3), substituir: false);
        _fonte.Estado = [9]; // o que vale é o estado do momento do pedido
        var erroCarregar = slots.Carregar(S(3)); // espera a fila de saves

        Assert.Null(await salvar);
        Assert.Null(erroCarregar);
        Assert.Equal([1, 2, 3], _fonte.Desserializado);
        Assert.True(new FileInfo(Path.Combine(_pasta, "slot-03.png")).Length > 0);
    }

    [Fact]
    public async Task Ocupado_sem_substituir_volta_SLOT_OCUPADO()
    {
        var slots = Slots();
        Assert.Null(await slots.Salvar(S(1), substituir: false));

        var erro = await slots.Salvar(S(1), substituir: false);

        Assert.Equal(CodigoErro.SlotOcupado, erro?.Codigo);
        Assert.Null(await slots.Salvar(S(1), substituir: true));
    }

    [Fact]
    public async Task Nucleo_que_nao_serializa_volta_INTERNO_sem_gravar()
    {
        _fonte.Estado = null;

        var erro = await Slots().Salvar(S(2), substituir: false);

        Assert.Equal(CodigoErro.Interno, erro?.Codigo);
        Assert.False(Directory.Exists(_pasta));
    }

    [Fact]
    public async Task Versao_diferente_ou_nucleo_que_recusa_o_estado_volta_SAVE_INCOMPATIVEL()
    {
        Assert.Null(await Slots().SalvarAuto());

        Assert.Equal(CodigoErro.SaveIncompativel, Slots("2.0").Carregar(NumeroSlot.Auto)?.Codigo);
        _fonte.Aceita = false;
        Assert.Equal(CodigoErro.SaveIncompativel, Slots().Carregar(NumeroSlot.Auto)?.Codigo);
    }

    [Fact]
    public void Apagar_espera_a_gravacao_e_deixa_o_slot_vazio()
    {
        var slots = Slots();
        _ = slots.Salvar(S(4), substituir: false);

        Assert.Null(slots.Apagar(S(4)));

        Assert.Null(slots.Repositorio.Ler(S(4)));
        Assert.Equal(CodigoErro.Invalido, slots.Apagar(NumeroSlot.Auto)?.Codigo);
    }

    public void Dispose()
    {
        _gravador.Dispose();
        if (Directory.Exists(_pasta))
        {
            Directory.Delete(_pasta, recursive: true);
        }
    }
}

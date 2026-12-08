// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Slots;
using Arkyn.Runner.Saves;

namespace Arkyn.Runner.Tests;

/// <summary>T-019: o <c>.srm</c> sai da memória do núcleo, vai para o disco de forma atômica e volta na próxima sessão.</summary>
public sealed class SramTests : IDisposable
{
    private readonly string _pasta = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Arkyn", "testes-sram", Guid.NewGuid().ToString("N"))).FullName;
    private readonly GravadorSaves _gravador = new();

    private string Srm => Path.Combine(_pasta, "c-1a2b3c4d.srm");

    [Fact]
    public void Sobrevive_a_sair_e_voltar()
    {
        // Sessão 1: sem .srm; o jogo escreve na SAVE_RAM; ao sair, grava.
        var memoria1 = new byte[8192];
        var sessao1 = new Sram(Srm, _gravador);
        sessao1.Carregar(memoria1);
        memoria1[0] = 0xAB;
        memoria1[^1] = 0xCD;
        Assert.True(sessao1.Gravar(memoria1));
        Assert.True(_gravador.Esvaziar(TimeSpan.FromSeconds(5)));

        // Sessão 2: a memória nova (zerada pelo núcleo) recebe o .srm logo depois do retro_load_game.
        var memoria2 = new byte[8192];
        new Sram(Srm, _gravador).Carregar(memoria2);

        Assert.Equal(memoria1, memoria2);
        Assert.False(File.Exists(Srm + ".tmp"));
    }

    [Fact]
    public void So_grava_quando_a_memoria_muda()
    {
        var memoria = new byte[64];
        var sram = new Sram(Srm, _gravador);
        sram.Carregar(memoria);

        Assert.False(sram.Gravar(memoria)); // nada mudou: nem cria o arquivo
        memoria[3] = 1;
        Assert.True(sram.Gravar(memoria));
        Assert.False(sram.Gravar(memoria));
        Assert.True(_gravador.Esvaziar(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, _gravador.Gravados);
    }

    [Fact]
    public void Grava_a_cada_30_s_de_relogio_se_mudou()
    {
        var memoria = new byte[64];
        var sram = new Sram(Srm, _gravador);
        sram.Carregar(memoria);
        memoria[0] = 9;

        sram.Talvez(memoria, 29.9);
        Assert.True(_gravador.Esvaziar(TimeSpan.FromSeconds(5)));
        Assert.False(File.Exists(Srm));

        sram.Talvez(memoria, 30.0);
        Assert.True(_gravador.Esvaziar(TimeSpan.FromSeconds(5)));
        Assert.Equal(memoria, File.ReadAllBytes(Srm));
    }

    [Fact]
    public void Srm_de_tamanho_diferente_copia_o_que_cabe()
    {
        File.WriteAllBytes(Srm, [1, 2, 3, 4]);
        var memoria = new byte[2];

        new Sram(Srm, _gravador).Carregar(memoria);

        Assert.Equal(new byte[] { 1, 2 }, memoria);
    }

    [Fact]
    public void Nucleo_sem_save_ram_nao_faz_nada()
    {
        var sram = new Sram(Srm, _gravador);
        sram.Carregar([]);

        Assert.False(sram.Gravar([]));
        Assert.False(File.Exists(Srm));
    }

    [Fact]
    public void Gravacao_atomica_troca_o_arquivo_inteiro()
    {
        File.WriteAllBytes(Srm, [1, 1, 1]);
        File.WriteAllBytes(Srm + ".tmp", [7]); // sobra de uma queda anterior: é sobrescrita

        GravacaoAtomica.Gravar(Srm, [2, 2]);

        Assert.Equal(new byte[] { 2, 2 }, File.ReadAllBytes(Srm));
        Assert.False(File.Exists(Srm + ".tmp"));
    }

    public void Dispose()
    {
        _gravador.Dispose();
        Directory.Delete(_pasta, recursive: true);
    }
}

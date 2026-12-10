// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Laco;

namespace Arkyn.Runner.Tests;

/// <summary>
/// T-147: a ordem do passo do quadro (entrada → núcleo, com o áudio de cada <c>retro_run</c> → captura → atalhos do
/// <c>input_poll</c> → medição da volta → vídeo), com etapas falsas que anotam cada chamada num diário comum.
/// </summary>
public class PassoQuadroTests
{
    [Fact]
    public void A_1x_cada_quadro_de_relogio_roda_o_nucleo_poe_o_som_na_fila_e_captura_antes_do_video()
    {
        var f = new Falsos(quadrosRelogio: 2, velocidade: 1);

        Assert.True(f.Passo().Executar());

        Assert.Equal<string>(
            ["entrada", "ritmo", "nucleo", "som(4)", "descartar", "captura(1)", "nucleo", "som(4)", "descartar", "captura(1)",
             "contar(2)", "entrada-depois", "volta(2)", "video"],
            f.Diario);
    }

    [Fact]
    public void Acelerado_roda_N_vezes_sem_som_e_manda_um_quadro_de_silencio_antes_da_captura()
    {
        var f = new Falsos(quadrosRelogio: 1, velocidade: 3);

        Assert.True(f.Passo().Executar());

        Assert.Equal<string>(
            ["entrada", "ritmo", "nucleo", "descartar", "nucleo", "descartar", "nucleo", "descartar", "silencio", "captura(3)",
             "contar(3)", "entrada-depois", "volta(3)", "video"],
            f.Diario);
    }

    [Fact]
    public void Rewind_segurado_troca_o_nucleo_e_a_captura_por_voltar_com_silencio()
    {
        var f = new Falsos(quadrosRelogio: 2, velocidade: 1) { Voltando = true };

        Assert.True(f.Passo().Executar());

        Assert.Equal<string>(["entrada", "ritmo", "voltar", "silencio", "voltar", "silencio", "contar(0)", "entrada-depois", "volta(0)", "video"], f.Diario);
    }

    [Fact]
    public void Observadores_de_quadro_rodam_na_ordem_depois_do_nucleo()
    {
        var f = new Falsos(quadrosRelogio: 1, velocidade: 1);
        var passo = f.Passo(extra: new Observador(f.Diario, "clipe"));

        passo.Executar();

        Assert.Equal<string>(["entrada", "ritmo", "nucleo", "som(4)", "descartar", "captura(1)", "clipe(1)", "contar(1)", "entrada-depois", "volta(1)", "video"], f.Diario);
    }

    [Fact]
    public void Atalho_antes_do_nucleo_para_a_volta_sem_rodar_nem_apresentar()
    {
        var f = new Falsos(quadrosRelogio: 2, velocidade: 1) { ParaAntes = true };

        Assert.False(f.Passo().Executar());

        Assert.Equal<string>(["entrada"], f.Diario);
    }

    [Fact]
    public void Atalho_visto_no_input_poll_para_a_volta_depois_do_nucleo_sem_medir_nem_apresentar()
    {
        var f = new Falsos(quadrosRelogio: 1, velocidade: 1) { ParaDepois = true };

        Assert.False(f.Passo().Executar());

        Assert.Equal<string>(["entrada", "ritmo", "nucleo", "som(4)", "descartar", "captura(1)", "contar(1)", "entrada-depois"], f.Diario);
    }

    [Fact]
    public void Sem_rewind_nem_observadores_o_passo_so_roda_o_nucleo()
    {
        var f = new Falsos(quadrosRelogio: 1, velocidade: 1);
        var passo = new PassoQuadro(f, f, f, f, f);

        passo.Executar();

        Assert.Equal<string>(["entrada", "ritmo", "nucleo", "som(4)", "descartar", "contar(1)", "entrada-depois", "video"], f.Diario);
    }

    private sealed class Observador(List<string> diario, string nome) : IObservadorQuadro
    {
        public void DepoisDoQuadro(int quadrosJogo) => diario.Add($"{nome}({quadrosJogo})");
    }

    /// <summary>Todas as etapas numa classe só, escrevendo no mesmo diário.</summary>
    private sealed class Falsos(int quadrosRelogio, int velocidade)
        : IEtapaEntrada, IRitmoPasso, INucleoPasso, ISaidaAudioPasso, IEtapaVideo, IVoltaNoTempo, IObservadorQuadro, IObservadorVolta
    {
        private readonly short[] _som = [1, 2, 3, 4, 5, 6, 7, 8];

        public List<string> Diario { get; } = [];

        public bool ParaAntes { get; init; }

        public bool ParaDepois { get; init; }

        public bool Voltando { get; init; }

        public PassoQuadro Passo(IObservadorQuadro? extra = null) => new(this, this, this, this, this)
        {
            Volta = this,
            Observadores = extra is null ? [this] : [this, extra],
            ObservadoresVolta = [this],
        };

        public bool AntesDoNucleo()
        {
            Diario.Add("entrada");
            return ParaAntes;
        }

        public bool DepoisDoNucleo()
        {
            Diario.Add("entrada-depois");
            return ParaDepois;
        }

        public VoltaPasso Medir()
        {
            Diario.Add("ritmo");
            return new VoltaPasso(1.0, 1 / 60.0, quadrosRelogio, velocidade);
        }

        public void Contar(in VoltaPasso volta) => Diario.Add($"contar({volta.QuadrosJogo})");

        public void Rodar() => Diario.Add("nucleo");

        public ReadOnlySpan<short> Audio => _som;

        public void DescartarAudio() => Diario.Add("descartar");

        public void Som(ReadOnlySpan<short> amostras) => Diario.Add($"som({amostras.Length / 2})");

        public void Silencio() => Diario.Add("silencio");

        public void Voltar() => Diario.Add("voltar");

        public void DepoisDoQuadro(int quadrosJogo) => Diario.Add($"captura({quadrosJogo})");

        public void DepoisDosQuadros(in VoltaPasso volta) => Diario.Add($"volta({volta.QuadrosJogo})");

        public void Apresentar(in VoltaPasso volta) => Diario.Add("video");
    }
}

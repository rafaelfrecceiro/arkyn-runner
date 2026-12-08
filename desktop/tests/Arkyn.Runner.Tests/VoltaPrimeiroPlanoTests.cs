// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Painel;

namespace Arkyn.Runner.Tests;

/// <summary>
/// B-012: no Ally, o Guide também abre a Game Bar (ou a tela cheia do Xbox), que rouba o primeiro plano no meio da troca.
/// O <c>retomar</c> chegava, o <c>SetForegroundWindow</c> do Runner era recusado uma vez só e o Shell escuro ficava por
/// cima do jogo: tela preta. Aqui o Windows é simulado (trava de primeiro plano), sem roubar o foco de ninguém.
/// </summary>
public sealed class VoltaPrimeiroPlanoTests
{
    /// <summary>Trava de primeiro plano simulada: o Runner só vem para a frente com permissão de quem está na frente.</summary>
    private sealed class WindowsFalso : IJanelaPrimeiroPlano
    {
        public string NaFrente { get; set; } = "shell";

        /// <summary>Quem está na frente deu <c>AllowSetForegroundWindow</c> ao Runner.</summary>
        public bool Permitido { get; set; }

        public int Tentativas { get; private set; }

        public bool Elevado { get; private set; }

        public bool Piscando { get; private set; }

        public int VezesPiscou { get; private set; }

        public bool TrazerParaFrente()
        {
            Tentativas++;
            if (!Permitido)
            {
                return false;
            }
            NaFrente = "runner";
            Piscando = false; // FLASHW_TIMERNOFG: o Windows para de piscar quando a janela ganha o foco
            return true;
        }

        public bool EmPrimeiroPlano() => NaFrente == "runner";

        public void ElevarSemAtivar() => Elevado = true;

        public void Piscar(bool ligar)
        {
            Piscando = ligar;
            VezesPiscou += ligar ? 1 : 0;
        }
    }

    [Fact]
    public void Caminho_normal_o_Shell_na_frente_deu_a_permissao_e_o_jogo_volta_na_primeira()
    {
        var windows = new WindowsFalso { Permitido = true };
        var volta = new VoltaAoPrimeiroPlano(windows);

        Assert.True(volta.Comecar(0));
        Assert.False(volta.Pendente);
        Assert.Equal("runner", windows.NaFrente);
        Assert.Equal(ResultadoVolta.Nada, volta.Vigiar(5));
        Assert.Equal(0, windows.VezesPiscou);
    }

    [Fact]
    public void Game_Bar_roubou_o_foco_no_fechamento_e_o_Shell_reativado_devolve_a_frente_ao_jogo()
    {
        // O Guide abriu a Game Bar: o AllowSetForegroundWindow do Shell falhou e o retomar foi recusado.
        var windows = new WindowsFalso { NaFrente = "gamebar", Permitido = false };
        var volta = new VoltaAoPrimeiroPlano(windows);

        Assert.False(volta.Comecar(0));
        Assert.True(volta.Pendente);
        Assert.True(windows.Elevado); // mesmo sem o foco, o jogo sobe por cima do Shell escuro (antes: tela preta)

        // A Game Bar segue aberta: tenta de novo a cada 100 ms, sem desistir.
        for (var t = 0.0; t < 0.5; t += 1 / 60.0)
        {
            Assert.NotEqual(ResultadoVolta.Conseguiu, volta.Vigiar(t));
        }
        Assert.InRange(windows.Tentativas, 4, 7);

        // A Game Bar fecha, o Shell volta a ser ativado e dá a permissão: a próxima tentativa traz o jogo.
        windows.NaFrente = "shell";
        windows.Permitido = true;
        var resultado = ResultadoVolta.Nada;
        for (var t = 0.5; t < 0.7 && resultado == ResultadoVolta.Nada; t += 1 / 60.0)
        {
            resultado = volta.Vigiar(t);
        }
        Assert.Equal(ResultadoVolta.Conseguiu, resultado);
        Assert.Equal("runner", windows.NaFrente);
        Assert.False(volta.Pendente);
        Assert.Equal(0, windows.VezesPiscou); // voltou antes de 1 s: não chegou a piscar
    }

    [Fact]
    public void O_Shell_traz_o_jogo_por_conta_propria_e_o_Runner_para_de_tentar()
    {
        var windows = new WindowsFalso { NaFrente = "gamebar" };
        var volta = new VoltaAoPrimeiroPlano(windows);
        Assert.False(volta.Comecar(0));

        windows.NaFrente = "runner"; // o Shell ativado chamou SetForegroundWindow na janela do jogo
        Assert.Equal(ResultadoVolta.Conseguiu, volta.Vigiar(0.05));
        Assert.False(volta.Pendente);
    }

    [Fact]
    public void Recusado_por_mais_de_1_s_pisca_na_barra_de_tarefas_e_para_de_piscar_quando_ganha_o_foco()
    {
        var windows = new WindowsFalso { NaFrente = "gamebar" };
        var volta = new VoltaAoPrimeiroPlano(windows);
        Assert.False(volta.Comecar(0));

        var piscou = -1.0;
        for (var t = 0.0; t < 2; t += 1 / 60.0)
        {
            if (volta.Vigiar(t) == ResultadoVolta.ComecouAPiscar)
            {
                piscou = t;
            }
        }
        Assert.InRange(piscou, VoltaAoPrimeiroPlano.PiscarAposS, VoltaAoPrimeiroPlano.PiscarAposS + 0.2);
        Assert.True(windows.Piscando);
        Assert.Equal(1, windows.VezesPiscou); // liga uma vez só

        windows.Permitido = true;
        Assert.Equal(ResultadoVolta.Conseguiu, volta.Vigiar(2.1));
        Assert.False(windows.Piscando);
        Assert.False(volta.Piscando);
    }

    [Fact]
    public void Desiste_de_tentar_depois_de_10_s_mas_segue_piscando()
    {
        var windows = new WindowsFalso { NaFrente = "outro-app" };
        var volta = new VoltaAoPrimeiroPlano(windows);
        Assert.False(volta.Comecar(0));

        var desistiu = false;
        for (var t = 0.0; t < 12; t += 1 / 60.0)
        {
            desistiu |= volta.Vigiar(t) == ResultadoVolta.Desistiu;
        }
        Assert.True(desistiu);
        Assert.False(volta.Pendente);
        Assert.True(windows.Piscando);
        var tentativas = windows.Tentativas;
        Assert.Equal(ResultadoVolta.Nada, volta.Vigiar(20));
        Assert.Equal(tentativas, windows.Tentativas); // não fica chamando SetForegroundWindow para sempre
    }

    [Fact]
    public void Painel_aberto_de_novo_cancela_as_tentativas_e_o_piscar()
    {
        var windows = new WindowsFalso { NaFrente = "gamebar" };
        var volta = new VoltaAoPrimeiroPlano(windows);
        Assert.False(volta.Comecar(0));
        for (var t = 0.0; t < 1.5; t += 1 / 60.0)
        {
            volta.Vigiar(t);
        }
        Assert.True(windows.Piscando);

        volta.Cancelar();
        Assert.False(volta.Pendente);
        Assert.False(windows.Piscando);
        Assert.Equal(ResultadoVolta.Nada, volta.Vigiar(1.6));
    }
}

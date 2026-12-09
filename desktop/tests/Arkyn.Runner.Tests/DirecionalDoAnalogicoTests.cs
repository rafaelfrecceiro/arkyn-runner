// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Runner.Entrada;
using Arkyn.Runner.Libretro;

namespace Arkyn.Runner.Tests;

/// <summary>
/// T-159 (§6.4 "Analógico como direcional", ADR-006 adendo v20): a função pura do analógico como direcional e a entrada
/// que a soma ao D-pad depois dos atalhos, com o latch da volta do painel.
/// </summary>
public sealed class DirecionalDoAnalogicoTests
{
    private const ushort Cima = 1 << (int)Retro.Cima, Baixo = 1 << (int)Retro.Baixo;
    private const ushort Esquerda = 1 << (int)Retro.Esquerda, Direita = 1 << (int)Retro.Direita;
    private const ushort Select = 1 << (int)Retro.Select, BotaoA = 1 << (int)Retro.A;
    private const ushort Direcionais = Cima | Baixo | Esquerda | Direita;

    // ---- a função pura ----

    [Fact]
    public void Centro_nao_da_direcao()
    {
        var d = new DirecionalDoAnalogico();
        Assert.Equal(DirecaoAnalogico.Nenhuma, d.Atualizar(0, 0));
        Assert.Equal(DirecaoAnalogico.Nenhuma, d.Atualizar(-1500, 2000)); // folga de um analógico gasto
    }

    [Fact]
    public void Zona_morta_radial_liga_acima_de_030_e_solta_abaixo_de_022()
    {
        var d = new DirecionalDoAnalogico();
        Assert.Equal(DirecaoAnalogico.Nenhuma, Empurrar(d, 0.29, 0));
        Assert.Equal(DirecaoAnalogico.Nenhuma, Empurrar(d, 0.30, 0)); // "acima de" 0,30
        Assert.Equal(DirecaoAnalogico.Direita, Empurrar(d, 0.31, 0));
        Assert.Equal(DirecaoAnalogico.Direita, Empurrar(d, 0.25, 0)); // histerese: entre 0,22 e 0,30 segue ligado
        Assert.Equal(DirecaoAnalogico.Direita, Empurrar(d, 0.22, 0));
        Assert.Equal(DirecaoAnalogico.Nenhuma, Empurrar(d, 0.21, 0)); // solta abaixo de 0,22
        Assert.Equal(DirecaoAnalogico.Nenhuma, Empurrar(d, 0.25, 0)); // e só liga de novo acima de 0,30
    }

    [Theory]
    // cardinais de 50° (±25°) e diagonais de 40° (±20°): cada limite dos 8 setores, de um lado e do outro
    [InlineData(0, DirecaoAnalogico.Direita)]
    [InlineData(24.9, DirecaoAnalogico.Direita)]
    [InlineData(25.1, DirecaoAnalogico.CimaDireita)]
    [InlineData(45, DirecaoAnalogico.CimaDireita)]
    [InlineData(64.9, DirecaoAnalogico.CimaDireita)]
    [InlineData(65.1, DirecaoAnalogico.Cima)]
    [InlineData(114.9, DirecaoAnalogico.Cima)]
    [InlineData(115.1, DirecaoAnalogico.CimaEsquerda)]
    [InlineData(154.9, DirecaoAnalogico.CimaEsquerda)]
    [InlineData(155.1, DirecaoAnalogico.Esquerda)]
    [InlineData(180, DirecaoAnalogico.Esquerda)]
    [InlineData(-155.1, DirecaoAnalogico.Esquerda)]
    [InlineData(-154.9, DirecaoAnalogico.BaixoEsquerda)]
    [InlineData(-115.1, DirecaoAnalogico.BaixoEsquerda)]
    [InlineData(-114.9, DirecaoAnalogico.Baixo)]
    [InlineData(-65.1, DirecaoAnalogico.Baixo)]
    [InlineData(-64.9, DirecaoAnalogico.BaixoDireita)]
    [InlineData(-25.1, DirecaoAnalogico.BaixoDireita)]
    [InlineData(-24.9, DirecaoAnalogico.Direita)]
    public void Oito_setores_com_cardinais_mais_largos(double graus, DirecaoAnalogico esperada)
    {
        Assert.Equal(esperada, DirecionalDoAnalogico.Setor(graus));
        Assert.Equal(esperada, EmpurrarAngulo(new DirecionalDoAnalogico(), graus)); // pelos eixos da SDL, do centro
    }

    [Fact]
    public void Histerese_angular_de_5_graus_na_troca_de_setor()
    {
        var d = new DirecionalDoAnalogico();
        Assert.Equal(DirecaoAnalogico.Direita, EmpurrarAngulo(d, 10));
        Assert.Equal(DirecaoAnalogico.Direita, EmpurrarAngulo(d, 29.9)); // até 25° + 5°, segue direita
        Assert.Equal(DirecaoAnalogico.CimaDireita, EmpurrarAngulo(d, 30.1));
        Assert.Equal(DirecaoAnalogico.CimaDireita, EmpurrarAngulo(d, 20.1)); // até 20° + 5° do outro lado, segue diagonal
        Assert.Equal(DirecaoAnalogico.Direita, EmpurrarAngulo(d, 19.9));
        Assert.Equal(DirecaoAnalogico.Direita, EmpurrarAngulo(d, -29.9));
        Assert.Equal(DirecaoAnalogico.BaixoDireita, EmpurrarAngulo(d, -30.1));
    }

    [Fact]
    public void Y_da_SDL_cresce_para_baixo()
    {
        Assert.Equal(DirecaoAnalogico.Cima, new DirecionalDoAnalogico().Atualizar(0, short.MinValue));
        Assert.Equal(DirecaoAnalogico.Baixo, new DirecionalDoAnalogico().Atualizar(0, short.MaxValue));
        Assert.Equal(DirecaoAnalogico.CimaEsquerda, new DirecionalDoAnalogico().Atualizar(short.MinValue, short.MinValue));
    }

    [Theory]
    [InlineData(DirecaoAnalogico.Nenhuma, 0)]
    [InlineData(DirecaoAnalogico.Direita, (int)Direita)]
    [InlineData(DirecaoAnalogico.CimaDireita, Cima | Direita)]
    [InlineData(DirecaoAnalogico.Cima, (int)Cima)]
    [InlineData(DirecaoAnalogico.CimaEsquerda, Cima | Esquerda)]
    [InlineData(DirecaoAnalogico.Esquerda, (int)Esquerda)]
    [InlineData(DirecaoAnalogico.BaixoEsquerda, Baixo | Esquerda)]
    [InlineData(DirecaoAnalogico.Baixo, (int)Baixo)]
    [InlineData(DirecaoAnalogico.BaixoDireita, Baixo | Direita)]
    public void Cada_direcao_vira_os_bits_do_D_pad(DirecaoAnalogico d, int mascara) =>
        Assert.Equal(mascara, DirecionalDoAnalogico.Mascara(d));

    // ---- na entrada do jogo ----

    [Fact]
    public void Com_a_flag_o_analogico_soma_com_o_D_pad_e_o_nucleo_nao_ve_eixo()
    {
        var fonte = new FonteAnalogica { Mascara = Cima, X = short.MaxValue };
        var entrada = new EntradaComLatch([fonte]) { AnalogicoNoDirecional = true };

        entrada.Atualizar();

        Assert.Equal(Cima | Direita, entrada.Botoes(0)); // D-pad ↑ OU analógico → = diagonal
        Assert.Equal(DirecaoAnalogico.Direita, entrada.Direcao);
        Assert.Equal(0, entrada.Analogico(0, 0, 0)); // nada de entrada dupla
        Assert.Equal(0, entrada.Analogico(0, 1, 0));
    }

    [Fact]
    public void Sem_a_flag_o_eixo_chega_cru_e_o_direcional_nao()
    {
        var fonte = new FonteAnalogica { X = short.MaxValue, Y = -20000 };
        var entrada = new EntradaComLatch([fonte]);

        entrada.Atualizar();

        Assert.Equal(0, entrada.Botoes(0)); // PS1 com DualShock: o analógico é analógico
        Assert.Equal(short.MaxValue, entrada.Analogico(0, 0, 0));
        Assert.Equal(-20000, entrada.Analogico(0, 0, 1));
        Assert.Equal(DirecaoAnalogico.Nenhuma, entrada.Direcao);
    }

    [Fact]
    public void View_e_analogico_para_a_esquerda_nao_trocam_o_slot_nem_mudam_o_View()
    {
        // Com o D-pad, View + ← é o slot anterior; com o analógico, o View faz o mesmo que faria sozinho.
        var comAnalogico = Sequencia(esquerdaPeloAnalogico: true, out var acoesAnalogico);
        var soView = Sequencia(esquerdaPeloAnalogico: false, out var acoesSoView);

        Assert.Empty(acoesAnalogico);
        Assert.Empty(acoesSoView);
        Assert.Equal(soView.Select(m => m & Select), comAnalogico.Select(m => m & Select)); // retido e solto igual
        Assert.Equal(new[] { (int)Esquerda, Esquerda, Esquerda }, comAnalogico.Take(3).Select(m => m & Direcionais)); // e a ← chega ao jogo
    }

    [Fact]
    public void Analogico_nao_vira_modificador_de_combo()
    {
        // A com o analógico empurrado chega como A + direção: nenhum atalho do padrão usa o analógico.
        var maquina = new MaquinaAtalhos(RegrasControles.Padrao, _ => null);
        var fonte = new FonteAnalogica { X = short.MinValue };
        var entrada = new EntradaComLatch([fonte]) { AnalogicoNoDirecional = true, Atalhos = maquina };
        entrada.Atualizar();
        fonte.Mascara = BotaoA;
        entrada.Atualizar();

        Assert.Equal(BotaoA | Esquerda, entrada.Botoes(0));
        Assert.Empty(maquina.TomarAcoes());
    }

    [Fact]
    public void Direcao_empurrada_no_retomar_fica_presa_ate_voltar_ao_centro()
    {
        var fonte = new FonteAnalogica { X = short.MaxValue };
        var entrada = new EntradaComLatch([fonte]) { AnalogicoNoDirecional = true };

        Assert.Equal(Direita, entrada.Armar()); // o "presos" do log inclui a direção
        entrada.Atualizar();
        Assert.Equal(0, entrada.Botoes(0));
        fonte.Y = short.MinValue; // ainda empurrado, mudou de setor: continua preso
        entrada.Atualizar();
        Assert.Equal(0, entrada.Botoes(0));
        fonte.X = 8500; // raio entre 0,22 e 0,30: ainda não voltou ao centro (histerese radial)
        fonte.Y = 0;
        entrada.Atualizar();
        Assert.Equal(0, entrada.Botoes(0));

        fonte.X = 0;
        entrada.Atualizar(); // voltou ao centro: solta a trava
        fonte.X = short.MaxValue;
        entrada.Atualizar();
        Assert.Equal(Direita, entrada.Botoes(0));
    }

    [Fact]
    public void Retomar_com_o_analogico_no_centro_nao_prende_nada()
    {
        var fonte = new FonteAnalogica();
        var entrada = new EntradaComLatch([fonte]) { AnalogicoNoDirecional = true };
        Assert.Equal(0, entrada.Armar());
        fonte.Y = short.MaxValue;
        entrada.Atualizar();
        Assert.Equal(Baixo, entrada.Botoes(0));
    }

    private static List<int> Sequencia(bool esquerdaPeloAnalogico, out List<AcaoAtalho> acoes)
    {
        var maquina = new MaquinaAtalhos(RegrasControles.Padrao, _ => null);
        var fonte = new FonteAnalogica { Mascara = Select, X = esquerdaPeloAnalogico ? short.MinValue : (short)0 };
        var entrada = new EntradaComLatch([fonte]) { AnalogicoNoDirecional = true, Atalhos = maquina };
        var chegou = new List<int>();
        for (var i = 0; i < 3; i++)
        {
            entrada.Atualizar();
            chegou.Add(entrada.Botoes(0));
        }
        fonte.Mascara = 0; // solta o View
        entrada.Atualizar();
        chegou.Add(entrada.Botoes(0));
        acoes = maquina.TomarAcoes().ToList();
        return chegou;
    }

    private static DirecaoAnalogico Empurrar(DirecionalDoAnalogico d, double x, double y) =>
        d.Atualizar((short)Math.Round(x * 32767), (short)Math.Round(-y * 32767));

    private static DirecaoAnalogico EmpurrarAngulo(DirecionalDoAnalogico d, double graus, double raio = 0.9)
    {
        var rad = graus * Math.PI / 180.0;
        return Empurrar(d, raio * Math.Cos(rad), raio * Math.Sin(rad));
    }

    private sealed class FonteAnalogica : IEntradaRetroPad
    {
        public ushort Mascara { get; set; }
        public short X { get; set; }
        public short Y { get; set; }

        public void Atualizar()
        {
        }

        public ushort Botoes(uint porta) => Mascara;

        public short Analogico(uint porta, uint indice, uint id) => (indice, id) switch
        {
            (0, 0) => X,
            (0, 1) => Y,
            _ => 0,
        };
    }
}

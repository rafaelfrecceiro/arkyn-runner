// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Hud;

namespace Arkyn.Runner.Tests;

/// <summary>
/// T-162 (V1 · Chip de vidro, DU-37c; <c>design/indicador-acelerar/especificacao.md</c> §3): quando o indicador do
/// acelerar aparece, com que opacidade e qual velocidade, a partir do estado do laço a cada quadro.
/// </summary>
public sealed class IndicadorAcelerarTests
{
    private readonly IndicadorAcelerar _i = new();

    [Fact]
    public void So_aparece_com_o_acelerar_ligado()
    {
        _i.Observar(false, 1, 0);
        Assert.False(_i.Quadro(0).Visivel);
        Assert.False(_i.Quadro(10).Visivel);

        _i.Observar(true, 2, 1);
        Assert.True(_i.Quadro(1.05).Visivel);
    }

    [Fact]
    public void Ligar_sobe_em_200_ms_fica_aceso_1_2_s_e_assenta_no_repouso_em_400_ms()
    {
        _i.Observar(true, 2, 10);

        Assert.Equal(0, _i.Quadro(10).Opacidade, 3);
        Assert.InRange(_i.Quadro(10.1).Opacidade, 0.5, 0.99); // ease-suave: já passou da metade na metade do tempo
        Assert.Equal(1, _i.Quadro(10.2).Opacidade, 3);
        Assert.Equal(1, _i.Quadro(11.39).Opacidade, 3);
        Assert.True(_i.AcesoParado(11));
        Assert.InRange(_i.Quadro(11.6).Opacidade, 0.72, 0.99);
        Assert.Equal(0.72, _i.Quadro(11.8).Opacidade, 3);
        Assert.Equal(0.72, _i.Quadro(60).Opacidade, 3); // repouso enquanto estiver ligado
        Assert.True(_i.EmRepouso(11.8));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(6)]
    [InlineData(8)]
    [InlineData(12)]
    public void Mostra_a_velocidade_do_laco(int velocidade)
    {
        _i.Observar(true, velocidade, 0);
        Assert.Equal(velocidade, _i.Quadro(5).Velocidade);
    }

    [Fact]
    public void Desligar_some_em_160_ms_de_onde_estiver_sem_mostrar_1x()
    {
        _i.Observar(true, 4, 0);
        _i.Observar(false, 1, 5); // no repouso (0,72)

        Assert.Equal(0.72, _i.Quadro(5).Opacidade, 3);
        Assert.InRange(_i.Quadro(5.08).Opacidade, 0.01, 0.4);
        Assert.Equal(4, _i.Quadro(5.08).Velocidade); // a descida segue com o número que estava
        Assert.False(_i.Quadro(5.16).Visivel);
        Assert.False(_i.EmRepouso(6));
    }

    [Fact]
    public void Trocar_a_velocidade_ligado_redesenha_o_numero_e_acende_em_120_ms()
    {
        _i.Observar(true, 2, 0);
        _i.Observar(true, 4, 5);

        Assert.Equal(4, _i.Quadro(5).Velocidade); // de uma vez, sem animar a largura
        Assert.Equal(0.72, _i.Quadro(5).Opacidade, 3);
        Assert.Equal(1, _i.Quadro(5.12).Opacidade, 3);
        Assert.Equal(0.72, _i.Quadro(5.12 + 1.2 + 0.4).Opacidade, 3);
    }

    [Fact]
    public void Volta_do_painel_com_o_acelerar_religado_acende_como_no_ligar()
    {
        _i.Observar(true, 2, 0);
        Assert.Equal(0.72, _i.Quadro(3).Opacidade, 3);
        _i.Esconder(); // painel abriu e fechou (o HUD não desenha com ele aberto)

        _i.Observar(true, 4, 9); // T-163: religou na velocidade nova do painel
        Assert.Equal(0, _i.Quadro(9).Opacidade, 3);
        Assert.Equal(1, _i.Quadro(9.3).Opacidade, 3);
        Assert.Equal(4, _i.Quadro(9.3).Velocidade);
    }

    [Fact]
    public void Volta_do_painel_desligado_nao_deixa_descida_na_tela()
    {
        _i.Observar(true, 2, 0);
        _i.Esconder();
        _i.Observar(false, 1, 9); // carregar ou reiniciar pelo painel: volta a 1×

        Assert.False(_i.Quadro(9).Visivel);
    }

    [Fact]
    public void Ligar_de_novo_durante_a_descida_sobe_de_onde_estava()
    {
        _i.Observar(true, 2, 0);
        _i.Observar(false, 1, 5);
        var meio = _i.Quadro(5.05).Opacidade;
        _i.Observar(true, 2, 5.05);

        Assert.Equal(meio, _i.Quadro(5.05).Opacidade, 3);
        Assert.Equal(1, _i.Quadro(5.25).Opacidade, 3);
    }

    [Fact]
    public void Rebobinando_e_avisos_nao_mudam_a_pilula_do_alto_nem_o_chip()
    {
        // O acelerar ligado não gera pílula: o centro fica só para o Rebobinando, o "pode soltar" e os avisos.
        Assert.Equal(Indicador.Voltando, EstadoHud.Calcular(true, 20, 30, 1080).Indicador);
        Assert.Equal(Indicador.Aviso, EstadoHud.Calcular(false, 20, 30, 1080, new Aviso("Salvo no slot 3", IconeAviso.Salvo)).Indicador);
        Assert.Equal(EstadoHud.Nenhum, EstadoHud.Calcular(false, 20, 30, 1080));
        Assert.DoesNotContain("Acelerando", Enum.GetNames<Indicador>());

        // E o chip segue no repouso por baixo do rewind (o laço não desliga o acelerar ao voltar no tempo).
        _i.Observar(true, 2, 0);
        Assert.Equal(0.72, _i.Quadro(4).Opacidade, 3);
    }
}

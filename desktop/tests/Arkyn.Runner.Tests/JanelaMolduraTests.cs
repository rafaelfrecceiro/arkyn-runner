// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Runner.Video;

namespace Arkyn.Runner.Tests;

public sealed class JanelaMolduraTests
{
    [Fact]
    public void Mantem_arte_centralizada_e_escala_inteira_dentro_da_janela()
    {
        var janela = new JanelaMoldura(560, 240, 800, 600);
        Assert.True(janela.Valida);
        var arte = janela.AreaArte(2560, 1080);
        Assert.Equal(new RetanguloF(320, 0, 1920, 1080), arte);

        var jogo = janela.Encaixar(arte, 320, 240, 4f / 3, AjustesImagem.Padrao with { EscalaInteira = true });
        Assert.Equal(new RetanguloF(960, 300, 640, 480), jogo);
    }

    [Fact]
    public void Admite_janela_vertical_e_recusa_tela_estreita_ou_recorte_fora_do_png()
    {
        var janela = new JanelaMoldura(660, 140, 600, 800);
        Assert.True(JanelaMoldura.TelaCompativel(1920, 1080));
        Assert.False(JanelaMoldura.TelaCompativel(1350, 1000));
        Assert.False(new JanelaMoldura(1900, 0, 100, 100).Valida);
        Assert.True(JanelaMoldura.Compativel(0.75f, JanelaMoldura.AspectoVertical));
        var jogo = janela.Encaixar(janela.AreaArte(1920, 1080), 240, 320, 0.75f, AjustesImagem.Padrao);
        Assert.Equal(new RetanguloF(660, 140, 600, 800), jogo);
    }
}

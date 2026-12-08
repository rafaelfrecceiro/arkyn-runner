// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Entrada;

namespace Arkyn.Runner.Tests;

public class MapaRetroPadTests
{
    [Theory]
    [InlineData(BotaoControle.Sul, 0u)]      // B do RetroPad (embaixo)
    [InlineData(BotaoControle.Leste, 8u)]    // A (direita)
    [InlineData(BotaoControle.Oeste, 1u)]    // Y (esquerda)
    [InlineData(BotaoControle.Norte, 9u)]    // X (em cima)
    [InlineData(BotaoControle.Voltar, 2u)]   // Select
    [InlineData(BotaoControle.Iniciar, 3u)]  // Start
    [InlineData(BotaoControle.OmbroEsquerdo, 10u)]
    [InlineData(BotaoControle.OmbroDireito, 11u)]
    [InlineData(BotaoControle.Cima, 4u)]
    [InlineData(BotaoControle.Direita, 7u)]
    public void Layout_Xbox_vira_RetroPad(BotaoControle botao, uint idRetro) =>
        Assert.Equal(idRetro, MapaRetroPad.Botao(botao));

    [Fact]
    public void Guia_nunca_chega_ao_jogo()
    {
        Assert.Null(MapaRetroPad.Botao(BotaoControle.Guia));
        Assert.Equal(0, MapaRetroPad.Mascara([BotaoControle.Guia], 0, 0));
    }

    [Fact]
    public void Mascara_junta_botoes_e_gatilhos_acima_do_limiar()
    {
        var m = MapaRetroPad.Mascara([BotaoControle.Sul, BotaoControle.Iniciar], gatilhoEsquerdo: 32767, gatilhoDireito: 1000);

        Assert.Equal((1 << 0) | (1 << 3) | (1 << 12), m);
    }
}

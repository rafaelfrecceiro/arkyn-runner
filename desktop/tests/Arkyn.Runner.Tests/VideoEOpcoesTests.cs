// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Libretro;
using Arkyn.Runner.Video;

namespace Arkyn.Runner.Tests;

public class VideoEOpcoesTests
{
    [Theory]
    [InlineData(1080, 144, 7)]  // Game Boy no Ally/1080p: 7x = 1008, depois linear até 1080
    [InlineData(1080, 224, 4)]  // NES
    [InlineData(1080, 240, 4)]
    [InlineData(720, 1000, 1)]  // quadro maior que a saída: nunca 0
    public void Escala_inteira_e_a_maior_que_cabe_na_altura(int saida, int quadro, int esperado) =>
        Assert.Equal(esperado, VideoSdl.EscalaInteira(saida, quadro));

    [Fact]
    public void Encaixe_preenche_a_altura_na_proporcao_e_centraliza()
    {
        var r = VideoSdl.Encaixar(1920, 1080, 4f / 3);

        Assert.Equal(1080, r.h);
        Assert.Equal(1440, r.w);
        Assert.Equal(240, r.x);
        Assert.Equal(0, r.y);
    }

    [Fact]
    public void Encaixe_limita_pela_largura_em_tela_estreita()
    {
        var r = VideoSdl.Encaixar(1000, 1080, 4f / 3);

        Assert.Equal(1000, r.w);
        Assert.Equal(750, r.h, 3);
    }

    [Theory]
    [InlineData("Paleta; padrão|verde|cinza", "padrão")]
    [InlineData("Turbo; 4", "4")]
    [InlineData("sem separador", null)]
    public void Opcao_legada_usa_o_primeiro_valor_como_padrao(string declaracao, string? esperado) =>
        Assert.Equal(esperado, Opcoes.PadraoLegado(declaracao));
}

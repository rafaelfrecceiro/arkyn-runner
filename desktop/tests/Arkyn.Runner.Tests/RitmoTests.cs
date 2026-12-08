// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Laco;

namespace Arkyn.Runner.Tests;

public class RitmoTests
{
    private const double Gb = 59.7275;
    private const double Nes = 60.0988;

    [Fact]
    public void A_60Hz_sincroniza_um_quadro_por_vsync_e_compensa_o_audio()
    {
        var r = new Ritmo(Gb, 60);

        Assert.True(r.Sincronizado);
        Assert.Equal(1, r.VsyncsPorQuadro);
        Assert.Equal(60 / Gb, r.RazaoAudioBase, 6);
        Assert.All(Enumerable.Range(0, 600), _ => Assert.Equal(1, r.Avancar(1 / 60.0)));
    }

    [Fact]
    public void A_120Hz_roda_um_quadro_a_cada_dois_vsyncs()
    {
        var r = new Ritmo(Nes, 120);

        Assert.True(r.Sincronizado);
        Assert.Equal(2, r.VsyncsPorQuadro);
        var quadros = Enumerable.Range(0, 1200).Select(_ => r.Avancar(1 / 120.0)).ToArray();
        Assert.Equal(600, quadros.Sum());
        Assert.All(quadros, q => Assert.InRange(q, 0, 1));
    }

    [Fact]
    public void Vsync_perdido_conta_como_dois_e_recupera_o_quadro()
    {
        var r = new Ritmo(Gb, 60);

        Assert.Equal(2, r.Avancar(2 / 60.0));
        Assert.Equal(1, r.Avancar(1 / 60.0));
    }

    [Fact]
    public void Engasgo_longo_nao_vira_rajada()
    {
        var r = new Ritmo(Gb, 60);

        Assert.Equal(Ritmo.MaxQuadrosPorVolta, r.Avancar(0.5));
    }

    [Theory]
    [InlineData(75)]
    [InlineData(144)]
    [InlineData(0)] // taxa desconhecida
    public void Fora_de_multiplo_usa_o_relogio_e_mantem_o_fps_do_nucleo(double hz)
    {
        var r = new Ritmo(Nes, hz);

        Assert.False(r.Sincronizado);
        Assert.Equal(1.0, r.RazaoAudioBase);
        var dt = hz > 0 ? 1 / hz : 1 / 60.0;
        var voltas = (int)(10 / dt);
        var total = Enumerable.Range(0, voltas).Sum(_ => r.Avancar(dt));
        Assert.InRange(total, (Nes * 10) - 1, (Nes * 10) + 1);
    }
}

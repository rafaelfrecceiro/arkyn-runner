// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Libretro;

namespace Arkyn.Runner.Tests;

/// <summary>T-159 (DU-37a): o tipo de controle pedido (<c>entrada.dispositivo</c>) entre os que o núcleo publica na porta 1.</summary>
public sealed class EscolherDispositivoTests
{
    // Os nomes que o PCSX ReARMed (r26 921faa0) publica em SET_CONTROLLER_INFO.
    private static readonly DescricaoControle[] Pcsx =
    [
        new("standard", 1), new("analog", 261), new("dualshock", 517), new("negcon", 773), new("guncon", 1028), new("mouse", 2),
    ];

    [Theory]
    [InlineData("dualshock")]
    [InlineData("DualShock")]
    public void Acha_pelo_nome_sem_caixa(string pedido)
    {
        Assert.Equal(new DescricaoControle("dualshock", 517), Nucleo.EscolherDispositivo(Pcsx, pedido, out var aviso));
        Assert.Null(aviso);
    }

    [Fact]
    public void Nome_igual_vence_o_que_so_contem()
    {
        DescricaoControle[] publicados = [new("Arcade analog stick", 9), new("analog", 261)];
        Assert.Equal(261u, Nucleo.EscolherDispositivo(publicados, "analog", out _)!.Value.Id);
        Assert.Equal(9u, Nucleo.EscolherDispositivo(publicados, "stick", out _)!.Value.Id);
    }

    [Fact]
    public void Sem_pedido_fica_o_padrao_sem_aviso()
    {
        Assert.Null(Nucleo.EscolherDispositivo(Pcsx, null, out var aviso));
        Assert.Null(aviso);
    }

    [Fact]
    public void Pedido_que_o_nucleo_nao_publica_avisa_e_fica_o_padrao()
    {
        Assert.Null(Nucleo.EscolherDispositivo(Pcsx, "volante", out var aviso));
        Assert.Contains("standard, analog, dualshock", aviso);
        Assert.Null(Nucleo.EscolherDispositivo([], "dualshock", out aviso));
        Assert.Contains("não publica tipos de controle", aviso);
    }
}

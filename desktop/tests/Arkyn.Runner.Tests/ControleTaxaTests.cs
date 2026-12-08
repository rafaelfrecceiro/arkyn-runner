// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Audio;

namespace Arkyn.Runner.Tests;

public class ControleTaxaTests
{
    [Fact]
    public void Fila_no_alvo_mantem_a_razao_base()
    {
        var c = new ControleTaxa(1.0045, alvoMs: 50);

        Assert.Equal(1.0045, c.Atualizar(50), 9);
    }

    [Fact]
    public void Fila_acima_do_alvo_acelera_e_abaixo_desacelera()
    {
        var acima = new ControleTaxa(1.0, 50);
        var abaixo = new ControleTaxa(1.0, 50);

        Assert.True(acima.Atualizar(75) > 1.0);
        Assert.True(abaixo.Atualizar(25) < 1.0);
    }

    [Fact]
    public void Razao_nunca_passa_de_1_porcento_da_base()
    {
        var c = new ControleTaxa(1.0, 50);

        for (var i = 0; i < 100_000; i++)
        {
            c.Atualizar(1000); // fila absurda por muito tempo: o integral satura
        }
        Assert.InRange(c.Razao, 0.99, 1.01);
        for (var i = 0; i < 200_000; i++)
        {
            c.Atualizar(0);
        }
        Assert.InRange(c.Razao, 0.99, 1.01);
    }

    [Fact]
    public void Fila_simulada_converge_para_o_alvo_mesmo_com_relogio_desalinhado()
    {
        // Núcleo produz 0,3% a mais que o previsto pela razão base (relógio da placa ≠ vsync).
        const double alvo = 50, producaoMsPorVolta = 1000.0 / 60 * 1.003, consumoMsPorVolta = 1000.0 / 60;
        var c = new ControleTaxa(1.0, alvo);
        var fila = alvo;
        for (var volta = 0; volta < 60 * 300; volta++) // 5 min a 60 Hz
        {
            fila += producaoMsPorVolta;
            var razao = c.Atualizar(fila);
            fila = Math.Max(0, fila - (consumoMsPorVolta * razao));
        }
        Assert.InRange(c.FilaMediaMs, alvo - 5, alvo + 5);
        Assert.InRange(c.Razao, 1.002, 1.004);
    }
}

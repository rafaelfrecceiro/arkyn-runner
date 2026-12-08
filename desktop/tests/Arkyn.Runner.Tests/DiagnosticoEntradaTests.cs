// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Diagnostico.Entrada;

namespace Arkyn.Runner.Tests;

public class DiagnosticoEntradaTests
{
    private static readonly DateTime T0 = new(2026, 12, 5, 12, 0, 0, 0);

    [Fact]
    public void Toque_curto_e_segurar_sao_separados_em_250_ms_e_a_repeticao_e_ignorada()
    {
        var t = new Toques();
        Assert.True(t.Apertou("F13", T0));
        Assert.False(t.Apertou("F13", T0.AddMilliseconds(30))); // repetição automática
        var curto = t.Soltou("F13", T0.AddMilliseconds(180));
        Assert.Equal(180, curto);
        Assert.Contains("toque curto", Toques.Descrever(curto));

        t.Apertou("F14", T0);
        Assert.Contains("segurou", Toques.Descrever(t.Soltou("F14", T0.AddMilliseconds(900))));
        Assert.Null(t.Soltou("F15", T0)); // soltou sem ter apertado depois de abrir
        Assert.Equal("soltou", Toques.Descrever(null));
    }

    [Fact]
    public void Eixo_so_gera_evento_ao_mudar_de_faixa()
    {
        var f = new FiltroEixo();
        Assert.Null(f.Atualizar(1, 4, 1000));
        Assert.Equal(1, f.Atualizar(1, 4, 20000));
        Assert.Null(f.Atualizar(1, 4, 32767));
        Assert.Equal(0, f.Atualizar(1, 4, 100));
        Assert.Equal(-1, f.Atualizar(1, 0, -30000)); // outro eixo, estado próprio
        Assert.Equal(1, f.Atualizar(2, 4, 30000)); // outro aparelho, estado próprio
    }

    [Fact]
    public void Lista_guarda_so_as_ultimas_e_conta_todas()
    {
        var l = new ListaEventos(3);
        for (var i = 0; i < 5; i++)
        {
            l.Add(new EventoEntrada(T0.AddSeconds(i), FonteEntrada.TeclaRaw, $"c{i}", "apertou", ""));
        }
        Assert.Equal(5, l.Total);
        Assert.Equal(["c2", "c3", "c4"], l.Itens.Select(e => e.Codigo));
    }

    [Fact]
    public void Linha_tem_horario_fonte_codigo_descricao_e_aparelho()
    {
        var e = new EventoEntrada(T0.AddMilliseconds(567), FonteEntrada.TeclaRaw, "VK_F13 0x7C", "apertou", "HID VID_0B05 PID_1ABE ASUS");
        Assert.Equal("12:00:00.567 tecla-raw VK_F13 0x7C              apertou [HID VID_0B05 PID_1ABE ASUS]", e.Linha());
    }

    [Theory]
    [InlineData(@"\\?\HID#VID_0B05&PID_1ABE&MI_02&Col01#8&1b3e4f&0&0000#{884b96c3-56ef-11d1-bc8c-00a0c91405dd}", 0x0B05, 0x1ABE)]
    [InlineData(@"\\?\HID#vid_045e&pid_0b12&ig_00#9&abc#{4d1e55b2}", 0x045E, 0x0B12)]
    public void Le_VID_e_PID_do_caminho(string caminho, int vid, int pid) =>
        Assert.Equal(((ushort)vid, (ushort)pid), TextoEntrada.IdHardware(caminho));

    [Fact]
    public void Caminho_sem_VID_nao_tem_id_e_nome_curto_diz_o_tipo()
    {
        Assert.Null(TextoEntrada.IdHardware(@"\\?\ACPI#MSF0001#4&b3a46f&0#{884b96c3}"));
        Assert.StartsWith("ACPI ", TextoEntrada.NomeCurto(@"\\?\ACPI#MSF0001#4&b3a46f&0#{884b96c3}"));
        Assert.Equal("HID VID_0B05 PID_1ABE ASUS", TextoEntrada.NomeCurto(@"\\?\HID#VID_0B05&PID_1ABE&MI_02#x"));
        Assert.Equal("sem aparelho (injetado)", TextoEntrada.NomeCurto(""));
    }

    [Theory]
    [InlineData(0x7C, "VK_F13")]
    [InlineData(0x87, "VK_F24")]
    [InlineData(0x41, "VK_A")]
    [InlineData(0x1B, "VK_ESCAPE")]
    [InlineData(0xE9, "VK_0xE9")]
    public void Nomes_de_tecla_virtual(int vk, string nome) => Assert.Equal(nome, TextoEntrada.NomeVk((ushort)vk));

    [Fact]
    public void Ascii_tira_acentos_para_a_fonte_da_SDL()
    {
        Assert.Equal("botoes e direcao 12x", TextoEntrada.Ascii("botões e direção 12×"));
        Assert.Equal("seta ?", TextoEntrada.Ascii("seta →"));
    }

    [Fact]
    public void Hex_separa_bytes_e_corta_relatorios_longos()
    {
        Assert.Equal("5A 01 FF", TextoEntrada.Hex([0x5A, 0x01, 0xFF]));
        Assert.EndsWith(" ...", TextoEntrada.Hex(new byte[40], max: 8));
    }

    [Theory]
    [InlineData(0xFF31, 0x80, true)]   // fornecedor (ASUS)
    [InlineData(0x0C, 0x01, true)]     // consumidor
    [InlineData(0x01, 0x80, true)]     // controle de sistema
    [InlineData(0x01, 0x05, false)]    // gamepad: é da SDL
    [InlineData(0x01, 0x04, false)]    // joystick: é da SDL
    [InlineData(0x01, 0x06, false)]    // teclado: já registrado à parte
    [InlineData(0x01, 0x02, false)]    // mouse
    public void So_registra_colecoes_da_ASUS_que_nao_roubam_a_SDL(int pagina, int uso, bool esperado) =>
        Assert.Equal(esperado, MonitorRawInput.Interessa((ushort)pagina, (ushort)uso));
}

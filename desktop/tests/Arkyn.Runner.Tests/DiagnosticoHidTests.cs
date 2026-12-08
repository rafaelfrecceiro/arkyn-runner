// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using System.Text;
using Arkyn.Runner.Diagnostico.Entrada;
using Arkyn.Runner.Diagnostico.Hid;

namespace Arkyn.Runner.Tests;

/// <summary>T-091: diagnóstico HID só de leitura (ADR-018).</summary>
public sealed class DiagnosticoHidTests
{
    private const string CaminhoAsus = @"\\?\HID#VID_0B05&PID_1ABE&MI_02&Col01#8&1b3e4f&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";

    private static ColecaoHid Colecao(int numero = 3, ushort pagina = 0xFF31, ushort uso = 0x80, int entrada = 64) =>
        new(numero, CaminhoAsus, 0x0B05, 0x1ABE, pagina, uso, entrada, 64, 64, "N-KEY Device");

    [Fact]
    public void Primeiro_relatorio_e_inicial_igual_nao_vira_linha_e_mudanca_traz_os_bytes()
    {
        var c = new ComparadorRelatorios();
        Assert.True(c.Comparar(1, [0x5A, 0, 0, 0])!.Inicial);
        Assert.Null(c.Comparar(1, [0x5A, 0, 0, 0]));

        var d = c.Comparar(1, [0x5A, 0, 0x08, 0])!;

        Assert.False(d.Inicial);
        Assert.Equal([new ByteMudou(2, 0x00, 0x08)], d.Bytes);
        Assert.Equal("mudou b02:00>08", d.Texto());
        Assert.Equal("mudou b02:08>00", c.Comparar(1, [0x5A, 0, 0, 0])!.Texto()); // o soltar
    }

    [Fact]
    public void Cada_colecao_e_cada_id_tem_o_seu_ultimo_relatorio()
    {
        var c = new ComparadorRelatorios();
        c.Comparar(1, [0x01, 0xAA]);
        Assert.True(c.Comparar(1, [0x02, 0xAA])!.Inicial); // outro id na mesma coleção
        Assert.True(c.Comparar(2, [0x01, 0xAA])!.Inicial); // outra coleção
        Assert.Null(c.Comparar(1, [0x01, 0xAA]));
    }

    [Fact]
    public void Muitos_bytes_mudando_resume_o_resto()
    {
        var c = new ComparadorRelatorios();
        c.Comparar(1, new byte[20]);
        var novo = Enumerable.Range(0, 20).Select(i => (byte)(i == 0 ? 0 : 1)).ToArray();

        var texto = c.Comparar(1, novo)!.Texto();

        Assert.StartsWith("mudou b01:00>01 b02:00>01", texto);
        Assert.EndsWith(" +7", texto); // 19 mudaram, 12 na linha
    }

    [Fact]
    public void Roteiro_pede_M1_M2_View_Menu_e_Xbox_tocando_e_segurando_e_anda_pelo_relogio()
    {
        var textos = RoteiroHid.Passos.Select(p => p.Texto).ToList();
        foreach (var botao in new[] { "M1", "M2", "View", "Menu" })
        {
            Assert.Contains($"Toque {botao} três vezes, devagar.", textos);
            Assert.Contains($"Segure {botao} por 2 segundos e solte.", textos);
        }
        Assert.Contains(textos, t => t.StartsWith("Segure M1 e M2 juntos", StringComparison.Ordinal));
        Assert.Equal(2, textos.Count(t => t.Contains("botão Xbox", StringComparison.Ordinal)));
        Assert.True(textos.IndexOf("Toque M1 três vezes, devagar.") < textos.IndexOf("Toque M2 três vezes, devagar."));

        Assert.Equal(new PosicaoRoteiro(0, 5, false), RoteiroHid.Em(0));
        Assert.Equal(1, RoteiroHid.Em(5).Indice);
        Assert.Equal(3, RoteiroHid.Em(10).Restante, 3); // passo 2: de 5 a 13 s
        Assert.True(RoteiroHid.Em(RoteiroHid.Total).Terminou);
        Assert.Equal(RoteiroHid.Passos.Count, RoteiroHid.Em(RoteiroHid.Total + 1).Indice);
    }

    [Fact]
    public void Resumo_lista_cada_passo_com_as_fontes_e_os_bytes_e_diz_nada_nos_vazios()
    {
        var r = new ResumoPassos();
        r.Anotar(1, "hid #3 PID_1ABE FF31/80", [5]);
        r.Anotar(1, "hid #3 PID_1ABE FF31/80", [5, 2]);
        r.Anotar(1, "botao-sdl a (0)");
        r.Anotar(RoteiroHid.Passos.Count, "tecla-raw VK_F15 0x7E");

        var linhas = r.Linhas(RoteiroHid.Passos).ToList();

        Assert.Equal("passo  1/12 Não toque em nada: medindo o repouso. -> nada", linhas[0]);
        Assert.Equal("passo  2/12 Toque M1 três vezes, devagar.", linhas[1]);
        Assert.Equal("    botao-sdl a (0): 1x", linhas[2]);
        Assert.Equal("    hid #3 PID_1ABE FF31/80: 2x · bytes 2,5", linhas[3]);
        Assert.Equal("depois do roteiro", linhas[^2]);
        Assert.Equal("    tecla-raw VK_F15 0x7E: 1x", linhas[^1]);
    }

    [Fact]
    public void Colecao_tira_interface_e_subcolecao_do_caminho_e_diz_o_tipo()
    {
        var c = Colecao();
        Assert.Equal("#3 PID_1ABE MI_02 Col01 FF31/80", c.Rotulo);
        Assert.Equal("fornecedor", c.Tipo);
        Assert.False(c.ReservadaPeloWindows);
        Assert.Equal("gamepad", Colecao(pagina: 0x01, uso: 0x05).Tipo);
        Assert.True(Colecao(pagina: 0x01, uso: 0x06).ReservadaPeloWindows);
        Assert.Equal("consumidor", ColecaoHid.DescreverTipo(0x0C, 0x01));
        Assert.Equal("", new ColecaoHid(1, @"\\?\HID#VID_0B05&PID_1ABE#x", 0x0B05, 0x1ABE, 1, 5, 64, 0, 0, null).Interface);
    }

    [Fact]
    public void Linhas_do_arquivo_tem_tempo_fonte_e_o_relatorio_inteiro()
    {
        byte[] dados = [0x5A, 0x00, 0x08, 0x00];
        var d = new Diferenca(false, [new ByteMudou(2, 0, 8)]);

        Assert.Equal("   12.345 hid       #3 PID_1ABE MI_02 Col01 FF31/80 id=5A 4 B mudou b02:00>08 | 5A 00 08 00",
            ArquivoHid.LinhaRelatorio(12.345, Colecao(), dados, d));
        Assert.Equal("    5.000 passo     2/12 Toque M1 três vezes, devagar.",
            ArquivoHid.LinhaPasso(5, 1, 12, "Toque M1 três vezes, devagar."));
        var e = new EventoEntrada(DateTime.Now, FonteEntrada.BotaoSdl, "a (0)", "apertou", "#3 Xbox Controller");
        Assert.Equal("    0.500 botao-sdl a (0)                    apertou [#3 Xbox Controller]", ArquivoHid.LinhaEvento(0.5, e));
    }

    [Fact]
    public void Sem_colecao_da_ASUS_o_cabecalho_diz_nenhum_dispositivo_ASUS_encontrado()
    {
        Assert.Equal(["Nenhum dispositivo ASUS encontrado (nenhuma coleção HID com VID 0B05)."], ArquivoHid.LinhasColecoes(0x0B05, []));
        var com = ArquivoHid.LinhasColecoes(0x0B05, [(Colecao(), "lendo (só leitura, compartilhado)")]).ToList();
        Assert.Equal("Coleções HID do VID 0B05 (ASUS): 1", com[0]);
        Assert.EndsWith("\"N-KEY Device\" · lendo (só leitura, compartilhado)", com[1]);
    }

    [Fact]
    public void Arquivo_completo_tem_cabecalho_eventos_e_resumo()
    {
        var caminho = Path.Combine(Path.GetTempPath(), "Arkyn", "testes-t091", Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            using (var a = new ArquivoHid(caminho))
            {
                a.Cabecalho("1.2.3", 0x0B05, [], ["registrado 01/06"]);
                a.Passo(0, 0, RoteiroHid.Passos.Count, RoteiroHid.Passos[0]);
                a.Relatorio(0.1, Colecao(), [0x5A, 0x01], new Diferenca(true, []));
                a.Fim(1, "--segundos 1");
                var r = new ResumoPassos();
                r.Anotar(0, "hid x", [1]);
                a.Resumo(r.Linhas(RoteiroHid.Passos));
            }
            var texto = File.ReadAllText(caminho, Encoding.UTF8);
            Assert.Contains("# Arkyn · diagnóstico HID (T-091) · só leitura: nada é escrito no aparelho", texto);
            Assert.Contains("# Nenhum dispositivo ASUS encontrado", texto);
            Assert.Contains("## Eventos", texto);
            Assert.Contains("passo     1/12 Não toque em nada", texto);
            Assert.Contains("id=5A 2 B inicial | 5A 01", texto);
            Assert.Contains("fim       --segundos 1", texto);
            Assert.Contains("## Resumo por passo", texto);
            Assert.Contains("    hid x: 1x · bytes 1", texto);
        }
        finally
        {
            File.Delete(caminho);
        }
    }

    [Fact]
    public void Resumo_conta_apertos_e_eixos_mas_nao_o_soltar_nem_aparelhos()
    {
        EventoEntrada E(FonteEntrada f, string codigo, string descricao) => new(DateTime.Now, f, codigo, descricao, "");
        Assert.Equal("botao-sdl a (0)", DiagnosticoHid.ChaveResumo(E(FonteEntrada.BotaoSdl, "a (0)", "apertou")));
        Assert.Null(DiagnosticoHid.ChaveResumo(E(FonteEntrada.BotaoSdl, "a (0)", "soltou após 90 ms (toque curto)")));
        Assert.Equal("eixo-sdl lefttrigger (4) passou de +50%", DiagnosticoHid.ChaveResumo(E(FonteEntrada.EixoSdl, "lefttrigger (4)", "passou de +50% (20000)")));
        Assert.Null(DiagnosticoHid.ChaveResumo(E(FonteEntrada.EixoSdl, "lefttrigger (4)", "voltou ao centro (10)")));
        Assert.Null(DiagnosticoHid.ChaveResumo(E(FonteEntrada.Aparelho, "gamepad +", "Xbox")));
        Assert.Equal("tecla-raw VK_F15 0x7E", DiagnosticoHid.ChaveResumo(E(FonteEntrada.TeclaRaw, "VK_F15 0x7E", "apertou (scan 0x66)")));
    }

    [Fact]
    public void Texto_do_passo_quebra_sem_cortar_palavras()
    {
        Assert.Equal(["Toque o botão", "Xbox uma vez."], DiagnosticoHid.Quebrar("Toque o botão Xbox uma vez.", 14));
        Assert.Equal(["curto"], DiagnosticoHid.Quebrar("curto", 14));
    }

    /// <summary>Aceite: nenhuma chamada de escrita HID no código do diagnóstico (o grep do backlog, como teste).</summary>
    [Fact]
    public void Codigo_do_diagnostico_nao_tem_nenhuma_chamada_de_escrita_no_aparelho()
    {
        var pasta = Path.Combine(RaizDesktop(), "src", "Arkyn.Runner", "Diagnostico");
        var arquivos = Directory.GetFiles(Path.Combine(pasta, "Hid"), "*.cs").Concat(Directory.GetFiles(Path.Combine(pasta, "Entrada"), "*.cs")).ToList();
        Assert.Contains(arquivos, a => a.EndsWith("NativoHid.cs", StringComparison.Ordinal));
        string[] proibidos = ["HidD_Set", "WriteFile", "DeviceIoControl", "HidD_GetFeature", "HidD_GetInputReport", "GENERIC_WRITE", "0xC0000000", "FileAccess.Write", "FileAccess.ReadWrite"];
        foreach (var arquivo in arquivos)
        {
            var texto = File.ReadAllText(arquivo);
            foreach (var p in proibidos)
            {
                Assert.False(texto.Contains(p, StringComparison.Ordinal), $"{Path.GetFileName(arquivo)} contém {p}");
            }
        }
        Assert.Equal(0x80000000u, NativoHid.AcessoLeitura);
        Assert.Throws<ArgumentOutOfRangeException>(() => NativoHid.Abrir(CaminhoAsus, 0x40000000));
    }

    /// <summary>Aceite no PC: o exe de verdade roda o modo HID (sem janela, driver offscreen) e grava o arquivo.</summary>
    [Fact]
    public async Task Exe_roda_o_diagnostico_HID_e_diz_se_ha_aparelho_ASUS()
    {
        var pasta = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Arkyn", "testes-t091", Guid.NewGuid().ToString("N"))).FullName;
        var arquivo = Path.Combine(pasta, "hid.txt");
        try
        {
            var psi = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "Arkyn.Runner.exe"))
            {
                RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.UTF8,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var a in new[] { "--diagnostico", "--hid", "--segundos", "2", "--arquivo", arquivo, "--log", Path.Combine(pasta, "runner.log") })
            {
                psi.ArgumentList.Add(a);
            }
            psi.Environment["SDL_VIDEO_DRIVER"] = "offscreen";
            using var p = Process.Start(psi)!;
            var saida = p.StandardOutput.ReadToEndAsync();
            Assert.True(p.WaitForExit(30_000), "o diagnóstico não fechou com --segundos 2");
            Assert.Equal(0, p.ExitCode);

            var texto = File.ReadAllText(arquivo, Encoding.UTF8);
            Assert.True(texto.Contains("# Nenhum dispositivo ASUS encontrado", StringComparison.Ordinal) || texto.Contains("# Coleções HID do VID 0B05 (ASUS)", StringComparison.Ordinal), texto);
            Assert.Contains("passo     1/12", texto);
            Assert.Contains("fim       --segundos 2", texto);
            Assert.Contains("## Resumo por passo", texto);
            Assert.Contains("Diagnóstico HID encerrado", await saida);
        }
        finally
        {
            Directory.Delete(pasta, recursive: true); // o arquivo pode ter teclas digitadas durante o teste
        }
    }

    private static string RaizDesktop()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            // Arkyn.slnx no repositório do app; Arkyn.Runner.slnx no fonte público do Runner (T-137).
            if (File.Exists(Path.Combine(d.FullName, "Arkyn.slnx")) || File.Exists(Path.Combine(d.FullName, "Arkyn.Runner.slnx")))
            {
                return d.FullName;
            }
        }
        throw new DirectoryNotFoundException("Arkyn.slnx (ou Arkyn.Runner.slnx) não encontrado acima da saída do teste.");
    }
}

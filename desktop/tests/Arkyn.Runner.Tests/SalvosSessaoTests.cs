// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Catalogo;
using Arkyn.Runner.Saves;

namespace Arkyn.Runner.Tests;

/// <summary>
/// (v21, §6.3 <c>nucleo.salvos</c>, T-176) O diretório de save da sessão com um núcleo falso que, como o Genesis Plus GX no
/// Sega CD, lê <c>&lt;rom&gt;.brm</c> no load e grava no unload: o arquivo volta como <c>bram.brm</c> na pasta do jogo e
/// é entregue de novo mesmo com outro nome de ROM.
/// </summary>
public sealed class SalvosSessaoTests : IDisposable
{
    private static readonly SalvoNucleo[] Bram = [new("*.brm", "bram.brm")];

    private readonly string _raiz = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Arkyn", "testes-salvos", Guid.NewGuid().ToString("N"))).FullName;

    private string PastaJogo => Path.Combine(_raiz, "saves", "segacd", "s-4407");

    private string Sessao(int n) => Path.Combine(_raiz, "tmp", $"sessao-{n}", "saves");

    public void Dispose() => Directory.Delete(_raiz, recursive: true);

    [Theory]
    [InlineData("fbneo/*.fs", "eeprom.fs", "fbneo/gridlee.fs")]
    [InlineData("mame/cfg/*.cfg", "mame.cfg", "mame/cfg/gridlee.cfg")]
    [InlineData("mame/nvram/*/nvram", "mame.nvram", "mame/nvram/gridlee/nvram")]
    public void Save_de_arcade_volta_ao_caminho_que_o_nucleo_le(string padrao, string nome, string relativo)
    {
        var lista = new[] { new SalvoNucleo(padrao, nome) };
        using (var primeira = SalvosSessao.Criar(lista, PastaJogo, Sessao(1))!)
        {
            primeira.AntesDoLoad(@"D:\ROMs\gridlee.zip");
            var arquivo = Path.Combine(primeira.Pasta, relativo);
            Directory.CreateDirectory(Path.GetDirectoryName(arquivo)!);
            File.WriteAllText(arquivo, "recorde");
        }
        Assert.Equal("recorde", File.ReadAllText(Path.Combine(PastaJogo, nome)));
        using var segunda = SalvosSessao.Criar(lista, PastaJogo, Sessao(2))!;
        segunda.AntesDoLoad(@"E:\Arcade\gridlee.zip");
        Assert.Equal("recorde", File.ReadAllText(Path.Combine(segunda.Pasta, relativo)));
    }

    [Fact]
    public void Brm_do_nucleo_vira_bram_brm_e_volta_com_outro_nome_de_rom()
    {
        // Sessão 1: sem save; o núcleo grava "Sonic CD (Europe).brm" ao descarregar o jogo.
        using (var s1 = SalvosSessao.Criar(Bram, PastaJogo, Sessao(1))!)
        {
            var lido = NucleoFalso(s1, @"D:\ROMs\Sonic CD (Europe).cue", grava: "RAM do CD v1");
            Assert.Null(lido);
        }
        Assert.Equal("RAM do CD v1", File.ReadAllText(Path.Combine(PastaJogo, "bram.brm")));
        Assert.False(Directory.Exists(Path.Combine(_raiz, "tmp", "sessao-1")));
        Assert.False(File.Exists(Path.Combine(PastaJogo, "bram.brm.tmp")));

        // Sessão 2: o arquivo da ROM mudou de nome (outro aparelho); o núcleo acha o save no nome novo.
        using (var s2 = SalvosSessao.Criar(Bram, PastaJogo, Sessao(2))!)
        {
            var lido = NucleoFalso(s2, @"E:\Jogos\sonic-cd.cue", grava: "RAM do CD v2");
            Assert.Equal("RAM do CD v1", lido);
        }
        Assert.Equal("RAM do CD v2", File.ReadAllText(Path.Combine(PastaJogo, "bram.brm")));
    }

    [Fact]
    public void Sem_mudanca_nao_regrava_e_sem_salvos_nao_ha_sessao()
    {
        Directory.CreateDirectory(PastaJogo);
        var estavel = Path.Combine(PastaJogo, "bram.brm");
        File.WriteAllText(estavel, "igual");
        var antes = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(estavel, antes);

        using (var s = SalvosSessao.Criar(Bram, PastaJogo, Sessao(3))!)
        {
            Assert.Equal("igual", NucleoFalso(s, @"D:\x.cue", grava: "igual"));
        }

        Assert.Equal(antes, File.GetLastWriteTimeUtc(estavel)); // o sync não vê mudança à toa
        Assert.Null(SalvosSessao.Criar(null, PastaJogo, Sessao(4)));
        Assert.Null(SalvosSessao.Criar([], PastaJogo, Sessao(4)));
    }

    [Fact]
    public void Nome_diferente_do_esperado_ainda_volta_pelo_padrao()
    {
        using (var s = SalvosSessao.Criar(Bram, PastaJogo, Sessao(5))!)
        {
            s.AntesDoLoad(@"D:\ROMs\jogo.m3u");
            File.WriteAllText(Path.Combine(s.Pasta, "Disco 1.brm"), "gravado com outro nome"); // o núcleo usou o nome do disco
        }
        Assert.Equal("gravado com outro nome", File.ReadAllText(Path.Combine(PastaJogo, "bram.brm")));
    }

    [Fact]
    public void Nucleo_que_nao_gravou_nao_apaga_o_save()
    {
        Directory.CreateDirectory(PastaJogo);
        File.WriteAllText(Path.Combine(PastaJogo, "bram.brm"), "antigo");
        using (var s = SalvosSessao.Criar(Bram, PastaJogo, Sessao(6))!)
        {
            s.AntesDoLoad(@"D:\x.cue");
            File.Delete(Path.Combine(s.Pasta, "x.brm")); // recusou o jogo antes de gravar qualquer coisa
        }
        Assert.Equal("antigo", File.ReadAllText(Path.Combine(PastaJogo, "bram.brm")));
    }

    [Theory]
    [InlineData("pedido-42.json", "42")]
    [InlineData(@"C:\tmp\pedido-7.json", "7")]
    public void Sufixo_da_sessao_vem_do_pedido(string arquivo, string sufixo) =>
        Assert.Equal(sufixo, Program.SufixoSessao(arquivo));

    [Fact]
    public void Pedido_de_outro_nome_usa_o_processo() =>
        Assert.Equal($"p{Environment.ProcessId}", Program.SufixoSessao(@"C:\x\meu pedido.json"));

    /// <summary>
    /// O núcleo falso: no load lê <c>&lt;rom&gt;.brm</c> do diretório de save (o que o Runner entregou); no unload grava
    /// <paramref name="grava"/> no mesmo nome. Devolve o que leu.
    /// </summary>
    private static string? NucleoFalso(SalvosSessao sessao, string rom, string grava)
    {
        sessao.AntesDoLoad(rom);
        var brm = Path.Combine(sessao.Pasta, Path.GetFileNameWithoutExtension(rom) + ".brm");
        var lido = File.Exists(brm) ? File.ReadAllText(brm) : null;
        File.WriteAllText(brm, grava);
        return lido;
    }
}

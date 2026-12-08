// SPDX-License-Identifier: GPL-2.0-or-later
using System.IO.Compression;
using Arkyn.Runner.Libretro;

namespace Arkyn.Runner.Tests;

/// <summary>T-019: ROM em memória (zip) ou por caminho, sem nunca escrever na pasta de ROMs (RN-04).</summary>
public sealed class RomTests : IDisposable
{
    private readonly string _pasta = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Arkyn", "testes-rom", Guid.NewGuid().ToString("N"))).FullName;

    private string Tmp => Path.Combine(_pasta, "tmp");

    [Fact]
    public void Arquivo_solto_vai_para_a_memoria_sem_mudar_o_caminho()
    {
        var rom = Arquivo("jogo.gb", [1, 2, 3]);

        using var r = Rom.Abrir(rom, precisaCaminho: false, "gb|gbc|dmg", Tmp);

        Assert.Equal(rom, r.Caminho);
        Assert.Equal(new byte[] { 1, 2, 3 }, r.Dados);
    }

    [Fact]
    public void Nucleo_que_pede_caminho_recebe_so_o_caminho()
    {
        var rom = Arquivo("jogo.cue", [9]);

        using var r = Rom.Abrir(rom, precisaCaminho: true, "bin|cue", Tmp);

        Assert.Equal(rom, r.Caminho);
        Assert.Null(r.Dados);
    }

    [Fact]
    public void Zip_abre_em_memoria_com_a_entrada_que_o_nucleo_aceita()
    {
        var zip = Zip("jogo.zip", ("leia-me.txt", [0]), ("Jogo (Brasil).sms", [7, 7]));
        var antes = File.GetLastWriteTimeUtc(zip);

        using var r = Rom.Abrir(zip, precisaCaminho: false, "md|sms|gg", Tmp);

        // Convenção do RetroArch: o núcleo vê a extensão da entrada (o Genesis Plus GX decide o sistema por ela).
        Assert.Equal(zip + "#Jogo (Brasil).sms", r.Caminho);
        Assert.Equal(new byte[] { 7, 7 }, r.Dados);
        Assert.False(Directory.Exists(Tmp)); // nada extraído
        Assert.Equal(antes, File.GetLastWriteTimeUtc(zip));
    }

    [Fact]
    public void Zip_de_disco_extrai_no_tmp_aponta_o_cue_e_apaga_no_fim()
    {
        var zip = Zip("disco.zip", ("Disco (Faixa 1).bin", [1]), ("Disco.cue", [2]));

        string pasta;
        using (var r = Rom.Abrir(zip, precisaCaminho: true, "bin|cue|img", Tmp))
        {
            Assert.EndsWith("Disco.cue", r.Caminho);
            Assert.StartsWith(Tmp, r.Caminho);
            Assert.True(File.Exists(r.Caminho));
            Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(r.Caminho)!, "Disco (Faixa 1).bin")));
            Assert.Null(r.Dados);
            pasta = Path.GetDirectoryName(r.Caminho)!;
        }
        Assert.False(Directory.Exists(pasta));
    }

    [Fact]
    public void Zip_com_entrada_fora_da_pasta_e_recusado()
    {
        var zip = Zip("malicioso.zip", ("..\\..\\fora.cue", [1]));

        Assert.Throws<RomIlegivelException>(() => Rom.Abrir(zip, precisaCaminho: true, "cue", Tmp));
        Assert.False(File.Exists(Path.Combine(_pasta, "fora.cue")));
    }

    [Fact]
    public void Zip_corrompido_sem_entrada_valida_ou_rom_ausente_sao_ilegiveis()
    {
        var corrompido = Arquivo("corrompido.zip", [.. Enumerable.Range(0, 300).Select(i => (byte)i)]);
        var semValida = Zip("sem.zip", ("x.txt", [1]));

        Assert.Throws<RomIlegivelException>(() => Rom.Abrir(corrompido, false, "gb", Tmp));
        Assert.Throws<RomIlegivelException>(() => Rom.Abrir(semValida, false, "gb", Tmp));
        Assert.Throws<RomIlegivelException>(() => Rom.Abrir(Path.Combine(_pasta, "nao-existe.gb"), false, "gb", Tmp));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Arquivo_de_0_byte_e_rom_ilegivel_B003(bool precisaCaminho)
    {
        // O Snes9x aceitava 0 byte e abria com tela preta (código 0, QA do M1 sprint 2).
        var vazio = Arquivo("vazio.sfc", []);
        var zip = Zip("vazio.zip", ("leia-me.txt", [1]), ("Jogo (Brasil).sfc", []));

        var erro = Assert.Throws<RomIlegivelException>(() => Rom.Abrir(vazio, precisaCaminho, "sfc|smc", Tmp));
        Assert.Contains("vazia", erro.Message);
        Assert.Throws<RomIlegivelException>(() => Rom.Abrir(zip, precisaCaminho, "sfc|smc", Tmp));
        Assert.False(Directory.Exists(Tmp) && Directory.EnumerateFileSystemEntries(Tmp).Any()); // nada extraído
    }

    [Fact]
    public void Nucleo_que_aceita_zip_recebe_o_zip_inteiro()
    {
        var zip = Zip("arcade.zip", ("a.bin", [1]));

        using var r = Rom.Abrir(zip, precisaCaminho: true, "zip|7z", Tmp);

        Assert.Equal(zip, r.Caminho);
    }

    private string Arquivo(string nome, byte[] dados)
    {
        var caminho = Path.Combine(_pasta, nome);
        File.WriteAllBytes(caminho, dados);
        return caminho;
    }

    private string Zip(string nome, params (string Nome, byte[] Dados)[] entradas)
    {
        var caminho = Path.Combine(_pasta, nome);
        using var zip = ZipFile.Open(caminho, ZipArchiveMode.Create);
        foreach (var (n, d) in entradas)
        {
            using var s = zip.CreateEntry(n).Open();
            s.Write(d);
        }
        return caminho;
    }

    public void Dispose() => Directory.Delete(_pasta, recursive: true);
}

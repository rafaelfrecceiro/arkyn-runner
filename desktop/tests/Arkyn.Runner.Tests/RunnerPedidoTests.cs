// SPDX-License-Identifier: GPL-2.0-or-later
using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Arkyn.Core.Catalogo;
using Arkyn.Core.Identificacao;
using Arkyn.Core.Contrato;
using Arkyn.Core.Contrato.Pipe;
using Arkyn.Core.Contrato.Ponte;

namespace Arkyn.Runner.Tests;

/// <summary>
/// Aceite da T-019 com o <c>Arkyn.Runner.exe</c> de verdade, no modo de produção (<c>--pedido</c>, §7.2): os 6 núcleos
/// abrem uma ROM homebrew cada, zip em memória e zip de disco, códigos de saída, <c>.srm</c> entre sessões e o log
/// na pasta nova. Sem tela: a SDL usa os drivers <c>offscreen</c> e <c>dummy</c> (o Runner cai do D3D11 para o
/// renderer por software). Sem os insumos de <c>desktop\scripts\baixar-spike-runner.ps1</c>, os testes com núcleo
/// ficam como ignorados.
/// </summary>
public sealed class RunnerPedidoTests : IDisposable
{
    private readonly string _pasta = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Arkyn", "testes-t019", Guid.NewGuid().ToString("N"))).FullName;

    [FactComInsumos("fceumm_libretro.dll", "thwaite.nes")]
    public void FCEUmm_abre() => Abre(SistemaId.Nes, "fceumm_libretro.dll", "thwaite.nes");

    [FactComInsumos("snes9x_libretro.dll", "shmup.sfc")]
    public void Snes9x_abre() => Abre(SistemaId.Snes, "snes9x_libretro.dll", "shmup.sfc");

    [FactComInsumos("genesis_plus_gx_libretro.dll", "alexvsbus.md")]
    public void Genesis_Plus_GX_abre() => Abre(SistemaId.Md, "genesis_plus_gx_libretro.dll", "alexvsbus.md");

    [FactComInsumos("gambatte_libretro.dll", "libbet.gb")]
    public void Gambatte_abre() => Abre(SistemaId.Gb, "gambatte_libretro.dll", "libbet.gb");

    [FactComInsumos("mgba_libretro.dll", "BlindJump.gba")]
    public void MGBA_abre() => Abre(SistemaId.Gba, "mgba_libretro.dll", "BlindJump.gba");

    [FactComInsumos("pcsx_rearmed_libretro.dll", "TETRADE_PSX.cue")]
    public void PCSX_ReARMed_abre() => Abre(SistemaId.Ps1, "pcsx_rearmed_libretro.dll", "TETRADE_PSX.cue");

    [FactComInsumos("gambatte_libretro.dll", "libbet.gb")]
    public void Zip_abre_em_memoria()
    {
        var zip = Path.Combine(_pasta, "libbet.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            z.CreateEntryFromFile(InsumosSpike.Jogo("libbet.gb"), "Libbet (Homebrew).gb");
        }

        var (codigo, saida) = Rodar(Pedido(SistemaId.Gb, "gambatte_libretro.dll", zip), segundos: 1);

        Assert.Equal(0, codigo);
        Assert.Contains($"ROM: em memória ({32768:N0} bytes)", saida); // o Runner formata na cultura da máquina, como o teste
        Assert.Contains("libbet.zip#Libbet (Homebrew).gb", saida);
    }

    [FactComInsumos("pcsx_rearmed_libretro.dll", "TETRADE_PSX.cue")]
    public void Zip_de_disco_extrai_no_tmp_e_apaga_ao_sair()
    {
        var zip = Path.Combine(_pasta, "tetrade.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            z.CreateEntryFromFile(InsumosSpike.Jogo("TETRADE_PSX.bin"), "TETRADE_PSX.bin");
            z.CreateEntryFromFile(InsumosSpike.Jogo("TETRADE_PSX.cue"), "TETRADE_PSX.cue");
        }

        var (codigo, saida) = Rodar(Pedido(SistemaId.Ps1, "pcsx_rearmed_libretro.dll", zip), segundos: 1);

        Assert.Equal(0, codigo);
        Assert.Contains("ROM: pelo caminho", saida);
        Assert.Contains("TETRADE_PSX.cue", saida);
        Assert.Empty(Directory.GetDirectories(Path.Combine(_pasta, "tmp"), "rom-*"));
    }

    [Fact]
    public void Nucleo_ausente_sai_com_10()
    {
        var (codigo, _) = Rodar(Pedido(SistemaId.Gb, "nao_existe_libretro.dll", InsumosSpike.Jogo("libbet.gb")));

        Assert.Equal((int)CodigoSaidaRunner.NucleoAusente, codigo);
    }

    [Fact]
    public void Nucleo_que_nao_e_dll_sai_com_10()
    {
        var falso = Path.Combine(_pasta, "falso_libretro.dll");
        File.WriteAllText(falso, "isto não é uma DLL");

        var (codigo, _) = Rodar(Pedido(SistemaId.Gb, falso, InsumosSpike.Jogo("libbet.gb")));

        Assert.Equal((int)CodigoSaidaRunner.NucleoAusente, codigo);
    }

    [FactComInsumos("gambatte_libretro.dll", "libbet.gb")]
    public void Zip_corrompido_ou_rom_ausente_sai_com_12()
    {
        var corrompido = Path.Combine(_pasta, "corrompido.zip");
        File.WriteAllBytes(corrompido, Lixo(4096));

        Assert.Equal((int)CodigoSaidaRunner.RomIlegivel, Rodar(Pedido(SistemaId.Gb, "gambatte_libretro.dll", corrompido)).Codigo);
        Assert.Equal((int)CodigoSaidaRunner.RomIlegivel, Rodar(Pedido(SistemaId.Gb, "gambatte_libretro.dll", Path.Combine(_pasta, "nao-existe.gb"))).Codigo);
    }

    /// <summary>B-003: o Snes9x aceitava uma ROM de 0 byte e abria a tela preta com código 0.</summary>
    [FactComInsumos("snes9x_libretro.dll", "shmup.sfc")]
    public void Rom_de_0_byte_sai_com_12_sem_abrir_a_janela()
    {
        var vazia = Path.Combine(_pasta, "vazia.sfc");
        File.WriteAllBytes(vazia, []);

        var (codigo, saida) = Rodar(Pedido(SistemaId.Snes, "snes9x_libretro.dll", vazia), segundos: 2);

        Assert.Equal((int)CodigoSaidaRunner.RomIlegivel, codigo);
        Assert.DoesNotContain("Jogo carregado:", saida);
        Assert.DoesNotContain("---- Resumo ----", saida);
    }

    [FactComInsumos("gambatte_libretro.dll", "libbet.gb")]
    public void Rom_corrompida_que_o_nucleo_recusa_sai_com_13()
    {
        // Download cortado no meio do cabeçalho do cartucho (0x100–0x14F): o Gambatte recusa. Bytes aleatórios nem
        // sempre servem: o Snes9x e o Genesis Plus GX rodam qualquer coisa, e o Gambatte aceita alguns cabeçalhos.
        var lixo = Path.Combine(_pasta, "corrompida.gb");
        File.WriteAllBytes(lixo, File.ReadAllBytes(InsumosSpike.Jogo("libbet.gb"))[..0x140]);

        var (codigo, _) = Rodar(Pedido(SistemaId.Gb, "gambatte_libretro.dll", lixo));

        Assert.Equal((int)CodigoSaidaRunner.JogoRecusado, codigo);
    }

    [Fact]
    public void Pedido_invalido_sai_com_2()
    {
        var arquivo = Path.Combine(_pasta, "pedido.json");
        File.WriteAllText(arquivo, """{ "jogo": 1 }""");

        Assert.Equal(2, Rodar(["--pedido", arquivo]).Codigo);
    }

    /// <summary>
    /// O BlindJump (mGBA) escreve na SAVE_RAM logo no começo: a 1ª sessão cria o <c>.srm</c>. Uma marca posta no fim do
    /// arquivo entre as sessões só continua lá depois da 2ª se ele voltou para a memória do núcleo (a 2ª sessão regrava
    /// o <c>.srm</c> a partir da memória).
    /// </summary>
    [FactComInsumos("mgba_libretro.dll", "BlindJump.gba")]
    public void Srm_sobrevive_a_sair_e_voltar()
    {
        var pedido = Pedido(SistemaId.Gba, "mgba_libretro.dll", InsumosSpike.Jogo("BlindJump.gba"));
        var srm = Path.Combine(_pasta, "saves", "c-teste.srm");

        var (codigo1, _) = Rodar(pedido, segundos: 3);
        Assert.Equal(0, codigo1);
        Assert.True(File.Exists(srm), "A 1ª sessão não gravou o .srm.");
        Assert.False(File.Exists(srm + ".tmp"));

        var dados = File.ReadAllBytes(srm);
        byte[] marca = [0x41, 0x52, 0x4B, 0x59, 0x4E, 0x2D, 0x54, 0x30, 0x31, 0x39];
        marca.CopyTo(dados, dados.Length - marca.Length);
        File.WriteAllBytes(srm, dados);

        var (codigo2, saida2) = Rodar(pedido, segundos: 3);
        Assert.Equal(0, codigo2);
        Assert.Contains($"SRAM: {dados.Length:N0} bytes carregados", saida2);
        var depois = File.ReadAllBytes(srm);
        Assert.Equal(marca, depois[^marca.Length..]);
    }

    /// <summary>
    /// T-084 (v4): o <c>volume</c> do pedido (o <c>config.volumeJogos</c>) vira o ganho do stream de áudio da SDL; o log
    /// mostra o ganho lido de volta da SDL (driver <c>dummy</c>, sem som).
    /// </summary>
    [FactComInsumos("gambatte_libretro.dll", "libbet.gb")]
    public void Volume_do_pedido_vira_o_ganho_do_audio()
    {
        foreach (var (volume, ganho) in new[] { (50, "0.5"), (100, "1"), (0, "0") })
        {
            var (codigo, saida) = Rodar(Pedido(SistemaId.Gb, "gambatte_libretro.dll", InsumosSpike.Jogo("libbet.gb"), volume: volume), segundos: 1);

            Assert.Equal(0, codigo);
            Assert.Contains($", ganho {ganho}", saida);
        }
    }

    /// <summary>
    /// Sem <c>--log</c>, o Runner grava no arquivo diário da <c>Log.PastaPadrao</c>. Com o <c>ARKYN_RAIZ_TESTE</c> (que o
    /// <see cref="Rodar(string[], bool)"/> sempre passa) ela é <c>&lt;raiz&gt;\Arkyn\logs</c>, e o log do dono em
    /// <c>%LOCALAPPDATA%\Arkyn\logs</c> fica intocado (B-039: antes, 2 linhas entravam lá a cada rodada da suíte).
    /// </summary>
    [Fact]
    public void Log_do_runner_sai_na_pasta_nova()
    {
        // O nome do pedido marca esta execução.
        var marca = $"pedido-marca-{Guid.NewGuid():N}.json";
        var arquivo = Path.Combine(_pasta, marca);
        File.WriteAllText(arquivo, "{}");

        var (codigo, _) = Rodar(["--pedido", arquivo], comLog: false);

        Assert.Equal(2, codigo);
        var hoje = Directory.GetFiles(Path.Combine(_pasta, "Arkyn", "logs"), $"runner-{DateTime.Now:yyyyMMdd}*.log");
        Assert.NotEmpty(hoje);
        Assert.Contains(hoje, f => LerCompartilhado(f).Contains(marca, StringComparison.Ordinal));
        // Só leitura: a marca não pode ter ido para o log de quem usa o PC.
        var dono = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Arkyn", "logs");
        if (Directory.Exists(dono))
        {
            Assert.DoesNotContain(Directory.GetFiles(dono, "runner-*.log"), f => LerCompartilhado(f).Contains(marca, StringComparison.Ordinal));
        }
    }

    // ---- T-020: auto-save na saída e carregarAuto (código 15) ----

    public static TheoryData<string, string, string> Nucleos() => new()
    {
        { "nes", "fceumm_libretro.dll", "thwaite.nes" },
        { "snes", "snes9x_libretro.dll", "shmup.sfc" },
        { "md", "genesis_plus_gx_libretro.dll", "alexvsbus.md" },
        { "gb", "gambatte_libretro.dll", "libbet.gb" },
        { "gba", "mgba_libretro.dll", "BlindJump.gba" },
        { "ps1", "pcsx_rearmed_libretro.dll", "TETRADE_PSX.cue" },
    };

    /// <summary>
    /// Cada núcleo grava o trio <c>auto.*</c> ao sair, com o próprio nome e versão no <c>.json</c>, e a sessão seguinte
    /// com <c>carregarAuto</c> abre nele (sem os insumos do spike, o caso vira um "não aplicável" que passa).
    /// </summary>
    [Theory]
    [MemberData(nameof(Nucleos))]
    public void Auto_save_na_saida_e_carregarAuto_volta_nele(string sistema, string nucleo, string rom)
    {
        if (!InsumosSpike.Existem(nucleo, rom))
        {
            return;
        }
        var id = JsonSerializer.Deserialize<SistemaId>($"\"{sistema}\"", JsonPonte.Opcoes);
        var (codigo1, saida1) = Rodar(Pedido(id, nucleo, InsumosSpike.Jogo(rom)), segundos: 2);
        Assert.Equal(0, codigo1);
        var saves = Path.Combine(_pasta, "saves");
        Assert.True(File.Exists(Path.Combine(saves, "auto.state")), saida1);
        Assert.True(new FileInfo(Path.Combine(saves, "auto.png")).Length > 100);
        var meta = JsonDocument.Parse(File.ReadAllText(Path.Combine(saves, "auto.json"))).RootElement;
        Assert.Equal(sistema, meta.GetProperty("sistema").GetString());
        Assert.Contains($"Gravado: auto-save ({meta.GetProperty("nucleo").GetString()} {meta.GetProperty("versaoNucleo").GetString()})", saida1);
        Assert.Empty(Directory.GetFiles(saves, "slot-*"));

        var (codigo2, saida2) = Rodar(Pedido(id, nucleo, InsumosSpike.Jogo(rom), carregarAuto: true), segundos: 1);

        Assert.Equal(0, codigo2);
        Assert.Contains("Slot auto carregado", saida2);
    }

    [FactComInsumos("gambatte_libretro.dll", "libbet.gb")]
    public void Auto_de_outra_versao_ao_continuar_sai_com_15_sem_tocar_no_auto()
    {
        Assert.Equal(0, Rodar(Pedido(SistemaId.Gb, "gambatte_libretro.dll", InsumosSpike.Jogo("libbet.gb")), segundos: 1).Codigo);
        var json = Path.Combine(_pasta, "saves", "auto.json");
        var meta = JsonNode.Parse(File.ReadAllText(json))!;
        meta["versaoNucleo"] = "0.0.1-antiga";
        File.WriteAllText(json, meta.ToJsonString());
        var antes = Fotografar(Path.Combine(_pasta, "saves"));

        var (codigo, saida) = Rodar(Pedido(SistemaId.Gb, "gambatte_libretro.dll", InsumosSpike.Jogo("libbet.gb"), carregarAuto: true), segundos: 1);

        Assert.Equal((int)CodigoSaidaRunner.SaveIncompativel, codigo);
        Assert.Contains("outra versão do emulador", saida);
        Assert.DoesNotContain("---- Resumo ----", saida); // saiu antes da janela e do laço
        Assert.Equal(antes, Fotografar(Path.Combine(_pasta, "saves")));
    }

    [FactComInsumos("gambatte_libretro.dll", "libbet.gb")]
    public void CarregarAuto_sem_auto_comeca_do_inicio()
    {
        var (codigo, saida) = Rodar(Pedido(SistemaId.Gb, "gambatte_libretro.dll", InsumosSpike.Jogo("libbet.gb"), carregarAuto: true), segundos: 1);

        Assert.Equal(0, codigo);
        Assert.Contains("não tem auto-save: começa do início", saida);
        Assert.True(File.Exists(Path.Combine(_pasta, "saves", "auto.json"))); // e grava o primeiro ao sair
    }

    [FactComInsumos("gambatte_libretro.dll", "libbet.gb")]
    public void Sistema_sem_slots_nao_grava_auto()
    {
        var (codigo, _) = Rodar(Pedido(SistemaId.Gb, "gambatte_libretro.dll", InsumosSpike.Jogo("libbet.gb"), slots: 0), segundos: 1);

        Assert.Equal(0, codigo);
        Assert.Empty(Directory.GetFiles(Path.Combine(_pasta, "saves"), "auto.*"));
    }

    // ---- T-159: o tipo de controle na porta 1 e o analógico como direcional ----

    [FactComInsumos("pcsx_rearmed_libretro.dll", "TETRADE_PSX.cue")]
    public void PS1_abre_com_o_DualShock_na_porta_1()
    {
        var (codigo, saida) = Rodar(Pedido(SistemaId.Ps1, "pcsx_rearmed_libretro.dll", InsumosSpike.Jogo("TETRADE_PSX.cue")), segundos: 2);

        Assert.Equal(0, codigo);
        Assert.Contains("Controle na porta 1: dualshock (dispositivo 517)", saida); // RETRO_DEVICE_SUBCLASS(ANALOG, 1)
        Assert.DoesNotContain("Analógico esquerdo como direcional", saida); // no PS1 o analógico é analógico
    }

    [FactComInsumos("gambatte_libretro.dll", "libbet.gb")]
    public void Dispositivo_que_o_nucleo_nao_publica_avisa_e_fica_no_padrao()
    {
        var (codigo, saida) = Rodar(Pedido(SistemaId.Gb, "gambatte_libretro.dll", InsumosSpike.Jogo("libbet.gb"),
            entrada: new EntradaPedido(AnalogicoNoDirecional: true, Dispositivo: "dualshock")), segundos: 1);

        Assert.Equal(0, codigo);
        Assert.Contains("Controle \"dualshock\" pedido, mas o núcleo", saida);
        Assert.Contains("fica o padrão do núcleo", saida);
        Assert.DoesNotContain("Controle na porta 1", saida);
        Assert.Contains("Analógico esquerdo como direcional", saida);
    }

    private static SortedDictionary<string, string> Fotografar(string pasta) =>
        new(Directory.GetFiles(pasta).ToDictionary(
            f => Path.GetFileName(f),
            f => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f))) + "@" + File.GetLastWriteTimeUtc(f).Ticks), StringComparer.Ordinal);

    private void Abre(SistemaId sistema, string nucleo, string rom)
    {
        var (codigo, saida) = Rodar(Pedido(sistema, nucleo, InsumosSpike.Jogo(rom)), segundos: 2);

        Assert.Equal(0, codigo);
        Assert.Contains("Jogo carregado:", saida);
        Assert.Contains("---- Resumo ----", saida);
    }


    [FactComPs2]
    public void Ps2_importa_bios_executa_o_disco_e_continua_pelo_autosave()
    {
        var insumos = Path.GetFullPath(Environment.GetEnvironmentVariable("ARKYN_PS2_TESTES")!);
        var catalogo = LeitorCatalogo.Embutido.Catalogo;
        var sistema = Assert.IsType<SistemaCatalogo>(catalogo.Sistema(SistemaId.Ps2));
        var rom = Path.Combine(insumos, "cubes-demo.iso");
        Assert.Equal(SistemaId.Ps2, new LeitorRom(catalogo).Ler(rom).Sistema);

        var pastaBios = Path.Combine(_pasta, "bios");
        var conferencia = new ConferenciaBios(new PastaBiosFixa(pastaBios));
        Assert.NotNull(conferencia.PrimeiraFaltando(sistema));
        new ImportadorBios(conferencia).Importar(sistema, Path.Combine(insumos, "bios.bin"));
        Assert.Null(conferencia.PrimeiraFaltando(sistema));

        var dll = Path.Combine(insumos, sistema.Nucleo.Arquivo);
        var arquivo = Pedido(sistema.Id, dll, rom);
        var pedido = LeitorPedido.Ler(arquivo) with
        {
            Nucleo = new NucleoPedido(dll, sistema.Nucleo.Versao, sistema.Nucleo.Opcoes, sistema.Nucleo.Salvos),
            Recursos = sistema.Recursos,
        };
        File.WriteAllText(arquivo, JsonSerializer.Serialize(pedido, JsonPonte.Opcoes));
        var (codigo, saida) = Rodar(arquivo, segundos: 7);
        Assert.True(codigo == 0, saida);
        Assert.Contains("ELF (cdrom0:", saida);
        Assert.Contains("Gravado: auto-save", saida);
        var cartao = Assert.Single(sistema.Nucleo.Salvos!);
        Assert.Equal(8650752, new FileInfo(Path.Combine(pedido.Pastas.Saves, cartao.Nome)).Length);

        var chd = Path.Combine(insumos, "cubes-demo.chd");
        if (!File.Exists(chd))
        {
            chd = Path.Combine(_pasta, "demo-no-ally.chd");
            CriarChdDvdSemCompressao(rom, chd);
        }
        var leitor = new LeitorRom(catalogo);
        var discoChd = leitor.Ler(chd);
        Assert.Equal((SistemaId.Ps2, leitor.Ler(rom).Serial), (discoChd.Sistema, discoChd.Serial));
        pedido = pedido with { Jogo = pedido.Jogo with { Caminho = chd }, CarregarAuto = true };
        File.WriteAllText(arquivo, JsonSerializer.Serialize(pedido, JsonPonte.Opcoes));
        var (retomada, log) = Rodar(arquivo, segundos: 7);
        Assert.True(retomada == 0, log);
        Assert.Contains("Slot auto carregado", log);
        Assert.Contains($"{cartao.Nome} entregue ao núcleo como {Path.GetFileNameWithoutExtension(chd)}.ps2", log);
    }

    private static void CriarChdDvdSemCompressao(string iso, string chd)
    {
        const uint setor = 2048;
        const uint hunk = 4096;
        var dados = File.ReadAllBytes(iso);
        var hunks = (uint)((dados.Length + hunk - 1) / hunk);
        var cabecalho = new byte[124];
        "MComprHD"u8.CopyTo(cabecalho);
        BinaryPrimitives.WriteUInt32BigEndian(cabecalho.AsSpan(8), (uint)cabecalho.Length);
        BinaryPrimitives.WriteUInt32BigEndian(cabecalho.AsSpan(12), 5);
        BinaryPrimitives.WriteUInt64BigEndian(cabecalho.AsSpan(32), (ulong)dados.Length);
        BinaryPrimitives.WriteUInt64BigEndian(cabecalho.AsSpan(40), (ulong)cabecalho.Length);
        var metadados = (uint)cabecalho.Length + (4 * hunks);
        BinaryPrimitives.WriteUInt64BigEndian(cabecalho.AsSpan(48), metadados);
        BinaryPrimitives.WriteUInt32BigEndian(cabecalho.AsSpan(56), hunk);
        BinaryPrimitives.WriteUInt32BigEndian(cabecalho.AsSpan(60), setor);
        var primeiroBloco = (metadados + 17 + hunk - 1) / hunk;

        using var fluxo = File.Create(chd);
        fluxo.Write(cabecalho);
        Span<byte> entrada = stackalloc byte[4];
        for (var i = 0u; i < hunks; i++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(entrada, primeiroBloco + i);
            fluxo.Write(entrada);
        }
        fluxo.Write("DVD \x01\0\0\x01\0\0\0\0\0\0\0\0\0"u8);
        fluxo.Position = primeiroBloco * hunk;
        fluxo.Write(dados);
        fluxo.SetLength((primeiroBloco + hunks) * hunk);
    }

    private sealed class FactComPs2Attribute : FactAttribute
    {
        public FactComPs2Attribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ARKYN_PS2_TESTES")))
            {
                Skip = "Aponte ARKYN_PS2_TESTES para a pasta de fixtures local do PS2.";
            }
        }
    }

    private string Pedido(SistemaId sistema, string nucleo, string rom, bool carregarAuto = false, int slots = 10, int volume = 0,
        EntradaPedido? entrada = null)
    {
        var p = new PedidoJogo(
            new JogoPedido(1, rom, sistema, "c-teste", 0, "Jogo de teste"),
            new NucleoPedido(Path.IsPathRooted(nucleo) ? nucleo : InsumosSpike.Nucleo(nucleo), "teste", new Dictionary<string, string>()),
            new PastasPedido(Path.Combine(_pasta, "bios"), Path.Combine(_pasta, "saves"), Path.Combine(_pasta, "tmp"), Path.Combine(_pasta, "capturas")),
            carregarAuto,
            new Recursos(true, [1, 2, 4, 6, 8, 12], slots),
            new RewindPedido(30, 1, 512),
            Volume: volume,
            entrada ?? EntradaPedido.Do(Arkyn.Core.Catalogo.LeitorCatalogo.Embutido.Catalogo.Sistema(sistema)!.Entrada), // v10
            AjustesImagem.Padrao); // v12
        var arquivo = Path.Combine(_pasta, $"pedido-{Guid.NewGuid():N}.json");
        File.WriteAllText(arquivo, JsonSerializer.Serialize(p, JsonPonte.Opcoes));
        return arquivo;
    }

    private (int Codigo, string Saida) Rodar(string pedido, int segundos = 1) =>
        Rodar(["--pedido", pedido, "--segundos", segundos.ToString(CultureInfo.InvariantCulture), "--janela"]);

    private (int Codigo, string Saida) Rodar(string[] args, bool comLog = true)
    {
        var psi = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "Arkyn.Runner.exe"))
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
        };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }
        if (comLog)
        {
            psi.ArgumentList.Add("--log");
            psi.ArgumentList.Add(Path.Combine(_pasta, $"runner-{Guid.NewGuid():N}.log"));
        }
        psi.Environment["SDL_VIDEO_DRIVER"] = "offscreen";
        psi.Environment["SDL_AUDIO_DRIVER"] = "dummy";
        psi.Environment["ARKYN_RAIZ_TESTE"] = _pasta; // B-039: nada do Runner cai nas pastas de quem usa o PC
        using var p = Process.Start(psi)!;
        var saida = p.StandardOutput.ReadToEnd();
        Assert.True(p.WaitForExit(60_000), "O Runner não terminou em 60 s.");
        return (p.ExitCode, saida);
    }

    private static byte[] Lixo(int tamanho)
    {
        var b = new byte[tamanho];
        new Random(19).NextBytes(b);
        return b;
    }

    private static string LerCompartilhado(string arquivo)
    {
        using var f = new FileStream(arquivo, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var r = new StreamReader(f);
        return r.ReadToEnd();
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_pasta, recursive: true);
        }
        catch (IOException)
        {
            // o Windows às vezes segura o arquivo de log por um instante depois de o processo sair
        }
    }
}

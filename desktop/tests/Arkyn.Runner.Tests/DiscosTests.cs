// SPDX-License-Identifier: GPL-2.0-or-later
using System.Collections.Concurrent;
using System.Text.Json;
using Arkyn.Core.Contrato.Pipe;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Core.Slots;
using Arkyn.Runner.Libretro;
using Arkyn.Runner.Pipe;
using Arkyn.Runner.Saves;

namespace Arkyn.Runner.Tests;

/// <summary>
/// T-117 sem núcleo: nomes dos discos, o <c>disco</c> do <c>slot-NN.json</c>, o disco posto antes do
/// <c>retro_unserialize</c> e o comando <c>disco</c> do pipe. O núcleo de verdade (PCSX ReARMed com um <c>.m3u</c>
/// homebrew) fica no <c>SessaoRunnerTests</c> do Shell.
/// </summary>
public sealed class DiscosTests : IDisposable
{
    private readonly string _pasta = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Arkyn", "testes-discos", Guid.NewGuid().ToString("N"))).FullName;
    private readonly GravadorSaves _gravador = new();
    private readonly List<string> _ordem = [];

    [Theory]
    [InlineData(@"C:\roms\Final Fantasy VII (USA) (Disc 1).chd", "Final Fantasy VII (Disc 1)")]
    [InlineData(@"C:\roms\Ecos de Vária (Disco 2).cue", "Ecos de Vária (Disco 2)")]
    [InlineData(@"C:\roms\meu_jogo [v1.1] (CD3).bin", "meu jogo (CD3)")]
    [InlineData(@"C:\roms\Jogo (Europe) (En,Fr).cue", "Jogo")]
    [InlineData(@"C:\roms\(USA).cue", "(USA)")]
    public void Nome_do_disco_e_o_arquivo_limpo_com_o_numero_do_disco(string arquivo, string esperado) =>
        Assert.Equal(esperado, DiscosJogo.NomeLimpo(arquivo));

    [Fact]
    public void Discos_so_com_mais_de_um_e_nomes_das_linhas_do_m3u()
    {
        var m3u = Path.Combine(_pasta, "Jogo.m3u");
        File.WriteAllText(m3u, "# discos\nJogo (USA) (Disc 1).cue\r\nsub/Jogo (USA) (Disc 2).chd\n");

        Assert.Null(DiscosJogo.Criar(null, m3u)); // núcleo de cartucho
        Assert.Null(DiscosJogo.Criar(new ControleFalso(1, _ordem), Path.Combine(_pasta, "Jogo.cue"))); // um disco só

        var discos = DiscosJogo.Criar(new ControleFalso(2, _ordem), m3u)!;
        Assert.Equal("""{"atual":0,"total":2,"nomes":["Jogo (Disc 1)","Jogo (Disc 2)"]}""", JsonSerializer.Serialize(discos.ParaContrato(), JsonPonte.Opcoes));

        // O núcleo carregou outra quantidade (linha que não abriu): os nomes vêm do rótulo do núcleo ou "Disco N".
        var outros = DiscosJogo.Criar(new ControleFalso(3, _ordem) { Rotulos = ["Primeiro", null, null] }, m3u)!;
        Assert.Equal(["Primeiro", "Disco 2", "Disco 3"], outros.Nomes);
    }

    [Fact]
    public async Task Slot_e_auto_guardam_o_disco_e_o_carregar_poe_o_disco_antes_do_unserialize()
    {
        var controle = new ControleFalso(2, _ordem);
        var slots = Slots(controle, out var fonte);
        Assert.True(DiscosDe(slots).Trocar(1));
        _ordem.Clear();

        Assert.Null(await slots.Salvar(NumeroSlot.De(2), substituir: false));
        Assert.Null(await slots.SalvarAuto());
        Assert.Equal(1, slots.Repositorio.Ler(NumeroSlot.De(2))!.Disco);
        Assert.Contains("\"disco\":1", File.ReadAllText(Path.Combine(_pasta, "auto.json")), StringComparison.Ordinal);

        // Sessão nova (Continuar): o núcleo abre no disco 1 e o auto põe o 2 antes do unserialize.
        var novo = new ControleFalso(2, _ordem);
        var continuar = Slots(novo, out fonte);
        Assert.Null(continuar.Carregar(NumeroSlot.Auto));
        Assert.Equal(["trocar 1", "unserialize"], _ordem);
        Assert.Equal(1, novo.Atual);

        // Save do mesmo disco: nada a trocar.
        _ordem.Clear();
        Assert.Null(continuar.Carregar(NumeroSlot.De(2)));
        Assert.Equal(["unserialize"], _ordem);
    }

    [Fact]
    public async Task Save_recusado_devolve_o_disco_e_disco_fora_da_lista_nao_toca_no_jogo()
    {
        var slots = Slots(new ControleFalso(3, _ordem), out var fonte);
        Assert.True(DiscosDe(slots).Trocar(2));
        Assert.Null(await slots.Salvar(NumeroSlot.De(1), substituir: false));

        var controle = new ControleFalso(3, _ordem);
        var outra = Slots(controle, out fonte);
        fonte.Aceita = false;
        _ordem.Clear();
        Assert.Equal(CodigoErro.SaveIncompativel, outra.Carregar(NumeroSlot.De(1))?.Codigo);
        Assert.Equal(["trocar 2", "unserialize", "trocar 0"], _ordem);
        Assert.Equal(0, controle.Atual);

        // O .m3u perdeu um disco: o save do disco 3 não abre, e nem a bandeja nem o estado mudam.
        var dois = new ControleFalso(2, _ordem);
        var menor = Slots(dois, out fonte);
        _ordem.Clear();
        var erro = menor.Carregar(NumeroSlot.De(1));
        Assert.Equal(CodigoErro.SaveIncompativel, erro?.Codigo);
        Assert.Equal("O slot 1 é do disco 3, que não está na lista deste jogo.", erro?.Message);
        Assert.Empty(_ordem);
    }

    [Fact]
    public async Task Jogo_de_um_disco_so_nao_grava_disco()
    {
        var slots = new SlotsJogo(Repositorio(), _gravador, new FonteOrdenada(_ordem));

        Assert.Null(await slots.Salvar(NumeroSlot.De(1), substituir: false));

        Assert.DoesNotContain("disco", File.ReadAllText(Path.Combine(_pasta, "slot-01.json")), StringComparison.Ordinal);
        Assert.Null(slots.Carregar(NumeroSlot.De(1)));
    }

    [Fact]
    public void Comando_disco_troca_e_retoma_sem_resposta_e_o_invalido_so_vai_para_o_log()
    {
        var enviadas = new ConcurrentQueue<MensagemRunner>();
        var controle = new ControleFalso(2, _ordem);
        var discos = DiscosJogo.Criar(controle, Path.Combine(_pasta, "Jogo.m3u"));
        var tratador = new TratadorComandos(enviadas.Enqueue, null, [1], 1, discos);

        Assert.Equal(AcaoLaco.Retomar, tratador.Tratar(new ShellDisco(1)));
        Assert.Equal(1, controle.Atual);
        Assert.Equal(AcaoLaco.Retomar, tratador.Tratar(new ShellDisco(1))); // o mesmo disco: não troca de novo
        Assert.Equal(AcaoLaco.Retomar, tratador.Tratar(new ShellDisco(5))); // fora da faixa: segue no 2
        Assert.Equal(["trocar 1"], _ordem);
        Assert.Equal(1, controle.Atual);
        controle.Recusa = true;
        Assert.Equal(AcaoLaco.Retomar, tratador.Tratar(new ShellDisco(0)));
        Assert.Equal(1, controle.Atual);

        // Jogo de um disco só: o comando não derruba nada.
        Assert.Equal(AcaoLaco.Retomar, new TratadorComandos(enviadas.Enqueue, null, [1], 1).Tratar(new ShellDisco(1)));
        Assert.Empty(enviadas);
    }

    private RepositorioSlots Repositorio() => new(_pasta, 10, new IdentidadeNucleo("Falso", "1", SistemaId.Ps1));

    private SlotsJogo Slots(ControleFalso controle, out FonteOrdenada fonte)
    {
        fonte = new FonteOrdenada(_ordem);
        return new SlotsJogo(Repositorio(), _gravador, fonte, null, DiscosJogo.Criar(controle, Path.Combine(_pasta, "Jogo.m3u")));
    }

    private static DiscosJogo DiscosDe(SlotsJogo slots) => slots.Discos!;

    public void Dispose()
    {
        _gravador.Dispose();
        Directory.Delete(_pasta, recursive: true);
    }

    /// <summary>Interface de discos falsa: anota as trocas na ordem comum com o unserialize.</summary>
    private sealed class ControleFalso(int total, List<string> ordem) : IControleDiscos
    {
        public string?[] Rotulos { get; init; } = [];

        public bool Recusa { get; set; }

        public int Total => total;

        public int Atual { get; private set; }

        public bool Trocar(int indice)
        {
            if (Recusa)
            {
                return false;
            }
            ordem.Add($"trocar {indice}");
            Atual = indice;
            return true;
        }

        public string? Rotulo(int indice) => indice < Rotulos.Length ? Rotulos[indice] : null;
    }

    private sealed class FonteOrdenada(List<string> ordem) : IFonteEstado
    {
        public bool Aceita { get; set; } = true;

        public byte[]? Serializar() => [1, 2, 3];

        public bool Desserializar(ReadOnlySpan<byte> estado)
        {
            ordem.Add("unserialize");
            return Aceita;
        }

        public Func<byte[]> CapturarPng() => () => [0x89, 0x50];
    }
}

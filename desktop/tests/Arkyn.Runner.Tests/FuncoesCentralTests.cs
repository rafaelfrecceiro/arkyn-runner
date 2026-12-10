// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Core.Rewind;
using Arkyn.Core.Slots;
using Arkyn.Runner.Hud;
using Arkyn.Runner.Laco;
using Arkyn.Runner.Saves;

namespace Arkyn.Runner.Tests;

/// <summary>
/// T-096: as funções novas da central no Runner, sem núcleo nem janela: saves rápidos (DU-19), capturas, pílulas de aviso
/// e o rewind que desfaz o carregar e o reiniciar (ADR-019).
/// </summary>
public sealed class FuncoesCentralTests : IDisposable
{
    private readonly string _pasta = Path.Combine(Path.GetTempPath(), "Arkyn", "testes-t096", Guid.NewGuid().ToString("N"));
    private readonly GravadorSaves _gravador = new();
    private readonly FonteEstadoFalsa _fonte = new();
    private readonly RelogioMutavel _relogio = new();
    private double _agora;

    private AvisosHud Avisos() => new(() => _agora);

    private SlotsJogo Slots(int quantidade = 10, long tempoS = 4320) =>
        new(new RepositorioSlots(_pasta, quantidade, new IdentidadeNucleo("Falso", "1.0", SistemaId.Gb), _relogio), _gravador, _fonte, () => tempoS);

    public void Dispose()
    {
        _gravador.Dispose();
        if (Directory.Exists(_pasta))
        {
            Directory.Delete(_pasta, recursive: true);
        }
    }

    [Fact]
    public async Task Sem_slot_gravado_o_atual_e_o_1_e_com_slots_comeca_no_gravado_por_ultimo()
    {
        Assert.Equal(1, new SavesRapidos(Slots(), Avisos()).Atual);

        var slots = Slots();
        Assert.Null(await slots.Salvar(NumeroSlot.De(5), substituir: false));
        _relogio.Avancar(TimeSpan.FromMinutes(1));
        Assert.Null(await slots.Salvar(NumeroSlot.De(2), substituir: false));
        _relogio.Avancar(TimeSpan.FromMinutes(1));
        Assert.Null(await slots.SalvarAuto()); // o auto nunca é o slot atual

        Assert.Equal(2, new SavesRapidos(Slots(), Avisos()).Atual);
    }

    [Fact]
    public async Task Salvar_substitui_o_ocupado_sem_perguntar_e_grava_o_tempoS()
    {
        var slots = Slots(tempoS: 4320);
        Assert.Null(await slots.Salvar(NumeroSlot.De(1), substituir: false));
        var avisos = Avisos();
        var rapidos = new SavesRapidos(slots, avisos);
        _fonte.Estado = [1, 2, 3];

        Assert.Null(await rapidos.Salvar());

        Assert.Equal(new Aviso("Salvo no slot 1", IconeAviso.Salvo, Miniatura: Path.Combine(_pasta, "slot-01.png")), avisos.Atual); // T-201
        Assert.True(File.Exists(avisos.Atual!.Value.Miniatura));
        Assert.Equal(4320, slots.Repositorio.Ler(NumeroSlot.De(1))!.TempoS);
        Assert.Contains("\"tempoS\"", File.ReadAllText(Path.Combine(_pasta, "slot-01.json")), StringComparison.Ordinal);
        Assert.Null(slots.Carregar(NumeroSlot.De(1)));
        Assert.Equal([1, 2, 3], _fonte.Desserializado);
    }

    [Fact]
    public void Carregar_vazio_so_mostra_a_pilula()
    {
        var avisos = Avisos();
        var rapidos = new SavesRapidos(Slots(), avisos);

        Assert.False(rapidos.Carregar());

        Assert.Equal(new Aviso("Slot 1 está vazio", IconeAviso.Alerta), avisos.Atual);
        Assert.Null(_fonte.Desserializado);
    }

    [Fact]
    public async Task Carregar_o_slot_atual_mostra_a_pilula_e_some_em_1_5_s()
    {
        var slots = Slots();
        Assert.Null(await slots.Salvar(NumeroSlot.De(1), substituir: false));
        var avisos = Avisos();

        Assert.True(new SavesRapidos(slots, avisos).Carregar());

        Assert.Equal(new Aviso("Slot 1 carregado", IconeAviso.Carregado, Miniatura: Path.Combine(_pasta, "slot-01.png")), avisos.Atual); // T-201
        _agora = 1.49;
        Assert.NotNull(avisos.Atual);
        _agora = 1.5;
        Assert.Null(avisos.Atual);
    }

    [Fact]
    public async Task Anterior_e_proximo_sao_circulares_e_mostram_o_estado_do_slot()
    {
        var slots = Slots(tempoS: 4320);
        Assert.Null(await slots.Salvar(NumeroSlot.De(10), substituir: false));
        var avisos = Avisos();
        var rapidos = new SavesRapidos(slots, avisos); // começa no 10

        rapidos.Proximo();
        Assert.Equal(1, rapidos.Atual);
        Assert.Equal(new Aviso("Slot 1 · vazio", IconeAviso.Slot), avisos.Atual);
        rapidos.Anterior();
        Assert.Equal(10, rapidos.Atual);
        Assert.Equal("Slot 10 · 1 h 12 min", avisos.Atual?.Texto);
        rapidos.Usou(NumeroSlot.De(4));
        Assert.Equal(4, rapidos.Atual);
        rapidos.Usou(NumeroSlot.Auto); // o auto não vira o atual
        Assert.Equal(4, rapidos.Atual);
    }

    [Fact]
    public async Task Slot_sem_tempoS_mostra_a_data_do_save_como_no_painel()
    {
        var slots = new SlotsJogo(new RepositorioSlots(_pasta, 10, new IdentidadeNucleo("Falso", "1.0", SistemaId.Gb), _relogio), _gravador, _fonte);
        Assert.Null(await slots.Salvar(NumeroSlot.De(1), substituir: false)); // 07/12, 20:00, sem tempoS
        _relogio.Avancar(TimeSpan.FromDays(2));
        var avisos = Avisos();
        var rapidos = new SavesRapidos(slots, avisos, _relogio);

        rapidos.Proximo();
        rapidos.Anterior();

        Assert.Equal(new Aviso("Slot 1 · 07/12, 20:00", IconeAviso.Slot), avisos.Atual);
    }

    [Theory]
    [InlineData("2026-12-07T22:31:00Z", "hoje, 22:31")]
    [InlineData("2026-12-06T23:12:00Z", "ontem, 23:12")]
    [InlineData("2026-12-05T22:31:00Z", "05/12, 22:31")]
    [InlineData("2025-12-05T08:05:00Z", "05/12/2025, 08:05")]
    public void Data_do_slot_no_formato_do_painel(string criadoEm, string texto) =>
        Assert.Equal(texto, SavesRapidos.Quando(DateTimeOffset.Parse(criadoEm, System.Globalization.CultureInfo.InvariantCulture),
            new DateTimeOffset(2026, 12, 7, 23, 0, 0, TimeSpan.Zero), TimeZoneInfo.Utc));

    [Fact]
    public void Data_do_slot_sai_no_fuso_local()
    {
        var brasilia = TimeZoneInfo.CreateCustomTimeZone("BRT", TimeSpan.FromHours(-3), "BRT", "BRT");

        // 01:30 UTC do dia 7 ainda é 22:30 do dia 6 em Brasília.
        Assert.Equal("ontem, 22:30", SavesRapidos.Quando(new(2026, 12, 7, 1, 30, 0, TimeSpan.Zero), new(2026, 12, 7, 23, 0, 0, TimeSpan.Zero), brasilia));
    }

    [Fact]
    public void Falha_fica_3_s_e_o_resto_1_5_s()
    {
        var avisos = Avisos();

        avisos.Mostrar("Não deu para salvar no slot 3", IconeAviso.Falha);
        _agora = 2.99;
        Assert.NotNull(avisos.Atual);
        _agora = 3;
        Assert.Null(avisos.Atual);

        avisos.Mostrar("Slot 4 está vazio", IconeAviso.Alerta);
        _agora = 4.49;
        Assert.NotNull(avisos.Atual);
        _agora = 4.5;
        Assert.Null(avisos.Atual);
    }

    [Fact]
    public async Task Falhas_em_erro_avisos_em_alerta_e_o_resto_branco()
    {
        var avisos = Avisos();
        await new Capturas(null, "Tetris", _gravador, avisos).Capturar(_fonte);
        Assert.Equal(IconeAviso.Falha, avisos.Atual?.Icone);
        new SavesRapidos(null, avisos).Proximo();
        Assert.Equal(IconeAviso.Alerta, avisos.Atual?.Icone);

        Assert.Equal(new SkiaSharp.SKColor(0xFF, 0x6B, 0x7A), PilulaSkia.CorIcone(IconeAviso.Falha));
        Assert.Equal(new SkiaSharp.SKColor(0xFF, 0xC8, 0x57), PilulaSkia.CorIcone(IconeAviso.Alerta));
        Assert.All([IconeAviso.Salvo, IconeAviso.Carregado, IconeAviso.Slot, IconeAviso.Captura, IconeAviso.Reiniciado], i => Assert.Null(PilulaSkia.CorIcone(i)));
        Assert.Equal(13, VitrineAvisos.Todos.Select(a => a.Texto).Distinct().Count());
    }

    [Theory]
    [InlineData(0L, "0 min")]
    [InlineData(720L, "12 min")]
    [InlineData(4320L, "1 h 12 min")]
    [InlineData(36000L, "10 h 0 min")]
    public void Tempo_do_slot(long segundos, string texto) => Assert.Equal(texto, SavesRapidos.Tempo(segundos));

    [Fact]
    public async Task Sem_slots_no_sistema_as_quatro_mostram_indisponivel()
    {
        foreach (var slots in new[] { Slots(quantidade: 0), null })
        {
            var avisos = Avisos();
            var rapidos = new SavesRapidos(slots, avisos);
            Assert.Null(await rapidos.Salvar());
            Assert.Equal(SavesRapidos.Indisponivel, avisos.Atual?.Texto);
            _agora += 10;
            rapidos.Proximo();
            Assert.Equal(SavesRapidos.Indisponivel, avisos.Atual?.Texto);
            Assert.False(rapidos.Carregar());
            rapidos.Anterior();
            Assert.Equal(1, rapidos.Atual);
        }
        Assert.False(Directory.Exists(_pasta));
    }

    [Fact]
    public void Nome_da_captura_limpa_os_proibidos_e_corta_em_80()
    {
        var quando = new DateTime(2026, 12, 7, 21, 5, 9);

        Assert.Equal("Pokémon  Red 2026-12-07 21-05-09", Capturas.NomeBase("Pokémon: Red", quando));
        Assert.Equal("Captura 2026-12-07 21-05-09", Capturas.NomeBase("???", quando));
        Assert.Equal("Fim 2026-12-07 21-05-09", Capturas.NomeBase("Fim...", quando));
        var longo = Capturas.NomeBase(new string('a', 120), quando);
        Assert.Equal(new string('a', 80) + " 2026-12-07 21-05-09", longo);
    }

    [Fact]
    public async Task Captura_grava_o_png_e_o_segundo_no_mesmo_segundo_ganha_sufixo()
    {
        var avisos = Avisos();
        var pastaCapturas = Path.Combine(_pasta, "capturas", "gb");
        var capturas = new Capturas(pastaCapturas, "Tetris", _gravador, avisos, () => new DateTime(2026, 12, 7, 21, 5, 9));

        var primeira = await capturas.Capturar(_fonte);
        var segunda = await capturas.Capturar(_fonte);

        Assert.Equal(Path.Combine(pastaCapturas, "Tetris 2026-12-07 21-05-09.png"), primeira);
        Assert.Equal(Path.Combine(pastaCapturas, "Tetris 2026-12-07 21-05-09 (2).png"), segunda);
        Assert.Equal([0x89, 0x50, 0x4E, 0x47], File.ReadAllBytes(segunda!));
        Assert.Empty(Directory.GetFiles(pastaCapturas, "*.tmp"));
        Assert.Equal(new Aviso(Capturas.TextoSalva, IconeAviso.Captura), avisos.Atual);
    }

    [Fact]
    public async Task Captura_sem_pasta_mostra_que_nao_deu()
    {
        var avisos = Avisos();

        Assert.Null(await new Capturas(null, "Tetris", _gravador, avisos).Capturar(_fonte));
        Assert.Equal(new Aviso(Capturas.TextoFalhou, IconeAviso.Falha), avisos.Atual);
    }

    [Fact]
    public void Aviso_tem_a_vez_sobre_os_indicadores_e_a_foto_tem_nome_proprio()
    {
        var e = EstadoHud.Calcular(voltando: true, segundosNoAnel: 10, segundosAlvo: 30, alturaSaida: 1080,
            aviso: new Aviso("Salvo no slot 3", IconeAviso.Salvo));

        Assert.Equal(Indicador.Aviso, e.Indicador);
        Assert.Equal("Salvo no slot 3", e.Texto);
        Assert.Equal(IconeAviso.Salvo, e.Icone);
        Assert.Equal("salvo-no-slot-3", FotoHud.Slug("Salvo no slot 3"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Voltar_no_tempo_depois_de_carregar_ou_reiniciar_volta_ao_quadro_de_antes(bool reiniciar)
    {
        var n = new NucleoRewindFalso();
        var r = new RewindNoLaco(n.TamanhoEstado, 1, 60, PoliticaRewind.TetoPadraoBytes, 30, 60);
        for (var i = 0; i < 10 * 60; i++)
        {
            n.Jogar(r);
        }
        Assert.Equal(600, n.Quadro);

        // Carregar um slot antigo (quadro 100) ou o retro_reset (quadro 0): o anel não é zerado.
        var estado = new byte[n.TamanhoEstado];
        var outro = new NucleoRewindFalso();
        for (var i = 0; i < (reiniciar ? 0 : 100); i++)
        {
            outro.RodarMudo();
        }
        outro.SerializarEm(estado);
        n.Desserializar(estado);
        for (var i = 0; i < 60; i++)
        {
            n.Jogar(r);
        }

        r.Comecar(20);
        for (var i = 0; i < 2 * 60; i++) // 1 s de depois do carregar e mais 1 s de antes
        {
            r.Voltar(n);
        }
        r.Terminar(22);

        Assert.InRange(n.Quadro, 600 - 60 - 2, 600 - 60 + 2);
    }

    private sealed class RelogioMutavel : TimeProvider
    {
        private DateTimeOffset _agora = new(2026, 12, 7, 20, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _agora;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

        public void Avancar(TimeSpan quanto) => _agora += quanto;
    }
}

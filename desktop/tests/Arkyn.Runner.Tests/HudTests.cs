// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.InteropServices;
using Arkyn.Runner.Hud;
using Arkyn.Runner.Libretro;
using Arkyn.Runner.Painel;

namespace Arkyn.Runner.Tests;

/// <summary>
/// T-033: o estado da pílula, o "redesenho só quando o valor muda" e o desenho com SkiaSharp (fonte, cores e medidas
/// do protótipo). As imagens vão para <c>%TEMP%\Arkyn\testes-t033\</c> para a conferência visual.
/// </summary>
public sealed class HudTests
{
    private static readonly string PastaImagens = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Arkyn", "testes-t033")).FullName;

    [Fact]
    public void Voltando_mostra_o_que_resta_arredondado_para_cima_e_a_barra_em_pixels()
    {
        var e = EstadoHud.Calcular(voltando: true, segundosNoAnel: 17.2, segundosAlvo: 30, alturaSaida: 1080);

        Assert.Equal(Indicador.Voltando, e.Indicador);
        Assert.Equal(18, e.Segundos);
        Assert.Equal(149, e.BarraPx); // 17,2 ÷ 30 × 260 = 149,07
    }

    [Theory]
    [InlineData(30.0, 30, 260)]
    [InlineData(0.0, 0, 0)]
    [InlineData(45.0, 30, 260)] // nunca passa da barra cheia
    [InlineData(17.0000001, 17, 147)]
    public void Voltando_nos_extremos(double noAnel, int segundos, int barra)
    {
        var e = EstadoHud.Calcular(true, noAnel, 30, 1080);

        Assert.Equal(segundos, e.Segundos);
        Assert.Equal(barra, e.BarraPx);
    }

    [Fact]
    public void A_barra_acompanha_a_resolucao_da_tela()
    {
        Assert.Equal(173, EstadoHud.Calcular(true, 30, 30, 720).BarraPx); // 260 × 720/1080
        Assert.Equal(520, EstadoHud.Calcular(true, 30, 30, 2160).BarraPx);
    }

    [Fact]
    public void Rewind_tem_precedencia_e_sem_nada_segurado_nao_ha_pilula()
    {
        Assert.Equal(Indicador.Voltando, EstadoHud.Calcular(true, 10, 30, 1080).Indicador);
        Assert.Equal(EstadoHud.Nenhum, EstadoHud.Calcular(false, 10, 30, 1080));
        Assert.Equal(EstadoHud.Nenhum, EstadoHud.Calcular(true, 10, 30, 0));
    }

    /// <summary>
    /// Aceite "redesenho só quando o valor muda": 10 s de rewind a 60 Hz (600 quadros) redesenham ~1 vez por pixel da
    /// barra (87 px em 10 s), não a cada quadro; nada segurado, nenhuma (v20, T-162: o acelerar saiu da pílula, tem o chip).
    /// </summary>
    [Fact]
    public void Redesenha_so_quando_o_estado_muda()
    {
        var c = new ControleRedesenho();
        for (var q = 0; q < 300; q++)
        {
            Assert.False(c.Mudou(EstadoHud.Calcular(false, 30, 30, 1080))); // jogando, sem pílula
        }
        Assert.Equal(0, c.Redesenhos);

        for (var q = 0; q < 600; q++)
        {
            c.Mudou(EstadoHud.Calcular(true, 30 - (q / 60.0), 30, 1080)); // o anel esvazia a 1 s/s
        }
        Assert.True(c.Redesenhos is >= 85 and <= 100, $"redesenhos: {c.Redesenhos}"); // ~87 pixels de barra + as viradas de segundo que não coincidem

        var antes = c.Redesenhos;
        c.Mudou(EstadoHud.Nenhum); // soltou o M1
        for (var q = 0; q < 300; q++)
        {
            c.Mudou(EstadoHud.Calcular(false, 20, 30, 1080));
        }
        Assert.Equal(antes, c.Redesenhos);
    }

    [Fact]
    public void Pilula_usa_Sora_600_embutida()
    {
        using var p = new PilulaSkia();

        Assert.Equal(600, p.Peso);
    }

    [Fact]
    public void Pilula_Voltando_tem_as_medidas_do_prototipo_e_nao_muda_de_largura_ao_contar()
    {
        using var p = new PilulaSkia();

        var a = p.Desenhar(new EstadoHud(Indicador.Voltando, 30, 260, 1080));
        var largura30 = a.PilulaLargura;
        Assert.Equal(84, a.PilulaAltura);
        var b = p.Desenhar(new EstadoHud(Indicador.Voltando, 7, 61, 1080));

        Assert.Equal(largura30, b.PilulaLargura);
        Assert.InRange(b.PilulaLargura, 600, 900);
        Assert.Equal((960 - (b.PilulaLargura / 2.0), 56.0), (b.Posicao(1920, 1).X + b.PilulaX, b.Posicao(1920, 1).Y + b.PilulaY), new ToleranciaPar(1));
    }

    [Fact]
    public void Pilula_Voltando_vidro_barra_aurora_e_texto_claro()
    {
        using var p = new PilulaSkia();
        var img = p.Desenhar(new EstadoHud(Indicador.Voltando, 18, 156, 1080));
        var px = Pixels(img);
        Gravar(img, "voltando-1080.png");

        // Vidro: #0E1422 a 0xB8, pré-multiplicado (perto do padding esquerdo, fora do ícone).
        var vidro = Ler(px, img, img.PilulaX + 20, img.PilulaY + 42);
        Perto(0xB8, vidro.A, 2);
        Perto(0x0E * 0xB8 / 255, vidro.R, 2);
        Perto(0x22 * 0xB8 / 255, vidro.B, 2);

        // Barra: procura o primeiro pixel aurora na linha do meio; o começo é aurora-1 e o fim (156 px depois), aurora-2.
        var y = img.PilulaY + 42;
        bool Aurora(int x) => Ler(px, img, x, y) is var c && c.R < 200 && c.G > 120 && c.B > 200 && c.A > 240;
        var x0 = Enumerable.Range(img.PilulaX, img.PilulaLargura).First(x => Enumerable.Range(x, 20).All(Aurora)); // 20 px seguidos: a barra, não a borda de uma letra
        var inicio = Ler(px, img, x0 + 3, y);
        var fim = Ler(px, img, x0 + 152, y);
        Assert.True(inicio.G > fim.G && fim.R > inicio.R, $"gradiente aurora: início {inicio}, fim {fim}");
        Perto(0x7F, inicio.R, 20);
        Perto(0xA9, fim.R, 20);
        // Depois do preenchimento, o trilho de vidro (#FFFFFF14 sobre o vidro forte): escuro.
        Assert.True(Ler(px, img, x0 + 200, y).G < 80);

        // Texto: algum pixel quase branco no "Rebobinando".
        Assert.Contains(Enumerable.Range(img.PilulaX + 80, 200), x => Enumerable.Range(img.PilulaY + 30, 24).Any(yy => Ler(px, img, x, yy).G > 230));

        // Sombra só por fora: abaixo da pílula há alfa; dentro, o vidro não escurece além de 0xB8.
        Assert.True(Ler(px, img, img.PilulaX + (img.PilulaLargura / 2), img.PilulaY + img.PilulaAltura + 30).A > 20);
    }

    // ---- T-162: o chip do acelerar (V1 da T-161) ----

    [Fact]
    public void Chip_do_acelerar_tem_as_medidas_da_especificacao()
    {
        using var chip = new IndicadorAcelerarSkia();
        var img = chip.Desenhar(2, 1080);
        Gravar(img, "chip-2x-1080.png");

        Assert.Equal(48, img.PilulaAltura);
        Perto(88.5, img.PilulaLargura, 1); // medidas.json, a menos do arredondamento para o pixel
        foreach (var v in new[] { 3, 4, 6, 8 })
        {
            Assert.Equal(img.PilulaLargura, chip.Largura(v, 1080)); // algarismos tabulares: de 2× a 9× não muda de largura
        }
        Perto(104.7, chip.Largura(12, 1080), 1);
        Assert.Equal((44f, 56f), IndicadorAcelerarSkia.Posicao(1080)); // alto à esquerda, no topo da cola e dos avisos
        Assert.Equal((29f, 37f), IndicadorAcelerarSkia.Posicao(720));
        Assert.Equal("2×", IndicadorAcelerarSkia.Texto(2));
    }

    [Fact]
    public void Chip_tem_icone_em_aurora_numero_branco_e_sombra_so_por_fora()
    {
        using var chip = new IndicadorAcelerarSkia();
        var img = chip.Desenhar(12, 1080);
        var px = Pixels(img);
        Gravar(img, "chip-12x-1080.png");

        var aurora = 0;
        for (var x = img.PilulaX + 12; x < img.PilulaX + 34; x++)
        {
            for (var y = img.PilulaY + 13; y < img.PilulaY + 35; y++)
            {
                var c = Ler(px, img, x, y);
                if (c.A > 240 && c.B > 200 && c.R < 200)
                {
                    aurora++; // ▶▶ de ciano a violeta, nunca branco
                }
            }
        }
        Assert.True(aurora > 60, $"pixels aurora no ícone: {aurora}");
        Assert.Contains(Enumerable.Range(img.PilulaX + 44, 50), x => Enumerable.Range(img.PilulaY + 12, 24).Any(y => Ler(px, img, x, y) is { R: > 230, G: > 230, B: > 230 }));
        Assert.True(Ler(px, img, img.PilulaX + (img.PilulaLargura / 2), img.PilulaY + img.PilulaAltura + 12).A > 10); // sombra embaixo
        Assert.InRange(Ler(px, img, img.PilulaX + 40, img.PilulaY + 4).A, 0xB0, 0xFF); // vidro forte (#0E1422B8 + filete)
    }

    [Fact]
    public void Chip_escala_com_a_tela()
    {
        using var chip = new IndicadorAcelerarSkia();
        var w1080 = chip.Largura(4, 1080);
        var img = chip.Desenhar(4, 720);

        Assert.Equal(32, img.PilulaAltura);
        Perto(w1080 * 2 / 3.0, img.PilulaLargura, 2);
        Gravar(img, "chip-4x-720.png");
    }

    private static readonly Arkyn.Core.Contrato.Ponte.Entrada[] ComboControle =
        [Arkyn.Core.Contrato.Ponte.Entrada.DeBotao(Arkyn.Core.Contrato.Ponte.BotaoPad.Back, "View"), Arkyn.Core.Contrato.Ponte.Entrada.DeBotao(Arkyn.Core.Contrato.Ponte.BotaoPad.LeftTrigger, "LT")];

    /// <summary>
    /// T-134: o "Slot N carregado" com desfazer fica 8 s e leva o combo; o rebobinar passa na frente dele (é quem
    /// desfaz) e o "pode soltar" passa na frente da barra; a marca entra em px da barra. Um aviso comum continua na frente.
    /// </summary>
    [Fact]
    public void Desfazer_cede_ao_rebobinar_e_a_marca_vai_em_pixels()
    {
        var desfazer = new Aviso("Slot 3 carregado", IconeAviso.Carregado, Desfazer: true);
        var e = EstadoHud.Calcular(false, 0, 30, 1080, desfazer, ComboControle);
        Assert.Equal(Indicador.Aviso, e.Indicador);
        Assert.Same(ComboControle, e.Combo);
        Assert.Equal(8, AvisosHud.Duracao(desfazer));
        Assert.Equal(AvisosHud.DuracaoS, AvisosHud.Duracao(desfazer with { Desfazer = false }));

        var voltando = EstadoHud.Calcular(true, 28, 30, 1080, desfazer, ComboControle, segundosAteMarca: 26);
        Assert.Equal(Indicador.Voltando, voltando.Indicador);
        Assert.Equal(225, voltando.MarcaPx); // 26 ÷ 30 × 260 = 225,3
        Assert.Equal(-1, EstadoHud.Calcular(true, 28, 30, 1080).MarcaPx);
        Assert.Equal(Indicador.PodeSoltar, EstadoHud.Calcular(true, 25, 30, 1080, podeSoltar: true).Indicador);
        Assert.Equal(Indicador.Aviso, EstadoHud.Calcular(true, 25, 30, 1080, new Aviso("Salvo no slot 3", IconeAviso.Salvo)).Indicador);

        var relogio = 0.0;
        var avisos = new AvisosHud(() => relogio);
        avisos.Mostrar("Slot 3 carregado", IconeAviso.Carregado, desfazer: true);
        relogio = 7.9;
        Assert.Equal(desfazer, avisos.Atual);
        avisos.DispensarDesfazer(); // começou a rebobinar
        Assert.Null(avisos.Atual);
    }

    [Fact]
    public void Pilula_do_desfazer_tem_o_divisor_e_o_combo_e_o_pode_soltar_o_visto_em_sucesso()
    {
        using var p = new PilulaSkia();
        var so = p.Desenhar(new EstadoHud(Indicador.Aviso, 0, 0, 1080, "Slot 3 carregado", IconeAviso.Carregado)).PilulaLargura;
        var controle = p.Desenhar(new EstadoHud(Indicador.Aviso, 0, 0, 1080, "Slot 3 carregado", IconeAviso.Carregado, ComboControle));
        Gravar(controle, "desfazer-controle-1080.png");
        Assert.Equal(84, controle.PilulaAltura);
        Assert.InRange(controle.PilulaLargura - so, 420, 560); // divisor + "Segure" + View + LT + "para desfazer"

        var tecla = p.Desenhar(new EstadoHud(Indicador.Aviso, 0, 0, 1080, "Slot 3 carregado", IconeAviso.Carregado,
            [Arkyn.Core.Contrato.Ponte.Entrada.DeTecla("Backspace")]));
        Gravar(tecla, "desfazer-teclado-1080.png");

        var solta = p.Desenhar(new EstadoHud(Indicador.PodeSoltar, 0, 0, 1080));
        var px = Pixels(solta);
        Gravar(solta, "pode-soltar-1080.png");
        var y = solta.PilulaY + 42;
        var verde = Enumerable.Range(solta.PilulaX + 34, 30).Select(x => Ler(px, solta, x, y)).Count(c => c.G > 150 && c.R < 120 && c.A > 200);
        Assert.True(verde > 0, "o visto não saiu em sucesso");

        var marca = p.Desenhar(new EstadoHud(Indicador.Voltando, 28, 243, 1080, MarcaPx: 225));
        Gravar(marca, "voltando-marca-1080.png");
    }

    private readonly record struct Cor(byte B, byte G, byte R, byte A)
    {
        public override string ToString() => $"#{R:X2}{G:X2}{B:X2}/{A:X2}";
    }

    private sealed class ToleranciaPar(double t) : IEqualityComparer<(double, double)>
    {
        public bool Equals((double, double) a, (double, double) b) => Math.Abs(a.Item1 - b.Item1) <= t && Math.Abs(a.Item2 - b.Item2) <= t;
        public int GetHashCode((double, double) obj) => 0;
    }

    private static void Perto(double esperado, double real, double tolerancia) =>
        Assert.True(Math.Abs(esperado - real) <= tolerancia, $"esperado {esperado} ± {tolerancia}, veio {real}");

    private static byte[] Pixels(ImagemPilula img)
    {
        var dados = new byte[img.Passo * img.Altura];
        Marshal.Copy(img.Pixels, dados, 0, dados.Length);
        return dados;
    }

    private static Cor Ler(byte[] px, ImagemPilula img, int x, int y)
    {
        var o = (y * img.Passo) + (x * 4);
        return new Cor(px[o], px[o + 1], px[o + 2], px[o + 3]);
    }

    /// <summary>Grava a pílula sobre um fundo cinza médio (para ver vidro, filete e sombra).</summary>
    private static void Gravar(ImagemPilula img, string nome)
    {
        var px = Pixels(img);
        var saida = new byte[img.Largura * img.Altura * 4];
        for (var y = 0; y < img.Altura; y++)
        {
            for (var x = 0; x < img.Largura; x++)
            {
                var o = (y * img.Passo) + (x * 4);
                var a = px[o + 3];
                var d = ((y * img.Largura) + x) * 4;
                for (var c = 0; c < 3; c++)
                {
                    saida[d + c] = (byte)(px[o + c] + (0x5A * (255 - a) / 255)); // pré-multiplicado sobre #5A5A5A
                }
            }
        }
        QuadroPng.Gravar(Path.Combine(PastaImagens, nome), saida, img.Largura, img.Altura, FormatoPixel.Xrgb8888);
    }
}

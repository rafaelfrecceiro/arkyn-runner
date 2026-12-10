// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.InteropServices;
using Arkyn.Core.Contrato.Pipe;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Runner.Hud;
using SkiaSharp;

namespace Arkyn.Runner.Tests;

/// <summary>
/// T-201 (cola-hud v1.2 §7): o movimento das pílulas em lógica pura (entrada, saída, troca, pulso, reduzidas e o painel
/// abrindo), a identidade que decide entre "a mesma pílula" e "uma nova", e a miniatura do slot e o ícone à parte no
/// desenho do SkiaSharp.
/// </summary>
public sealed class MovimentoHudTests
{
    private const double Ms = 0.001;

    [Fact]
    public void Entrada_desce_16_px_com_fade_em_180_ms_pela_ease_suave()
    {
        var m = new MovimentoPilula();

        Assert.Equal(MudancaPilula.Entrou, m.Observar(7, pulsa: false, 10));

        Assert.Equal(new QuadroPilula(true, 0, -16, 1), m.Quadro(10).Atual);
        var meio = m.Quadro(10 + (90 * Ms)).Atual;
        Assert.Equal(Curva.Suave(0.5), meio.Opacidade, 6);
        Assert.Equal(-16 * (1 - Curva.Suave(0.5)), meio.Y, 6);
        Assert.InRange(meio.Opacidade, 0.8, 0.95); // a ease-suave corre no começo
        Assert.Equal(QuadroPilula.Parada, m.Quadro(10 + (180 * Ms)).Atual);
        Assert.False(m.Quadro(10 + (180 * Ms)).Anterior.Visivel);
        Assert.False(m.EmMovimento(11));
    }

    [Fact]
    public void Mesma_pilula_com_outro_conteudo_nao_anima_de_novo()
    {
        var m = new MovimentoPilula();
        m.Observar(1, false, 0); // Rebobinando

        Assert.Equal(MudancaPilula.Nenhuma, m.Observar(1, false, 5));
        Assert.Equal(QuadroPilula.Parada, m.Quadro(5).Atual);
    }

    [Fact]
    public void Saida_sobe_8_px_com_fade_em_140_ms_acelerando()
    {
        var m = new MovimentoPilula();
        m.Observar(7, false, 0);

        Assert.Equal(MudancaPilula.Saiu, m.Observar(0, false, 2));

        var q = m.Quadro(2);
        Assert.False(q.Atual.Visivel);
        Assert.Equal(new QuadroPilula(true, 1, 0, 1), q.Anterior);
        var meio = m.Quadro(2 + (70 * Ms)).Anterior;
        Assert.Equal(1 - Curva.Acelera(0.5), meio.Opacidade, 6);
        Assert.Equal(-8 * Curva.Acelera(0.5), meio.Y, 6);
        Assert.True(meio.Opacidade > 0.6, "a saída acelera: no meio ainda está quase inteira");
        Assert.False(m.Quadro(2 + (140 * Ms)).Anterior.Visivel);
        Assert.Equal(MudancaPilula.Nenhuma, m.Observar(0, false, 3));
    }

    [Fact]
    public void Troca_corta_a_velha_por_opacidade_em_100_ms_e_a_nova_entra_60_ms_depois()
    {
        var m = new MovimentoPilula();
        m.Observar(7, false, 0);

        Assert.Equal(MudancaPilula.Trocou, m.Observar(11, false, 1));

        var q = m.Quadro(1 + (50 * Ms));
        Assert.Equal(0, q.Anterior.Y); // só opacidade
        Assert.InRange(q.Anterior.Opacidade, 0.3, 0.99);
        Assert.Equal(0, q.Atual.Opacidade); // a nova ainda espera
        Assert.Equal(-16, q.Atual.Y);
        Assert.Equal(-50, m.DesdeEntradaMs(1 + (10 * Ms))!.Value, 6);
        Assert.False(m.Quadro(1 + (100 * Ms)).Anterior.Visivel);
        Assert.Equal(QuadroPilula.Parada, m.Quadro(1 + (240 * Ms)).Atual);
    }

    [Fact]
    public void Troca_no_meio_da_saida_corta_a_que_saia_de_onde_ela_estava()
    {
        var m = new MovimentoPilula();
        m.Observar(7, false, 0);
        m.Observar(0, false, 1);
        var saindo = m.Quadro(1 + (70 * Ms)).Anterior;

        Assert.Equal(MudancaPilula.Entrou, m.Observar(11, false, 1 + (70 * Ms)));

        var q = m.Quadro(1 + (70 * Ms));
        Assert.Equal(saindo.Opacidade, q.Anterior.Opacidade, 6);
        Assert.Equal(saindo.Y, q.Anterior.Y, 6);
        Assert.Equal(0, q.Atual.Opacidade);
    }

    [Fact]
    public void Falha_pulsa_uma_vez_ate_1_18_ao_fim_da_entrada()
    {
        var m = new MovimentoPilula();
        m.Observar(7, pulsa: true, 0);

        Assert.Equal(1, m.Quadro(179 * Ms).Atual.EscalaIcone);
        var pico = m.Quadro(300 * Ms).Atual.EscalaIcone;
        Assert.Equal(1.18, pico, 3);
        var maior = Enumerable.Range(180, 320).Max(ms => m.Quadro(ms * Ms).Atual.EscalaIcone);
        Assert.InRange(maior, 1.18, 1.22); // a ease-mola passa um pouco do pico e assenta
        Assert.Equal(1, m.Quadro(500 * Ms).Atual.EscalaIcone);
        Assert.True(m.EmMovimento(400 * Ms));
        Assert.False(m.EmMovimento(510 * Ms));
    }

    [Fact]
    public void Reduzidas_so_esmaecem_e_nao_pulsam()
    {
        var m = new MovimentoPilula { Reduzidas = true };
        m.Observar(7, pulsa: true, 0);

        Assert.All(Enumerable.Range(0, 600), ms => Assert.Equal(0, m.Quadro(ms * Ms).Atual.Y));
        Assert.All(Enumerable.Range(0, 600), ms => Assert.Equal(1, m.Quadro(ms * Ms).Atual.EscalaIcone));
        Assert.Equal(Curva.Suave(0.5), m.Quadro(90 * Ms).Atual.Opacidade, 6);
        m.Observar(0, false, 1);
        Assert.Equal(0, m.Quadro(1 + (70 * Ms)).Anterior.Y);
        Assert.InRange(m.Quadro(1 + (70 * Ms)).Anterior.Opacidade, 0.1, 0.99);
    }

    [Theory]
    [InlineData(Animacoes.Reduzidas, 250, true)]
    [InlineData(Animacoes.Reduzidas, null, true)]
    [InlineData(Animacoes.Completas, 200, false)]
    [InlineData(null, 200, false)]
    public void Pedido_determina_o_movimento_da_pilula_sem_depender_da_fusao(Animacoes? animacoes, int? fusaoMs, bool reduzidas)
    {
        var pedido = new PedidoJogo(null!, null!, null!, false, null!, null!, 100, null!, null!,
            Abertura: fusaoMs is { } ms ? new AberturaPedido(ms) : null, Animacoes: animacoes);
        var movimento = new MovimentoPilula { Reduzidas = Program.ReduzirAnimacoes(pedido, Argumentos.Ler([])) };

        movimento.Observar(7, pulsa: true, 0);

        Assert.Equal(reduzidas ? 0 : -16, movimento.Quadro(0).Atual.Y);
        Assert.InRange(movimento.Quadro(90 * Ms).Atual.Opacidade, 0.8, 0.95);
    }

    [Fact]
    public void Painel_abrindo_some_com_tudo_na_hora_e_a_pilula_entra_de_novo_depois()
    {
        var m = new MovimentoPilula();
        m.Observar(7, false, 0);
        m.Observar(11, false, 1);

        m.Esconder();

        Assert.Equal(new QuadroMovimento(QuadroPilula.Escondida, QuadroPilula.Escondida), m.Quadro(1.01));
        Assert.Equal(MudancaPilula.Entrou, m.Observar(11, false, 2));
    }

    [Fact]
    public void Chave_separa_indicadores_e_cada_aviso_novo_mesmo_com_o_mesmo_texto()
    {
        var voltando = new EstadoHud(Indicador.Voltando, 20, 100, 1080);
        var aviso = EstadoHud.Calcular(false, 0, 30, 1080, new Aviso("Salvo no slot 3", IconeAviso.Salvo));

        Assert.Equal(0, HudJogo.Chave(EstadoHud.Nenhum, 5));
        Assert.Equal(HudJogo.Chave(voltando, 1), HudJogo.Chave(voltando with { Segundos = 3, BarraPx = 20 }, 9));
        Assert.NotEqual(HudJogo.Chave(voltando, 1), HudJogo.Chave(new EstadoHud(Indicador.PodeSoltar, 0, 0, 1080), 1));
        Assert.NotEqual(HudJogo.Chave(aviso, 1), HudJogo.Chave(aviso, 2));
        Assert.NotEqual(HudJogo.Chave(voltando, 0), HudJogo.Chave(aviso, 0));
        Assert.True(HudJogo.Pulsa(aviso with { Icone = IconeAviso.Falha }));
        Assert.True(HudJogo.Pulsa(aviso with { Icone = IconeAviso.Alerta }));
        Assert.False(HudJogo.Pulsa(aviso));
        Assert.False(HudJogo.Pulsa(voltando));
    }

    [Fact]
    public void Salvar_com_miniatura_poe_o_quadro_60x44_no_lugar_do_icone()
    {
        var png = Path.Combine(Path.GetTempPath(), "Arkyn", $"t201-{Guid.NewGuid():N}.png");
        Directory.CreateDirectory(Path.GetDirectoryName(png)!);
        using (var b = new SKBitmap(256, 224))
        {
            b.Erase(new SKColor(0xE0, 0x20, 0x20));
            using var dados = b.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(png, dados.ToArray());
        }
        try
        {
            using var p = new PilulaSkia();
            var semMiniatura = p.Desenhar(new EstadoHud(Indicador.Aviso, 0, 0, 1080, "Salvo no slot 3", IconeAviso.Salvo));
            Assert.False(p.ComMiniatura);
            var larguraIcone = semMiniatura.PilulaLargura;

            var img = p.Desenhar(new EstadoHud(Indicador.Aviso, 0, 0, 1080, "Salvo no slot 3", IconeAviso.Salvo, Miniatura: png));

            Assert.True(p.ComMiniatura);
            Assert.InRange(img.PilulaLargura, larguraIcone + 15, larguraIcone + 17); // + (60 − 30) da miniatura − (34 − 20) do respiro
            Assert.Equal(84, img.PilulaAltura);
            var px = Pixels(img);
            var centro = Ler(px, img, img.PilulaX + 20 + 30, img.PilulaY + 42);
            Assert.True(centro.R > 0xC0 && centro.G < 0x40, $"o miolo da miniatura é o quadro: {centro}");
            var fora = Ler(px, img, img.PilulaX + 20 + 30, img.PilulaY + 42 - 24); // 2 px acima da miniatura (44 de altura)
            Assert.True(fora.R < 0x60, $"acima da miniatura é o vidro: {fora}");
            Gravar(img, "t201-salvo-com-miniatura.png");

            var semArquivo = p.Desenhar(new EstadoHud(Indicador.Aviso, 0, 0, 1080, "Salvo no slot 3", IconeAviso.Salvo, Miniatura: png + ".nao"));
            Assert.False(p.ComMiniatura);
            Assert.Equal(larguraIcone, semArquivo.PilulaLargura);
        }
        finally
        {
            File.Delete(png);
        }
    }

    [Theory]
    [InlineData(256, 224, 0.15)] // mais larga: corta dos lados
    [InlineData(160, 144, 0.25)] // Game Boy (10:9): corta em cima e embaixo
    public void Cover_centra_e_guarda_a_proporcao(int w, int h, double toleranciaPx)
    {
        var r = PilulaSkia.Cover(w, h, 60f / 44);

        Assert.Equal(60.0 / 44, r.Width / r.Height, 3);
        Assert.True(r.Width <= w + toleranciaPx && r.Height <= h + toleranciaPx);
        Assert.Equal(w / 2.0, r.MidX, 3);
        Assert.Equal(h / 2.0, r.MidY, 3);
        Assert.True(r.Width >= w - toleranciaPx || r.Height >= h - toleranciaPx);
    }

    [Fact]
    public void Falha_sai_sem_o_icone_na_pilula_e_com_o_icone_a_parte_no_tamanho_do_pico()
    {
        using var p = new PilulaSkia();
        var e = new EstadoHud(Indicador.Aviso, 0, 0, 1080, "Não deu para salvar no slot 3", IconeAviso.Falha);
        var com = Pixels(p.Desenhar(e));
        var (cx, cy) = p.CentroIcone;
        // Um ponto dentro do triângulo (24 de viewBox → 30 px): (6, 19) no ícone = (−7,5, +8,75) do centro.
        var (x, y) = ((int)(cx - 7.5f), (int)(cy + 8.75f));
        var imgCom = p.Desenhar(e);
        Assert.True(Ler(com, imgCom, x, y).R > 0xC0, "com o ícone desenhado, o triângulo é vermelho");

        var sem = p.Desenhar(e, semIcone: true);
        Assert.True(Ler(Pixels(sem), sem, x, y).R < 0x60, "sem o ícone, o lugar dele é vidro");

        var icone = p.DesenharIcone(e);
        Assert.InRange(icone.Largura, (int)Math.Ceiling(30 * 1.18), (int)Math.Ceiling(30 * 1.18) + 4);
        var pi = Pixels(icone);
        var lado = icone.Largura;
        var tamanho = 30 * 1.18f;
        var ponto = Ler(pi, icone, (int)((lado / 2f) - (6 * tamanho / 24)), (int)((lado / 2f) + (7 * tamanho / 24)));
        Assert.True(ponto.R > 0xC0 && ponto.A > 0xC0, $"o ícone à parte é o triângulo da falha: {ponto}");
    }

    private readonly record struct Cor(byte B, byte G, byte R, byte A)
    {
        public override string ToString() => $"#{R:X2}{G:X2}{B:X2}/{A:X2}";
    }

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

    private static void Gravar(ImagemPilula img, string nome)
    {
        var pasta = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Arkyn", "testes-t201")).FullName;
        using var b = new SKBitmap(new SKImageInfo(img.Largura, img.Altura, SKColorType.Bgra8888, SKAlphaType.Premul));
        Marshal.Copy(Pixels(img), 0, b.GetPixels(), img.Passo * img.Altura);
        using var dados = b.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(Path.Combine(pasta, nome), dados.ToArray());
    }
}

// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Contrato.Pipe;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Runner.Laco;
using Arkyn.Runner.Video;
using SkiaSharp;

namespace Arkyn.Runner.Tests;

/// <summary>T-194 (v12, ADR-027): a regra da abertura (nada gravado antes do <c>mostrar</c>, a fusão) e a imagem da WebView.</summary>
public sealed class AberturaTests : IDisposable
{
    private readonly string _pasta = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Arkyn", "testes-abertura-runner", Guid.NewGuid().ToString("N"))).FullName;

    [Fact]
    public void Nada_pode_ser_gravado_antes_do_mostrar()
    {
        var a = new AberturaJogo(250);
        Assert.False(a.PodeGravar);
        a.Carregou();
        Assert.Equal(FaseAbertura.Esperando, a.Fase);
        Assert.False(a.PodeGravar);
        Assert.Equal(1f, a.Alfa(10.0)); // esperando: a imagem ainda nem apareceu

        a.Mostrou(0.0);

        Assert.True(a.PodeGravar);
        Assert.Equal(FaseAbertura.Fundindo, a.Fase);
    }

    [Fact]
    public void A_fusao_vai_de_1_a_0_em_fusaoMs_em_linha_reta()
    {
        var a = new AberturaJogo(250);
        a.Carregou();
        a.Mostrou(1.0);

        Assert.Equal(1f, a.Alfa(1.0)); // 1º present: só a imagem
        Assert.Equal(0.5f, a.Alfa(1.125), 3);
        Assert.Equal(0.2f, a.Alfa(1.2), 3);
        Assert.Equal(0f, a.Alfa(1.25));
        Assert.Equal(FaseAbertura.Jogo, a.Fase);
        Assert.Equal(0f, a.Alfa(1.1)); // acabou, não volta
    }

    [Fact]
    public void Fusao_0_vai_direto_ao_jogo_e_o_teto_e_1000_ms()
    {
        var zero = new AberturaJogo(0);
        zero.Mostrou(0.0);
        Assert.Equal(FaseAbertura.Jogo, zero.Fase);
        Assert.Equal(0f, zero.Alfa(0.0));

        Assert.Equal(AberturaPedido.FusaoMaximaMs, new AberturaJogo(5000).FusaoMs);
    }

    [Fact]
    public void Antes_do_mostrar_so_mostrar_e_sair_valem()
    {
        Assert.Equal(ComandoAntesDeMostrar.Mostrar, AberturaJogo.Classificar(new ShellMostrar("abertura-1.jpg")));
        Assert.Equal(ComandoAntesDeMostrar.Mostrar, AberturaJogo.Classificar(new ShellMostrar()));
        Assert.Equal(ComandoAntesDeMostrar.Sair, AberturaJogo.Classificar(new ShellSair()));
        Assert.Equal(ComandoAntesDeMostrar.Ignorar, AberturaJogo.Classificar(new ShellSalvar(NumeroSlot.De(1), Substituir: true)));
        Assert.Equal(ComandoAntesDeMostrar.Ignorar, AberturaJogo.Classificar(new ShellCarregar(NumeroSlot.Auto)));
        Assert.Equal(ComandoAntesDeMostrar.Ignorar, AberturaJogo.Classificar(new ShellRetomar()));
    }

    [Theory]
    [InlineData("abertura-7.jpg", true)]
    [InlineData("abertura-7.JPEG", true)]
    [InlineData("abertura-7.png", true)]
    [InlineData("abertura-7.bmp", false)]
    [InlineData("..\\saves\\x.png", false)]
    [InlineData("C:\\x.png", false)]
    [InlineData("sub/x.png", false)]
    [InlineData(".png", false)]
    [InlineData("", false)]
    public void Imagem_so_pelo_nome_de_um_png_ou_jpeg(string nome, bool valido) => Assert.Equal(valido, ImagemAbertura.NomeValido(nome));

    [Theory]
    [InlineData(SKEncodedImageFormat.Png, "a.png")]
    [InlineData(SKEncodedImageFormat.Jpeg, "a.jpg")]
    public void Png_e_jpeg_viram_bgra_do_tamanho_da_captura(SKEncodedImageFormat formato, string nome)
    {
        using (var bitmap = new SKBitmap(32, 18))
        {
            bitmap.Erase(new SKColor(0x10, 0x80, 0xF0));
            using var dados = bitmap.Encode(formato, 95);
            File.WriteAllBytes(Path.Combine(_pasta, nome), dados.ToArray());
        }

        var imagem = ImagemAbertura.Ler(_pasta, nome);

        Assert.NotNull(imagem);
        Assert.Equal((32, 18), (imagem.Largura, imagem.Altura));
        Assert.Equal(32 * 18 * 4, imagem.Pixels.Length);
        Assert.InRange(imagem.Pixels[0], 0xF0 - 6, 0xF0 + 6); // B
        Assert.InRange(imagem.Pixels[2], 0x10 - 6, 0x10 + 6); // R
        Assert.Equal(0xFF, imagem.Pixels[3]); // opaca
    }

    [Fact]
    public void Sem_imagem_ausente_ou_ilegivel_a_fusao_parte_do_preto()
    {
        File.WriteAllText(Path.Combine(_pasta, "ruim.png"), "não é png");

        Assert.Null(ImagemAbertura.Ler(_pasta, null));
        Assert.Null(ImagemAbertura.Ler(_pasta, "nao-existe.png"));
        Assert.Null(ImagemAbertura.Ler(_pasta, "ruim.png"));
        Assert.Null(ImagemAbertura.Ler(_pasta, "..\\ruim.png"));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_pasta, recursive: true);
        }
        catch (IOException)
        {
            // o antivírus às vezes segura o arquivo por um instante
        }
    }
}

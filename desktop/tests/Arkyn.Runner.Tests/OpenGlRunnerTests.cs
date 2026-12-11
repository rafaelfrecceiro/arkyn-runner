// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Catalogo;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Core.Identificacao;
using Arkyn.Runner.Hud;
using Arkyn.Runner.Laco;
using Arkyn.Runner.Saves;
using Arkyn.Runner.Video;
using SDL;
using SkiaSharp;
using static SDL.SDL3;

namespace Arkyn.Runner.Tests;

[Collection(nameof(FiltrosTests))]
public sealed class OpenGlRunnerTests
{
    [TheoryComNucleoOpenGl]
    [InlineData("core")]
    [InlineData("compatibilidade")]
    [InlineData("experimental")]
    public void Nucleo_OpenGL_real_entrega_a_imagem_e_a_miniatura_na_orientacao_certa(string perfil)
    {
        var dll = TheoryComNucleoOpenGlAttribute.Caminho!;
        Assert.True(File.Exists(dll), dll);
        var tmp = Directory.CreateTempSubdirectory("arkyn-gl-").FullName;
        var rom = Path.Combine(tmp, perfil + ".bin");
        var fotosAnteriores = Environment.GetEnvironmentVariable("ARKYN_FOTO_HUD");
        Environment.SetEnvironmentVariable("ARKYN_FOTO_HUD", tmp);
        File.WriteAllBytes(rom, [1]);
        try
        {
            Assert.True(SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO), SDL_GetError());
            using var gravador = new GravadorSaves();
            var opcoes = new OpcoesJogo(dll, rom, 0, false, 0, false, tmp, tmp);
            Assert.Null(JogoCarregado.Carregar(opcoes, gravador, 60, out var jogo));
            Assert.NotNull(jogo);
            using (jogo)
            {
                var video = jogo.Video;
                Assert.NotNull(video);
                Assert.True(video.Escondida);
                var nucleo = jogo.Nucleo;
                nucleo.Rodar();
                video.Apresentar(nucleo);
                ConferirQuadro(video, nucleo);
                var estado = nucleo.Serializar();
                nucleo.Rodar();
                Assert.Equal(1, nucleo.QuadrosRepetidos);
                video.Apresentar(nucleo);
                ConferirQuadro(video, nucleo);

                nucleo.Rodar();
                Assert.Equal(96, nucleo.LarguraQuadro);
                Assert.Equal(72, nucleo.AlturaQuadro);
                video.Apresentar(nucleo);
                ConferirQuadro(video, nucleo);
                foreach (var filtro in CatalogoFiltros.Pastas.Keys)
                {
                    video.DefinirAjustes(AjustesImagem.Padrao with { Filtro = filtro });
                    video.Apresentar(nucleo);
                    Assert.Equal(filtro, video.FiltroAtivo);
                    var filtrada = video.CopiarComoNaTela(out var w, out var h);
                    Assert.NotNull(filtrada);
                    ConferirCores(filtrada, w, h, filtrado: true);
                }
                ConferirHud(video, nucleo, tmp);
                video.Sobreposicao = null;
                video.DefinirAjustes(AjustesImagem.Padrao);
                Assert.True(nucleo.Desserializar(estado));
                nucleo.Reiniciar();
                nucleo.Rodar();
                Assert.Equal(64, nucleo.LarguraQuadro);
                video.Apresentar(nucleo);
                ConferirQuadro(video, nucleo);
            }
        }
        finally
        {
            SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO);
            Environment.SetEnvironmentVariable("ARKYN_FOTO_HUD", fotosAnteriores);
            foreach (var arquivo in Directory.EnumerateFiles(tmp))
            {
                File.Delete(arquivo);
            }
            Directory.Delete(tmp);
        }
    }

    [TheoryComConsolesOpenGl]
    [InlineData(SistemaId.N64, "mimi.z64", null)]
    [InlineData(SistemaId.Psp, "cube.iso", "HBRW00001")]
    [InlineData(SistemaId.Psp, "cube.cso", "HBRW00001")]
    public void Consoles_0_6_renderizam_e_restauram_estado(SistemaId sistema, string rom, string? serial)
    {
        var insumos = TheoryComConsolesOpenGlAttribute.Pasta!;
        var catalogo = LeitorCatalogo.Embutido.Catalogo;
        var nucleoCatalogo = catalogo.Sistema(sistema)!.Nucleo;
        var caminho = Path.Combine(insumos, rom);
        var impressao = new LeitorRom(catalogo).Ler(caminho);
        Assert.Equal(sistema, impressao.Sistema);
        Assert.Equal(serial, impressao.Serial);
        var tmp = Directory.CreateTempSubdirectory("arkyn-gl-console-").FullName;
        try
        {
            Assert.True(SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO), SDL_GetError());
            using var gravador = new GravadorSaves();
            var opcoes = new OpcoesJogo(Path.Combine(insumos, nucleoCatalogo.Arquivo), caminho, 0, false, 0, false,
                Path.Combine(insumos, "system"), tmp) { OpcoesNucleo = nucleoCatalogo.Opcoes };
            var erro = JogoCarregado.Carregar(opcoes, gravador, 60, out var jogo);
            Assert.Null(erro);
            Assert.NotNull(jogo);
            using (jogo)
            {
                Assert.NotNull(jogo.Video);
                Assert.True(jogo.Video.Escondida);
                var nucleo = jogo.Nucleo;
                for (var i = 0; i < 160; i++)
                {
                    nucleo.Rodar();
                    if (nucleo.LarguraQuadro > 0 && i % 20 == 0)
                    {
                        jogo.Video.Apresentar(nucleo);
                    }
                }
                Assert.True(nucleo.UltimoQuadroOpenGl);
                Assert.True(nucleo.LarguraQuadro >= 320);
                Assert.True(nucleo.AlturaQuadro >= 200);
                jogo.Video.Apresentar(nucleo);
                var imagem = jogo.Video.CopiarComoNaTela(out var w, out var h);
                Assert.NotNull(imagem);
                Assert.True(w >= 320 && h >= 200);
                Assert.True(imagem.Where((_, indice) => indice % 4 != 3).Distinct().Take(8).Count() >= 8,
                    "A captura precisa conter a imagem do homebrew.");
                var estado = nucleo.Serializar();
                Assert.NotEmpty(estado);
                nucleo.Rodar();
                Assert.True(nucleo.Desserializar(estado));
                nucleo.Rodar();
                jogo.Video.Apresentar(nucleo);
            }
        }
        finally
        {
            SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO);
            Directory.Delete(tmp, recursive: true);
        }
    }

    private static void ConferirHud(VideoSdl video, Libretro.Nucleo nucleo, string pasta)
    {
        double segundos = 0;
        using var hud = new HudJogo(video)
        {
            RelogioDeTeste = () => segundos,
            FotoNoQuadro = "sem-hud",
        };
        hud.Avisos = new AvisosHud(hud.Agora);
        var aceleracao = new Aceleracao(60);
        video.Apresentar(nucleo);
        hud.Avisos.Mostrar("Save gravado", IconeAviso.Salvo);
        hud.Atualizar(null, aceleracao);
        video.Apresentar(nucleo);
        segundos = 0.25;
        hud.Atualizar(null, aceleracao);
        hud.FotoNoQuadro = "com-hud";
        video.Apresentar(nucleo);

        using var antes = SKBitmap.Decode(File.ReadAllBytes(Path.Combine(pasta, "sem-hud.png")));
        using var depois = SKBitmap.Decode(File.ReadAllBytes(Path.Combine(pasta, "com-hud.png")));
        Assert.Equal(antes.Width, depois.Width);
        Assert.Equal(antes.Height, depois.Height);
        Assert.True(hud.Redesenhos > 0);
        Assert.False(antes.Pixels.AsSpan().SequenceEqual(depois.Pixels));

        var jogo = video.CopiarComoNaTela(out var w, out var h);
        Assert.NotNull(jogo);
        ConferirCores(jogo, w, h, filtrado: true);
    }

    private static void ConferirQuadro(VideoSdl video, Libretro.Nucleo nucleo)
    {
        ConferirCores(nucleo.Quadro, nucleo.LarguraQuadro, nucleo.AlturaQuadro);
        var tela = video.CopiarComoNaTela(out var w, out var h);
        Assert.NotNull(tela);
        ConferirCores(tela, w, h);
    }

    private static void ConferirCores(ReadOnlySpan<byte> bgra, int w, int h, bool filtrado = false)
    {
        var alto = ((h / 4 * w) + w / 2) * 4;
        var baixo = ((h * 3 / 4 * w) + w / 2) * 4;
        if (filtrado)
        {
            Assert.True(bgra[alto + 2] > bgra[alto] + 10, $"Em cima: R={bgra[alto + 2]}, B={bgra[alto]}.");
            Assert.True(bgra[baixo] > bgra[baixo + 2] + 10, $"Embaixo: R={bgra[baixo + 2]}, B={bgra[baixo]}.");
            return;
        }
        Assert.Equal(255, bgra[alto + 2]);
        Assert.Equal(0, bgra[alto]);
        Assert.Equal(0, bgra[baixo + 2]);
        Assert.Equal(255, bgra[baixo]);
    }
}

public sealed class TheoryComNucleoOpenGlAttribute : TheoryAttribute
{
    internal static string? Caminho => Environment.GetEnvironmentVariable("ARKYN_NUCLEO_OPENGL_TESTE");

    public TheoryComNucleoOpenGlAttribute()
    {
        if (string.IsNullOrWhiteSpace(Caminho))
        {
            Skip = "Compile Fixtures/nucleo-opengl.c com cl /LD /std:c11 e aponte ARKYN_NUCLEO_OPENGL_TESTE para a DLL.";
        }
    }
}

public sealed class TheoryComConsolesOpenGlAttribute : TheoryAttribute
{
    internal static string? Pasta => Environment.GetEnvironmentVariable("ARKYN_CONSOLES_OPENGL_TESTE");

    public TheoryComConsolesOpenGlAttribute()
    {
        if (string.IsNullOrWhiteSpace(Pasta))
        {
            Skip = "Aponte ARKYN_CONSOLES_OPENGL_TESTE para os núcleos, assets e homebrews da validação 0.6.";
        }
    }
}

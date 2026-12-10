// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Video;
using static SDL.SDL3;

namespace Arkyn.Runner.Spike.Video;

/// <summary>
/// (T-199) <c>Arkyn.Runner --amostras-filtros --nucleo X --rom Y --sistema id --saida pasta [--quadros 600]</c>: as
/// amostras dos 5 filtros para a T-208 (Configurações → Imagem), pelo caminho de produção: o <see cref="VideoSdl"/> numa
/// janela escondida de 1920×1080 px, o quadro do jogo depois de N quadros com o roteiro da bancada, e o quadro "como na
/// tela" de cada filtro (a área a 1080 linhas, sem HUD), em PNG: <c>&lt;sistema&gt;--&lt;filtro&gt;.png</c>, mais o
/// <c>&lt;sistema&gt;--cru.png</c> (o quadro nativo). Os presets são os embutidos (<c>filtros\</c>), com os parâmetros
/// da curadoria (o LCD com <c>GBAGAMMA = 0</c>). Com <c>--recortes pasta</c>, também o recorte de 480×360 px de cada
/// filtro na mesma janela (a de mais detalhe do Nítido), que é o que a T-208 mostra. Só no Debug e na Bancada, como o
/// resto de <c>Spike/</c>.
/// </summary>
internal static class AmostrasFiltros
{
    public static int Rodar(Argumentos a)
    {
        var saida = Directory.CreateDirectory(BancadaVideo.Obrigatorio(a, "saida")).FullName;
        var sistema = BancadaVideo.Obrigatorio(a, "sistema");
        var quadros = a.Inteiro("quadros") ?? 600;
        SDL_SetHint(SDL_HINT_WINDOW_ACTIVATE_WHEN_SHOWN, "0");
        if (!SDL_Init(SDL.SDL_InitFlags.SDL_INIT_VIDEO))
        {
            Log.Erro("SDL_Init: " + SDL_GetError());
            return 14;
        }
        try
        {
            using var nucleo = BancadaVideo.AbrirJogo(a, out _);
            for (var i = 0; i < quadros; i++)
            {
                nucleo.Rodar();
                nucleo.DescartarAudio();
            }
            var cru = new byte[nucleo.LarguraQuadro * nucleo.AlturaQuadro * 4];
            QuadroCru.Converter(nucleo.Quadro, nucleo.LarguraQuadro, nucleo.AlturaQuadro, nucleo.Formato, cru);
            Png.Gravar(Path.Combine(saida, $"{sistema}--cru.png"), cru, nucleo.LarguraQuadro, nucleo.AlturaQuadro);

            using var video = new VideoSdl(telaCheia: false, 1920, 1080, escondida: true, altaDensidade: false)
            {
                DllLibrashader = a.Texto("librashader") ?? CatalogoFiltros.DllPadrao,
            };
            var recortes = a.Texto("recortes") is { } r ? Directory.CreateDirectory(r).FullName : null;
            (int X, int Y)? janela = null;
            var falhas = 0;
            foreach (var id in Filtros.Todos)
            {
                var t0 = Stopwatch.GetTimestamp();
                video.DefinirAjustes(AjustesImagem.Padrao with { Filtro = id });
                if (video.FiltroAtivo != id)
                {
                    Log.Erro($"[amostras] {sistema}: o filtro {id} não carregou (ver acima).");
                    falhas++;
                    continue;
                }
                nucleo.QuadroNovo = true;
                video.Apresentar(nucleo);
                var bgra = video.CopiarComoNaTela(out var w, out var h);
                if (bgra is null)
                {
                    falhas++;
                    continue;
                }
                var nome = id == FiltroId.Nitido ? "nitido" : CatalogoFiltros.Pastas[id];
                var arquivo = Path.Combine(saida, $"{sistema}--{nome}.png");
                Png.Gravar(arquivo, Opaco(bgra), w, h);
                if (recortes is not null)
                {
                    janela ??= JanelaDeDetalhe(bgra, w, h, LarguraRecorte, AlturaRecorte);
                    var (rx, ry) = janela.Value;
                    Png.Gravar(Path.Combine(recortes, Path.GetFileName(arquivo)), Recortar(bgra, w, rx, ry, LarguraRecorte, AlturaRecorte), LarguraRecorte, AlturaRecorte);
                }
                BancadaVideo.Gravar(a, new
                {
                    modo = "amostras",
                    sistema,
                    filtro = nome,
                    rom = Path.GetFileName(a.Texto("rom")),
                    quadroNativo = $"{nucleo.LarguraQuadro}x{nucleo.AlturaQuadro}",
                    area = $"{w}x{h}",
                    ms = Math.Round(Stopwatch.GetElapsedTime(t0).TotalMilliseconds, 1),
                    arquivo = Path.GetFileName(arquivo),
                    bytes = new FileInfo(arquivo).Length,
                });
            }
            return falhas == 0 ? 0 : 3;
        }
        finally
        {
            SDL_Quit();
        }
    }

    private const int LarguraRecorte = 480;
    private const int AlturaRecorte = 360;

    /// <summary>
    /// A janela de <paramref name="lw"/>×<paramref name="lh"/> com mais variação de luminância (passo de 40 px, amostra
    /// a cada 4 px), a mesma regra dos recortes da T-193; a imagem menor que a janela fica no canto.
    /// </summary>
    internal static (int X, int Y) JanelaDeDetalhe(byte[] bgra, int w, int h, int lw, int lh)
    {
        var melhor = -1.0;
        (int, int) xy = (0, 0);
        for (var y = 0; y + lh <= h; y += 40)
        {
            for (var x = 0; x + lw <= w; x += 40)
            {
                double s = 0, s2 = 0;
                var n = 0;
                for (var yy = y; yy < y + lh; yy += 4)
                {
                    for (var xx = x; xx < x + lw; xx += 4)
                    {
                        var i = ((yy * w) + xx) * 4;
                        var l = (0.3 * bgra[i + 2]) + (0.59 * bgra[i + 1]) + (0.11 * bgra[i]);
                        s += l;
                        s2 += l * l;
                        n++;
                    }
                }
                var v = (s2 / n) - ((s / n) * (s / n));
                if (v > melhor)
                {
                    melhor = v;
                    xy = (x, y);
                }
            }
        }
        return xy;
    }

    internal static byte[] Recortar(byte[] bgra, int w, int x, int y, int lw, int lh)
    {
        var r = new byte[lw * lh * 4];
        for (var l = 0; l < lh; l++)
        {
            Array.Copy(bgra, (((y + l) * w) + x) * 4, r, l * lw * 4, lw * 4);
        }
        return r;
    }

    /// <summary>O 4º byte do alvo é o alfa que o preset escreveu; a amostra sai opaca, como na tela.</summary>
    private static byte[] Opaco(byte[] bgra)
    {
        for (var i = 3; i < bgra.Length; i += 4)
        {
            bgra[i] = 255;
        }
        return bgra;
    }
}

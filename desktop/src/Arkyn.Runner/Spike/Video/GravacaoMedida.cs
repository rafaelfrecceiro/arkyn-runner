// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Libretro;
using Arkyn.Runner.Painel;

namespace Arkyn.Runner.Spike.Video;

/// <summary>
/// (T-193, item 4) Grava o mesmo quadro "como na tela" em cada formato candidato (a WebView2 abre todos) no
/// <c>%TEMP%\Arkyn\spike-video\gravacao</c> e mede o tempo de cada um (codificar + escrever).
/// </summary>
internal sealed class GravacaoMedida
{
    private static readonly (string Nome, Action<string, byte[], int, int> Gravar)[] Gravadores =
    [
        ("png", Png.Gravar),
        ("png-rapido", (f, d, w, h) => QuadroPng.Gravar(f, d, w, h, FormatoPixel.Xrgb8888)), // o do painel de hoje
        ("bmp24", (f, d, w, h) => Bmp.Gravar(f, d, w, h, FormatoPixel.Xrgb8888)),
        ("bmp32", Png.GravarBmp32),
        ("jpg90", (f, d, w, h) => Png.GravarJpeg(f, d, w, h, 90)),
    ];

    private readonly string _pasta = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Arkyn", "spike-video", "gravacao")).FullName;
    private readonly Dictionary<string, (Amostras Ms, long Bytes)> _formatos = [];

    public void Medir(byte[] bgra, int largura, int altura)
    {
        foreach (var (nome, gravar) in Gravadores)
        {
            var arquivo = Path.Combine(_pasta, "quadro-" + nome);
            var t0 = Stopwatch.GetTimestamp();
            gravar(arquivo, bgra, largura, altura);
            var ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            if (!_formatos.TryGetValue(nome, out var f))
            {
                f = (new Amostras(), 0);
            }
            f.Ms.Add(ms);
            _formatos[nome] = (f.Ms, new FileInfo(arquivo).Length);
        }
    }

    public object Resumo() => _formatos.ToDictionary(f => f.Key, f => new { ms = BancadaVideo.Resumo(f.Value.Ms), bytes = f.Value.Bytes });
}

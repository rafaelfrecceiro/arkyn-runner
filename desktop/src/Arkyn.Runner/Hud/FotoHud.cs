// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Libretro;
using Arkyn.Runner.Painel;
using SDL;
using static SDL.SDL3;

namespace Arkyn.Runner.Hud;

/// <summary>
/// Conferência visual da T-033 sem foto de tela: com <c>ARKYN_FOTO_HUD=&lt;pasta&gt;</c> no ambiente, o Runner lê a
/// saída já composta (jogo + pílula, antes do present) e grava <c>hud-voltando.png</c> e <c>hud-acelerando.png</c>
/// nessa pasta, no máximo a cada 0,5 s por indicador (o último fica). (v7, T-096) As pílulas de aviso saem uma por
/// texto: <c>hud-aviso-salvo-no-slot-3.png</c>; (T-104) a cola de atalhos, <c>hud-cola-controle.png</c> e
/// <c>hud-cola-teclado.png</c>; (T-162) o indicador do acelerar, <c>hud-acelerando.png</c> (repouso), <c>-aceso</c> e
/// <c>-volta-do-painel</c>. Funciona com a janela escondida ou com o driver
/// <c>offscreen</c>, sem foco e sem captura de tela.
/// </summary>
internal sealed unsafe class FotoHud(string pasta)
{
    private const double IntervaloS = 0.5;
    private readonly Stopwatch _relogio = Stopwatch.StartNew();
    private readonly Dictionary<string, double> _ultima = new(StringComparer.Ordinal);

    public static FotoHud? DoAmbiente() =>
        Environment.GetEnvironmentVariable("ARKYN_FOTO_HUD") is { Length: > 0 } pasta ? new FotoHud(Directory.CreateDirectory(pasta).FullName) : null;

    public void Talvez(SDL_Renderer* renderer, Indicador indicador, int largura, int altura, string? texto = null)
    {
        var agora = _relogio.Elapsed.TotalSeconds;
        // (T-134) Fora do aviso, um texto vira sufixo: hud-voltando-marca.png (a barra com a marca do momento de antes).
        var nome = indicador == Indicador.Aviso
            ? $"hud-aviso-{Slug(texto ?? "")}"
            : $"hud-{indicador.ToString().ToLowerInvariant()}{(texto is { Length: > 0 } t ? "-" + Slug(t) : "")}";
        if (_ultima.TryGetValue(nome, out var ultima) && agora - ultima < IntervaloS)
        {
            return;
        }
        _ultima[nome] = agora;
        var arquivo = Path.Combine(pasta, nome + ".png");
        if (Gravar(renderer, arquivo))
        {
            Log.Info($"HUD: foto {Path.GetFileName(arquivo)} ({largura}x{altura}).");
        }
    }

    /// <summary>
    /// (T-104) A cola de atalhos parada na tela, sem pílula por cima: <c>hud-cola-controle.png</c> ou
    /// <c>hud-cola-teclado.png</c>, conforme a origem dos glifos.
    /// </summary>
    public void Cola(SDL_Renderer* renderer, OrigemEntrada origem, int largura, int altura) =>
        Nomeada(renderer, origem == OrigemEntrada.Controle ? "hud-cola-controle" : "hud-cola-teclado", largura, altura);

    /// <summary>
    /// (T-162) Uma foto pelo nome (sem extensão), no máximo a cada 0,5 s: o indicador do acelerar no repouso
    /// (<c>hud-acelerando.png</c>), aceso (<c>hud-acelerando-aceso.png</c>) e na volta do painel com a cola
    /// (<c>hud-acelerando-volta-do-painel.png</c>).
    /// </summary>
    public void Nomeada(SDL_Renderer* renderer, string nome, int largura, int altura)
    {
        var agora = _relogio.Elapsed.TotalSeconds;
        if (_ultima.TryGetValue(nome, out var ultima) && agora - ultima < IntervaloS)
        {
            return;
        }
        _ultima[nome] = agora;
        var arquivo = Path.Combine(pasta, nome + ".png");
        if (Gravar(renderer, arquivo))
        {
            Log.Info($"HUD: foto {Path.GetFileName(arquivo)} ({largura}x{altura}).");
        }
    }

    /// <summary>Texto da pílula em nome de arquivo: sem acento, minúsculo, o resto vira hífen ("Slot 4 · vazio" → "slot-4-vazio").</summary>
    public static string Slug(string texto)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var c in texto.Normalize(System.Text.NormalizationForm.FormD))
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                sb.Append(char.ToLowerInvariant(c));
            }
            else if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark && sb.Length > 0 && sb[^1] != '-')
            {
                sb.Append('-');
            }
        }
        return sb.ToString().TrimEnd('-');
    }

    /// <summary>Lê a saída já composta (antes do present) e grava em PNG; também usada pelo diagnóstico HID (T-091).</summary>
    public static bool Gravar(SDL_Renderer* renderer, string arquivo)
    {
        var lida = SDL_RenderReadPixels(renderer, null);
        if (lida == null)
        {
            Log.Aviso("Foto: SDL_RenderReadPixels: " + SDL_GetError());
            return false;
        }
        var argb = SDL_ConvertSurface(lida, SDL_PixelFormat.SDL_PIXELFORMAT_ARGB8888);
        SDL_DestroySurface(lida);
        if (argb == null)
        {
            return false;
        }
        try
        {
            // ARGB8888 na memória = B, G, R, A: o mesmo arranjo do XRGB8888 do libretro que o QuadroPng já grava.
            var linha = argb->w * 4;
            var dados = new byte[linha * argb->h];
            for (var y = 0; y < argb->h; y++)
            {
                new ReadOnlySpan<byte>((byte*)argb->pixels + (y * argb->pitch), linha).CopyTo(dados.AsSpan(y * linha));
            }
            QuadroPng.Gravar(arquivo, dados, argb->w, argb->h, FormatoPixel.Xrgb8888);
            return true;
        }
        finally
        {
            SDL_DestroySurface(argb);
        }
    }
}

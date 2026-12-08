// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using System.Globalization;
using Arkyn.Core.Contrato;
using Arkyn.Runner.Diagnostico.Entrada;
using Arkyn.Runner.Hud;
using SDL;
using static SDL.SDL3;

namespace Arkyn.Runner.Diagnostico.Hid;

/// <param name="TelaCheia">Falso com <c>--janela</c>.</param>
/// <param name="Segundos">Com <c>--segundos N</c>, fecha antes do fim do roteiro (testes); 0 = roteiro inteiro.</param>
/// <param name="Vid">Fornecedor a ler (<c>--vid 045E</c> para testar no PC com um controle Xbox); padrão ASUS.</param>
/// <param name="Arquivo">Com <c>--arquivo</c>, grava ali em vez de <c>%LOCALAPPDATA%\Arkyn\logs\</c>.</param>
internal sealed record OpcoesDiagnosticoHid(bool TelaCheia, double Segundos, ushort Vid, string? Arquivo);

/// <summary>
/// <c>Arkyn.Runner --diagnostico --hid</c> (T-091, ADR-018): lista todas as coleções HID do VID 0B05 (inclusive a de
/// gamepad, que o <c>--diagnostico</c> da T-008 pula), lê cada uma em modo compartilhado e grava num arquivo os
/// relatórios que mudam, ao lado do que a SDL e o Raw Input veem, enquanto um roteiro na tela pede M1, M2, View,
/// Menu e o botão Xbox. Só lê: nada é mandado ao aparelho, e a SDL roda sem os drivers HIDAPI (que mandam relatórios
/// ao controle para acender luz ou iniciar). Sai sozinho 10 s depois do roteiro, com Esc ou com View + Menu por 2 s.
/// Com <c>ARKYN_FOTO_DIAGNOSTICO=&lt;arquivo.png&gt;</c>, grava a tela do primeiro passo (conferência sem foco, com o
/// driver de vídeo <c>offscreen</c>).
/// </summary>
internal static unsafe class DiagnosticoHid
{
    private const double SegurarParaSairS = 2.0;
    private const double FecharDepoisDoFimS = 10;
    private const int LinhasNaTela = 14;

    public static int Rodar(OpcoesDiagnosticoHid o)
    {
        SDL_SetHint(SDL_HINT_JOYSTICK_HIDAPI, "0");
        SDL_SetHint(SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS, "1");
        if (!SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO | SDL_InitFlags.SDL_INIT_GAMEPAD))
        {
            Log.Erro("SDL_Init: " + SDL_GetError());
            return (int)CodigoSaidaRunner.FalhaVideoAudio;
        }
        SDL_Window* janela = null;
        SDL_Renderer* render = null;
        var abertos = new Dictionary<SDL_JoystickID, nint>();
        try
        {
            var colecoes = ColecoesHid.Listar(o.Vid);
            using var leitor = new LeitorHid();
            var situacoes = colecoes.Select(c => (Colecao: c, Situacao: leitor.Abrir(c))).ToList();
            using var raw = new MonitorRawInput();
            using var arquivo = new ArquivoHid(o.Arquivo ?? ArquivoHid.CaminhoPadrao(DateTime.Now));
            var rawInput = new List<string> { "registrado " + string.Join(", ", raw.Registrados) };
            if (raw.Erro is not null)
            {
                rawInput.Add("indisponível: " + raw.Erro);
            }
            rawInput.AddRange(raw.Aparelhos.Where(a => a.Contains("ASUS", StringComparison.Ordinal) || a.StartsWith("teclado", StringComparison.Ordinal)));
            arquivo.Cabecalho(typeof(DiagnosticoHid).Assembly.GetName().Version?.ToString() ?? "?", o.Vid, situacoes, rawInput);
            foreach (var l in ArquivoHid.LinhasColecoes(o.Vid, situacoes))
            {
                Log.Info("Diagnóstico HID: " + l.Trim());
            }
            Log.Info($"Diagnóstico HID: arquivo {arquivo.Caminho}");

            var flags = o.TelaCheia ? SDL_WindowFlags.SDL_WINDOW_FULLSCREEN : SDL_WindowFlags.SDL_WINDOW_RESIZABLE;
            janela = SDL_CreateWindow("Arkyn - diagnóstico HID", 1280, 800, flags);
            render = janela == null ? null : SDL_CreateRenderer(janela, (string?)null);
            if (render == null)
            {
                Log.Erro("Janela do diagnóstico HID: " + SDL_GetError());
                return (int)CodigoSaidaRunner.FalhaVideoAudio;
            }
            SDL_SetRenderVSync(render, 1);

            var tela = new Tela(situacoes, arquivo.Caminho);
            var comparador = new ComparadorRelatorios();
            var resumo = new ResumoPassos();
            var toques = new Toques();
            var eixos = new FiltroEixo();
            var aparelhosSdl = new List<string>();
            var foto = Environment.GetEnvironmentVariable("ARKYN_FOTO_DIAGNOSTICO") is { Length: > 0 } f ? f : null;
            var inicioHora = DateTime.Now;
            var inicio = Stopwatch.GetTimestamp();
            var relogio = Stopwatch.StartNew();
            var passo = -1;
            double? sairDesde = null;
            var motivo = "roteiro completo";
            var rodando = true;
            while (rodando)
            {
                var t = relogio.Elapsed.TotalSeconds;
                var pos = RoteiroHid.Em(t);
                if (pos.Indice != passo)
                {
                    passo = pos.Indice;
                    if (pos.Terminou)
                    {
                        arquivo.Aviso(t, "roteiro terminou; o arquivo fecha junto com a janela");
                        Log.Info("Diagnóstico HID: roteiro terminou.");
                    }
                    else
                    {
                        arquivo.Passo(t, passo, RoteiroHid.Passos.Count, RoteiroHid.Passos[passo]);
                        tela.Linha(ArquivoHid.LinhaPasso(t, passo, RoteiroHid.Passos.Count, RoteiroHid.Passos[passo].Texto));
                    }
                }

                SDL_Event ev;
                while (SDL_PollEvent(&ev))
                {
                    if (DiagnosticoEntrada.Traduzir(ref ev, toques, eixos, abertos, aparelhosSdl, ref rodando) is { } e)
                    {
                        Registrar(arquivo, resumo, tela, passo, relogio.Elapsed.TotalSeconds, e);
                    }
                }
                if (!rodando)
                {
                    motivo = "Esc ou janela fechada";
                }
                while (raw.Eventos.TryDequeue(out var r))
                {
                    Registrar(arquivo, resumo, tela, passo, Math.Max(0, (r.Hora - inicioHora).TotalSeconds), r);
                }
                while (leitor.Relatorios.TryDequeue(out var rel))
                {
                    if (comparador.Comparar(rel.Colecao.Numero, rel.Dados) is not { } d)
                    {
                        continue;
                    }
                    var tr = Stopwatch.GetElapsedTime(inicio, rel.Carimbo).TotalSeconds;
                    arquivo.Relatorio(tr, rel.Colecao, rel.Dados, d);
                    tela.Linha(ArquivoHid.LinhaRelatorio(tr, rel.Colecao, rel.Dados, d));
                    if (!d.Inicial)
                    {
                        resumo.Anotar(passo, "hid " + rel.Colecao.Rotulo, d.Bytes.Select(b => b.Indice));
                    }
                }
                while (leitor.Avisos.TryDequeue(out var aviso))
                {
                    arquivo.Aviso(t, aviso);
                    tela.Linha(aviso);
                    Log.Aviso("Diagnóstico HID: " + aviso);
                }

                // View + Menu segurados 2 s = sair (no Ally não há Esc).
                var segurando = abertos.Values.Any(p => SDL_GetGamepadButton((SDL_Gamepad*)p, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_BACK)
                    && SDL_GetGamepadButton((SDL_Gamepad*)p, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START));
                sairDesde = segurando ? sairDesde ?? t : null;
                if (sairDesde is { } s && t - s >= SegurarParaSairS)
                {
                    rodando = false;
                    motivo = "View + Menu segurados";
                }
                if (o.Segundos > 0 && t >= o.Segundos)
                {
                    rodando = false;
                    motivo = string.Create(CultureInfo.InvariantCulture, $"--segundos {o.Segundos}");
                }
                if (pos.Terminou && t >= RoteiroHid.Total + FecharDepoisDoFimS)
                {
                    rodando = false;
                }

                Desenhar(render, tela, pos, t);
                if (foto is not null && passo == 1)
                {
                    SDL_SetRenderScale(render, 1, 1);
                    if (FotoHud.Gravar(render, foto))
                    {
                        Log.Info($"Diagnóstico HID: foto da tela em {foto}");
                    }
                    foto = null;
                }
                SDL_RenderPresent(render);
                arquivo.Descarregar();
            }
            var fim = relogio.Elapsed.TotalSeconds;
            arquivo.Fim(fim, motivo);
            arquivo.Resumo(resumo.Linhas(RoteiroHid.Passos));
            Log.Info($"Diagnóstico HID encerrado ({motivo}): {arquivo.Caminho}");
            return (int)CodigoSaidaRunner.Ok;
        }
        finally
        {
            foreach (var p in abertos.Values)
            {
                SDL_CloseGamepad((SDL_Gamepad*)p);
            }
            if (render != null)
            {
                SDL_DestroyRenderer(render);
            }
            if (janela != null)
            {
                SDL_DestroyWindow(janela);
            }
            SDL_Quit();
        }
    }

    private static void Registrar(ArquivoHid arquivo, ResumoPassos resumo, Tela tela, int passo, double t, EventoEntrada e)
    {
        arquivo.Evento(t, e);
        tela.Linha(ArquivoHid.LinhaEvento(t, e));
        if (ChaveResumo(e) is { } chave)
        {
            resumo.Anotar(passo, chave);
        }
    }

    /// <summary>O que conta no resumo: apertos (não os soltar), eixos passando de 50% e relatórios do Raw Input.</summary>
    internal static string? ChaveResumo(EventoEntrada e)
    {
        var rotulo = EventoEntrada.Rotulos[e.Fonte];
        var aparelho = e.Aparelho.Length > 0 ? $" [{e.Aparelho}]" : "";
        return e.Fonte switch
        {
            FonteEntrada.Aparelho => null,
            FonteEntrada.HidAsus => $"{rotulo}{aparelho}",
            FonteEntrada.EixoSdl when e.Descricao.StartsWith("passou", StringComparison.Ordinal) => $"{rotulo} {e.Codigo} {e.Descricao[..e.Descricao.IndexOf('%', StringComparison.Ordinal)]}%",
            _ when e.Descricao.StartsWith("apertou", StringComparison.Ordinal) => $"{rotulo} {e.Codigo}{aparelho}",
            _ => null,
        };
    }

    /// <summary>Estado da tela: as coleções, o arquivo e as últimas linhas.</summary>
    private sealed class Tela(List<(ColecaoHid Colecao, string Situacao)> colecoes, string arquivo)
    {
        private readonly Queue<string> _linhas = new();

        public List<(ColecaoHid Colecao, string Situacao)> Colecoes { get; } = colecoes;

        public string Arquivo { get; } = arquivo;

        public IEnumerable<string> Linhas => _linhas;

        public void Linha(string texto)
        {
            if (_linhas.Count == LinhasNaTela)
            {
                _linhas.Dequeue();
            }
            _linhas.Enqueue(texto);
        }
    }

    private static void Desenhar(SDL_Renderer* r, Tela tela, PosicaoRoteiro pos, double t)
    {
        int w, h;
        SDL_GetRenderOutputSize(r, &w, &h);
        var e = Math.Clamp(w / (110f * 8), 1f, 3f); // ~110 colunas na escala base
        SDL_SetRenderScale(r, 1, 1);
        SDL_SetRenderDrawColor(r, 12, 14, 22, 255);
        SDL_RenderClear(r);

        var x = 8 * e;
        var y = 6 * e;
        Texto(r, x, ref y, e, (120, 200, 255), "Arkyn - diagnostico HID (so leitura: nada e gravado no aparelho)");
        Texto(r, x, ref y, e, (150, 150, 170), "Esc ou View + Menu por 2 s: sair. Siga os passos abaixo; o tempo anda sozinho.");
        y += 4 * e;
        if (tela.Colecoes.Count == 0)
        {
            Texto(r, x, ref y, e * 2, (255, 200, 90), "Nenhum dispositivo ASUS encontrado.");
            Texto(r, x, ref y, e, (200, 200, 210), "O teclado e o controle continuam sendo registrados no arquivo.");
        }
        else
        {
            var lendo = tela.Colecoes.Count(c => c.Situacao.StartsWith("lendo", StringComparison.Ordinal));
            Texto(r, x, ref y, e, (255, 210, 120), $"Aparelho ASUS: {tela.Colecoes.Count} colecoes HID, {lendo} sendo lidas");
            foreach (var (c, situacao) in tela.Colecoes.Take(8))
            {
                Texto(r, x + (8 * e), ref y, e, (200, 200, 210), $"{c.Rotulo} {c.Tipo} - {situacao}");
            }
        }
        y += 8 * e;

        var colunasGrandes = Math.Max(20, (int)(w / (8 * e * 2.5f)) - 4);
        if (pos.Terminou)
        {
            var falta = Math.Max(0, RoteiroHid.Total + FecharDepoisDoFimS - t);
            Texto(r, x, ref y, e * 2.5f, (140, 255, 160), "Terminado! O arquivo foi salvo.");
            Texto(r, x, ref y, e * 1.5f, (220, 220, 230), string.Create(CultureInfo.InvariantCulture, $"A janela fecha sozinha em {falta:0} s."));
        }
        else
        {
            var passo = RoteiroHid.Passos[pos.Indice];
            Texto(r, x, ref y, e * 1.5f, (255, 210, 120), $"Passo {pos.Indice + 1} de {RoteiroHid.Passos.Count}");
            foreach (var parte in Quebrar(passo.Texto, colunasGrandes))
            {
                Texto(r, x, ref y, e * 2.5f, (255, 255, 255), parte);
            }
            Texto(r, x, ref y, e * 1.5f, (140, 220, 255), string.Create(CultureInfo.InvariantCulture, $"faltam {Math.Ceiling(pos.Restante):0} s"));
            if (pos.Indice + 1 < RoteiroHid.Passos.Count)
            {
                Texto(r, x, ref y, e, (150, 150, 170), "Depois: " + RoteiroHid.Passos[pos.Indice + 1].Texto);
            }
        }
        y += 8 * e;
        Texto(r, x, ref y, e, (150, 150, 170), "Arquivo: " + tela.Arquivo);
        Texto(r, x, ref y, e, (255, 210, 120), "Ultimos eventos:");
        foreach (var l in tela.Linhas)
        {
            var hid = l.Length > 14 && l.AsSpan(10).StartsWith("hid ");
            Texto(r, x + (8 * e), ref y, e, hid ? ((byte)255, (byte)150, (byte)220) : ((byte)200, (byte)230, (byte)200), l);
        }
    }

    /// <summary>Quebra o texto em linhas de até <paramref name="colunas"/> caracteres, sem cortar palavras.</summary>
    internal static List<string> Quebrar(string texto, int colunas)
    {
        var linhas = new List<string>();
        var atual = "";
        foreach (var palavra in texto.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (atual.Length > 0 && atual.Length + 1 + palavra.Length > colunas)
            {
                linhas.Add(atual);
                atual = palavra;
            }
            else
            {
                atual = atual.Length == 0 ? palavra : atual + " " + palavra;
            }
        }
        if (atual.Length > 0)
        {
            linhas.Add(atual);
        }
        return linhas;
    }

    private static void Texto(SDL_Renderer* r, float x, ref float y, float escala, (byte R, byte G, byte B) cor, string texto)
    {
        int w, h;
        SDL_GetRenderOutputSize(r, &w, &h);
        var cabem = Math.Max(10, (int)((w - x) / (8 * escala)) - 1); // a linha inteira fica no arquivo; na tela, corta
        if (texto.Length > cabem)
        {
            texto = texto[..(cabem - 1)] + "~";
        }
        SDL_SetRenderScale(r, escala, escala);
        SDL_SetRenderDrawColor(r, cor.R, cor.G, cor.B, 255);
        SDL_RenderDebugText(r, x / escala, y / escala, TextoEntrada.Ascii(texto));
        y += 10 * escala;
    }
}

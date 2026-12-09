// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using System.Globalization;
using Arkyn.Core.Contrato;
using Arkyn.Runner.Entrada;
using SDL;
using static SDL.SDL3;

namespace Arkyn.Runner.Diagnostico.Entrada;

/// <summary>
/// <c>Arkyn.Runner --diagnostico</c> (spike T-008): uma janela que lista, com horário, cada evento de entrada que o
/// Runner consegue ver — tecla pela SDL e pelo Raw Input (com o aparelho de origem), botão, Guide e paddle de gamepad
/// pela SDL, eixos cruzando 50%, joystick não reconhecido e relatório HID da ASUS — para decidir no Ally de onde vêm
/// M1/M2 (ADR-006). Tudo vai também para o log. Sai com Esc, com View + Menu segurados 2 s ou com <c>--segundos</c>.
/// (v20, T-159) Mostra também, ao vivo, a direção que o analógico esquerdo daria como direcional
/// (<see cref="DirecionalDoAnalogico"/>), para afinar a zona morta e os setores no ROG.
/// </summary>
internal static unsafe class DiagnosticoEntrada
{
    private const float ColunasDeTexto = 120; // a escala segue a largura: ~120 colunas de 8 px
    private const int AlturaLinha = 10; // 8 px da fonte + 2, antes da escala
    private const double SegurarParaSairS = 2.0;

    public static int Rodar(bool telaCheia, double segundos)
    {
        // Gamepad mesmo sem foco: dá para testar o mapeamento global do Armoury Crate com outra janela na frente.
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
            var flags = telaCheia ? SDL_WindowFlags.SDL_WINDOW_FULLSCREEN : SDL_WindowFlags.SDL_WINDOW_RESIZABLE;
            janela = SDL_CreateWindow("Arkyn.Runner --diagnostico", 1280, 800, flags);
            render = janela == null ? null : SDL_CreateRenderer(janela, (string?)null);
            if (render == null)
            {
                Log.Erro("Janela do diagnóstico: " + SDL_GetError());
                return (int)CodigoSaidaRunner.FalhaVideoAudio;
            }
            SDL_SetRenderVSync(render, 1);

            using var raw = new MonitorRawInput();
            var lista = new ListaEventos(200);
            var toques = new Toques();
            var eixos = new FiltroEixo();
            var direcionais = new Dictionary<SDL_JoystickID, DirecionalDoAnalogico>();
            var direcional = "sem controle";
            var aparelhos = new List<string>();
            var doQuadro = new List<EventoEntrada>();
            Cabecalho(raw, aparelhos);

            var relogio = Stopwatch.StartNew();
            double? sairDesde = null;
            var rodando = true;
            while (rodando)
            {
                // SDL e Raw Input chegam por caminhos diferentes: junta os dois e ordena pelo horário.
                SDL_Event ev;
                while (SDL_PollEvent(&ev))
                {
                    var e = Traduzir(ref ev, toques, eixos, abertos, aparelhos, ref rodando);
                    if (e is not null)
                    {
                        doQuadro.Add(e);
                    }
                }
                while (raw.Eventos.TryDequeue(out var r))
                {
                    doQuadro.Add(r);
                }
                // T-159: a direção derivada do analógico esquerdo, com as mesmas histereses do jogo.
                foreach (var (id, p) in abertos)
                {
                    var d = direcionais.TryGetValue(id, out var x) ? x : direcionais[id] = new DirecionalDoAnalogico();
                    var antes = d.Atual;
                    var lx = SDL_GetGamepadAxis((SDL_Gamepad*)p, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTX);
                    var ly = SDL_GetGamepadAxis((SDL_Gamepad*)p, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTY);
                    var agoraDir = d.Atualizar(lx, ly);
                    direcional = LinhaDirecional(agoraDir, lx, ly);
                    if (agoraDir != antes)
                    {
                        doQuadro.Add(new EventoEntrada(DateTime.Now, FonteEntrada.EixoSdl, "analogico -> direcional", direcional, $"#{(uint)id}"));
                    }
                }
                foreach (var e in doQuadro.OrderBy(x => x.Hora))
                {
                    Registrar(lista, e);
                }
                doQuadro.Clear();

                // View + Menu segurados 2 s = sair (no Ally não há Esc).
                var segurando = abertos.Values.Any(p => SDL_GetGamepadButton((SDL_Gamepad*)p, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_BACK)
                    && SDL_GetGamepadButton((SDL_Gamepad*)p, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START));
                var agora = relogio.Elapsed.TotalSeconds;
                sairDesde = segurando ? sairDesde ?? agora : null;
                if (sairDesde is { } s && agora - s >= SegurarParaSairS)
                {
                    rodando = false;
                }
                if (segundos > 0 && agora >= segundos)
                {
                    rodando = false;
                }

                Desenhar(render, aparelhos, lista, raw.Erro, direcional);
            }
            Log.Info($"Diagnóstico encerrado: {lista.Total} eventos.");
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

    private static void Cabecalho(MonitorRawInput raw, List<string> aparelhos)
    {
        if (raw.Erro is not null)
        {
            Log.Aviso("Raw Input indisponível: " + raw.Erro);
        }
        Log.Info($"Raw Input: registrado {string.Join(", ", raw.Registrados)} (teclado com INPUTSINK; HID da ASUS: páginas de fornecedor/consumidor)");
        foreach (var a in raw.Aparelhos)
        {
            Log.Info("  " + a);
            aparelhos.Add(a);
        }
        var teclados = SDL_GetKeyboards();
        if (teclados is not null)
        {
            for (var i = 0; i < teclados.Count; i++)
            {
                var linha = $"sdl-teclado #{(uint)teclados[i]} {SDL_GetKeyboardNameForID(teclados[i]) ?? "?"}";
                Log.Info("  " + linha);
                aparelhos.Add(linha);
            }
            teclados.Dispose();
        }
    }

    private static void Registrar(ListaEventos lista, EventoEntrada e)
    {
        lista.Add(e);
        Log.Info("entrada " + e.Linha());
    }

    internal static EventoEntrada? Traduzir(ref SDL_Event ev, Toques toques, FiltroEixo eixos, Dictionary<SDL_JoystickID, nint> abertos, List<string> aparelhos, ref bool rodando)
    {
        var agora = DateTime.Now;
        switch ((SDL_EventType)ev.type)
        {
            case SDL_EventType.SDL_EVENT_QUIT:
                rodando = false;
                return null;

            case SDL_EventType.SDL_EVENT_KEY_DOWN or SDL_EventType.SDL_EVENT_KEY_UP:
                {
                    var k = ev.key;
                    if (k.down && k.scancode == SDL_Scancode.SDL_SCANCODE_ESCAPE)
                    {
                        rodando = false;
                    }
                    var codigo = string.Create(CultureInfo.InvariantCulture, $"{SDL_GetScancodeName(k.scancode)} sc={(int)k.scancode} raw=0x{k.raw:X2}");
                    var aparelho = SDL_GetKeyboardNameForID(k.which) ?? $"#{(uint)k.which}";
                    var chave = $"sdl:{(int)k.scancode}";
                    if (k.down)
                    {
                        return k.repeat || !toques.Apertou(chave, agora) ? null : new EventoEntrada(agora, FonteEntrada.TeclaSdl, codigo, "apertou", aparelho);
                    }
                    return new EventoEntrada(agora, FonteEntrada.TeclaSdl, codigo, Toques.Descrever(toques.Soltou(chave, agora)), aparelho);
                }

            case SDL_EventType.SDL_EVENT_GAMEPAD_ADDED:
                {
                    var id = ev.gdevice.which;
                    var pad = SDL_OpenGamepad(id);
                    if (pad == null)
                    {
                        return new EventoEntrada(agora, FonteEntrada.Aparelho, "gamepad +", "não abriu: " + SDL_GetError(), $"#{(uint)id}");
                    }
                    abertos[id] = (nint)pad;
                    var extras = new[] { SDL_GamepadButton.SDL_GAMEPAD_BUTTON_GUIDE, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_MISC1, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_PADDLE1, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_PADDLE1, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_PADDLE2, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_PADDLE2 }
                        .Where(b => SDL_GamepadHasButton(pad, b)).Select(b => SDL_GetGamepadStringForButton(b));
                    var descricao = string.Create(CultureInfo.InvariantCulture,
                        $"{SDL_GetGamepadName(pad)} · tipo {SDL_GetGamepadStringForType(SDL_GetGamepadType(pad))} · VID_{SDL_GetGamepadVendor(pad):X4} PID_{SDL_GetGamepadProduct(pad):X4} · extras: {string.Join(",", extras)}");
                    aparelhos.Add($"gamepad #{(uint)id} {descricao}");
                    Log.Info($"  caminho do gamepad #{(uint)id}: {SDL_GetGamepadPath(pad)}");
                    return new EventoEntrada(agora, FonteEntrada.Aparelho, "gamepad +", descricao, $"#{(uint)id}");
                }

            case SDL_EventType.SDL_EVENT_GAMEPAD_REMOVED:
                {
                    var id = ev.gdevice.which;
                    if (abertos.Remove(id, out var p))
                    {
                        SDL_CloseGamepad((SDL_Gamepad*)p);
                    }
                    return new EventoEntrada(agora, FonteEntrada.Aparelho, "gamepad -", "desconectou", $"#{(uint)id}");
                }

            case SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_DOWN or SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_UP:
                {
                    var b = ev.gbutton;
                    var botao = (SDL_GamepadButton)b.button;
                    var codigo = string.Create(CultureInfo.InvariantCulture, $"{SDL_GetGamepadStringForButton(botao)} ({b.button})");
                    var chave = $"pad:{(uint)b.which}:{b.button}";
                    var aparelho = $"#{(uint)b.which} {SDL_GetGamepadNameForID(b.which)}";
                    if (b.down)
                    {
                        toques.Apertou(chave, agora);
                        return new EventoEntrada(agora, FonteEntrada.BotaoSdl, codigo, "apertou", aparelho);
                    }
                    return new EventoEntrada(agora, FonteEntrada.BotaoSdl, codigo, Toques.Descrever(toques.Soltou(chave, agora)), aparelho);
                }

            case SDL_EventType.SDL_EVENT_GAMEPAD_AXIS_MOTION:
                {
                    var a = ev.gaxis;
                    var faixa = eixos.Atualizar((uint)a.which, a.axis, a.value);
                    if (faixa is null)
                    {
                        return null;
                    }
                    var nome = SDL_GetGamepadStringForAxis((SDL_GamepadAxis)a.axis);
                    var descricao = faixa switch { 1 => "passou de +50%", -1 => "passou de -50%", _ => "voltou ao centro" };
                    return new EventoEntrada(agora, FonteEntrada.EixoSdl, $"{nome} ({a.axis})", string.Create(CultureInfo.InvariantCulture, $"{descricao} ({a.value})"), $"#{(uint)a.which}");
                }

            case SDL_EventType.SDL_EVENT_JOYSTICK_ADDED when !SDL_IsGamepad(ev.jdevice.which):
                {
                    var id = ev.jdevice.which;
                    var joy = SDL_OpenJoystick(id);
                    var descricao = string.Create(CultureInfo.InvariantCulture,
                        $"{SDL_GetJoystickNameForID(id)} · VID_{SDL_GetJoystickVendorForID(id):X4} PID_{SDL_GetJoystickProductForID(id):X4} · {(joy == null ? 0 : SDL_GetNumJoystickButtons(joy))} botões (não é gamepad para a SDL)");
                    aparelhos.Add($"joystick #{(uint)id} {descricao}");
                    return new EventoEntrada(agora, FonteEntrada.Aparelho, "joystick +", descricao, $"#{(uint)id}");
                }

            case SDL_EventType.SDL_EVENT_JOYSTICK_BUTTON_DOWN or SDL_EventType.SDL_EVENT_JOYSTICK_BUTTON_UP when !SDL_IsGamepad(ev.jbutton.which):
                {
                    var j = ev.jbutton;
                    var chave = $"joy:{(uint)j.which}:{j.button}";
                    if (j.down)
                    {
                        toques.Apertou(chave, agora);
                    }
                    return new EventoEntrada(agora, FonteEntrada.JoystickSdl, $"botão {j.button}", j.down ? "apertou" : Toques.Descrever(toques.Soltou(chave, agora)), $"#{(uint)j.which}");
                }

            default:
                return null;
        }
    }

    /// <summary>(T-159) A direção derivada e o raio do analógico, para o diagnóstico (só ASCII).</summary>
    internal static string LinhaDirecional(DirecaoAnalogico d, short x, short y)
    {
        var nx = x / 32767.0;
        var ny = -y / 32767.0;
        return string.Create(CultureInfo.InvariantCulture,
            $"{DirecionalDoAnalogico.Nome(d)} (raio {Math.Sqrt((nx * nx) + (ny * ny)):0.00}, angulo {Math.Atan2(ny, nx) * 180 / Math.PI:0}; liga > {DirecionalDoAnalogico.RaioLiga:0.00}, solta < {DirecionalDoAnalogico.RaioSolta:0.00})");
    }

    private static void Desenhar(SDL_Renderer* r, List<string> aparelhos, ListaEventos lista, string? erroRaw, string direcional)
    {
        int w, h;
        SDL_GetRenderOutputSize(r, &w, &h);
        var escala = Math.Clamp(w / (ColunasDeTexto * 8), 1f, 3f);
        SDL_SetRenderScale(r, escala, escala);
        var linhas = (int)(h / escala / AlturaLinha);
        SDL_SetRenderDrawColor(r, 12, 14, 22, 255);
        SDL_RenderClear(r);

        var y = 4f;
        Texto(r, 4, ref y, 120, 200, 255, "Arkyn.Runner --diagnostico (T-008) - aperte teclas e botoes; Esc ou View+Menu 2 s sai");
        Texto(r, 4, ref y, 150, 150, 170, $"Log: {Log.Caminho}");
        if (erroRaw is not null)
        {
            Texto(r, 4, ref y, 255, 120, 120, "Raw Input indisponivel: " + erroRaw);
        }
        Texto(r, 4, ref y, 150, 255, 160, "Direcional do analogico (T-159): " + direcional);
        y += 4;
        Texto(r, 4, ref y, 255, 210, 120, "Aparelhos:");
        foreach (var a in aparelhos.TakeLast(Math.Max(4, (linhas / 3) - 4)))
        {
            Texto(r, 12, ref y, 200, 200, 210, a);
        }
        y += 4;
        Texto(r, 4, ref y, 255, 210, 120, $"Eventos ({lista.Total}), o mais novo embaixo:");
        var cabem = Math.Max(1, linhas - (int)(y / AlturaLinha) - 1);
        foreach (var e in lista.Itens.TakeLast(cabem))
        {
            var (cr, cg, cb) = e.Fonte switch
            {
                FonteEntrada.TeclaSdl or FonteEntrada.TeclaRaw => (140, 220, 255),
                FonteEntrada.BotaoSdl or FonteEntrada.EixoSdl or FonteEntrada.JoystickSdl => (150, 255, 160),
                FonteEntrada.HidAsus => (255, 150, 220),
                _ => (230, 230, 230),
            };
            Texto(r, 12, ref y, (byte)cr, (byte)cg, (byte)cb, e.Linha());
        }
        SDL_RenderPresent(r);
    }

    private static void Texto(SDL_Renderer* r, float x, ref float y, byte cr, byte cg, byte cb, string texto)
    {
        SDL_SetRenderDrawColor(r, cr, cg, cb, 255);
        SDL_RenderDebugText(r, x, y, TextoEntrada.Ascii(texto));
        y += AlturaLinha;
    }
}

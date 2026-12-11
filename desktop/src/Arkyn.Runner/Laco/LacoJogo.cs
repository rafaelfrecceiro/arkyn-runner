// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using Arkyn.Core.Contrato;
using Arkyn.Core.Contrato.Pipe;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Core.Slots;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Entrada;
using Arkyn.Runner.Hud;
using Arkyn.Runner.Libretro;
using Arkyn.Runner.Painel;
using Arkyn.Runner.Pipe;
using Arkyn.Runner.Saves;
using Arkyn.Runner.Video;
using SDL;
using static SDL.SDL3;

namespace Arkyn.Runner.Laco;

/// <summary>
/// Laço do jogo (§6.4), dos spikes ao Runner v1 da T-019. (T-147) Em partes: o <see cref="JogoCarregado"/> (núcleo, jogo
/// e saves, antes da janela), a <see cref="SessaoJogo"/> (o resto, montado das <see cref="OpcoesJogo"/>), o
/// <see cref="PassoQuadro"/> de cada volta e os modos de medição e vitrine (<see cref="ModosLaco"/>), fora da produção.
/// Uma thread faz eventos, retro_run, captura do rewind, áudio e apresentação; outra grava o <c>.srm</c>
/// (<see cref="GravadorSaves"/>).
/// F5 grava o estado em memória e F8 carrega; o M1 segurado volta no tempo (<see cref="RewindNoLaco"/>: 1× para trás,
/// mudo e com o quadro dessaturado; T-030); o M2 segurado acelera na velocidade do painel (<see cref="Aceleracao"/>,
/// N×, mudo; T-031); Esc sai. Com <c>--auto-estado</c>, grava aos 60 s e carrega aos 120 s.
/// Atalhos pelo contrato v7 (T-032/T-096, <see cref="MaquinaAtalhos"/>): com <c>--pipe</c>, o painel abre com View + Menu ou
/// F1 (padrão) e o jogo pausa até o <c>retomar</c> (T-023); View + LT ou Backspace segurados voltam no tempo e View + RT
/// ou Tab aceleram; (v7) as funções da central: salvar e carregar o slot atual, slot anterior e próximo
/// (<see cref="SavesRapidos"/>), captura (<see cref="Capturas"/>), reiniciar e sair do jogo, com as pílulas de aviso
/// (<see cref="AvisosHud"/>). O Guide é do sistema e nunca conta.
/// </summary>
internal static unsafe class LacoJogo
{
    public static int Rodar(OpcoesJogo o)
    {
        CanalPipe? canal = null;
        if (o.Pipe is not null && !Conectar(o.Pipe, out canal))
        {
            return 1;
        }

        // Troca de janelas (T-009): a janela do jogo não minimiza quando o Shell vem para a frente, e o gamepad
        // continua sendo lido em segundo plano, para o latch saber o que está apertado na volta.
        SDL_SetHint(SDL_HINT_VIDEO_MINIMIZE_ON_FOCUS_LOSS, "0");
        SDL_SetHint(SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS, "1");
        if (o.Latch)
        {
            GanchoTeclado.Instalar();
        }
        if (!SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO | SDL_InitFlags.SDL_INIT_AUDIO | SDL_InitFlags.SDL_INIT_GAMEPAD))
        {
            Log.Erro("SDL_Init: " + SDL_GetError());
            canal?.Dispose();
            return (int)CodigoSaidaRunner.FalhaVideoAudio;
        }
        using var gravador = new GravadorSaves();
        try
        {
            // Núcleo e jogo antes da janela (T-019): núcleo ausente ou ROM ruim sai com o código certo sem piscar a
            // tela cheia. A frequência vem da tela principal, onde a janela abre.
            if (JogoCarregado.Carregar(o, gravador, HzTelaPrincipal(), out var jogo) is { } codigo)
            {
                return (int)codigo;
            }
            using (jogo!)
            {
                using var sessao = new SessaoJogo(o, jogo!, canal, gravador, ModosLaco.Criar(o));
                sessao.Rodar();
            }
            return (int)CodigoSaidaRunner.Ok;
        }
        catch (NucleoInvalidoException ex)
        {
            Log.Erro(ex.Message);
            return (int)CodigoSaidaRunner.NucleoAusente;
        }
        catch (RomIlegivelException ex)
        {
            Log.Erro(ex.Message);
            return (int)CodigoSaidaRunner.RomIlegivel;
        }
        catch (FalhaMidiaException ex)
        {
            Log.Erro("Falha de vídeo/áudio: " + ex.Message);
            return (int)CodigoSaidaRunner.FalhaVideoAudio;
        }
        finally
        {
            SDL_Quit();
            canal?.Dispose();
        }
    }

    private static bool Conectar(string pipe, out CanalPipe? canal)
    {
        try
        {
            canal = CanalPipe.Conectar(pipe, TimeSpan.FromSeconds(5));
            Log.Info($"Pipe {pipe} conectado (Shell pid {canal.PidShell}).");
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            Log.Erro($"Pipe {pipe}: {ex.Message}");
            canal = null;
            return false;
        }
    }

    /// <summary>
    /// (T-104) A origem da cola de atalhos que um evento indica: tecla apertada = teclado; botão do controle (fora o
    /// Guide, que é do sistema) ou gatilho e analógico além da metade = controle. Nulo = o evento não diz nada.
    /// </summary>
    internal static OrigemEntrada? OrigemDoEvento(in SDL_Event ev) => (SDL_EventType)ev.type switch
    {
        SDL_EventType.SDL_EVENT_KEY_DOWN when !ev.key.repeat => OrigemEntrada.Teclado,
        SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_DOWN when ev.gbutton.button != (byte)SDL_GamepadButton.SDL_GAMEPAD_BUTTON_GUIDE => OrigemEntrada.Controle,
        SDL_EventType.SDL_EVENT_GAMEPAD_AXIS_MOTION when Math.Abs((int)ev.gaxis.value) > short.MaxValue / 2 => OrigemEntrada.Controle,
        _ => null,
    };

    /// <summary>
    /// Tamanho da janela fora da tela cheia: 1280×720, ou <c>ARKYN_TAMANHO_JANELA=LxA</c> (a conferência da T-104 compara
    /// as fotos do <c>ARKYN_FOTO_HUD</c> com as montagens de 1920×1080 da T-103).
    /// </summary>
    internal static (int Largura, int Altura) TamanhoJanela()
    {
        var partes = Environment.GetEnvironmentVariable("ARKYN_TAMANHO_JANELA")?.Split('x', 'X');
        return partes is [var l, var a] && int.TryParse(l, out var w) && int.TryParse(a, out var h) && w is >= 320 and <= 7680 && h is >= 240 and <= 4320
            ? (w, h)
            : (1280, 720);
    }

    /// <summary>
    /// <c>reiniciar</c> do painel (§7.2 v3) e do atalho Reiniciar o jogo (v7): <c>retro_reset</c>. (v7, ADR-019) O anel do
    /// rewind <b>fica</b>: voltar no tempo desfaz um reinício por engano. Devolve <see cref="AcaoLaco.Retomar"/>: pelo
    /// painel, o jogo volta na ordem do <c>retomar</c>.
    /// </summary>
    internal static AcaoLaco Reiniciar(Nucleo nucleo)
    {
        nucleo.Reiniciar();
        Log.Info("Jogo reiniciado (retro_reset); o anel do rewind fica (voltar no tempo desfaz).");
        return AcaoLaco.Retomar;
    }

    /// <summary>
    /// Aceites da T-023 e da T-080 (<see cref="ConferenciaQuadro"/>): o mesmo slot salvo e carregado dá o mesmo próximo
    /// quadro, e o reset dá o mesmo quadro do começo.
    /// </summary>
    internal static void ConferirQuadro(Nucleo nucleo, ComandoShell comando, AcaoLaco acao)
    {
        if (comando is ShellReiniciar)
        {
            Log.Info($"[quadro] reiniciar quadro{ConferenciaQuadro.QuadrosReinicio}={ConferenciaQuadro.ProximoQuadro(nucleo, ConferenciaQuadro.QuadrosReinicio)}");
            return;
        }
        var (verbo, slot) = comando switch
        {
            ShellSalvar s => ("salvar", s.Slot),
            ShellCarregar c => ("carregar", c.Slot),
            _ => ("", NumeroSlot.Auto),
        };
        var falhou = comando is ShellCarregar && acao != AcaoLaco.Retomar;
        Log.Info($"[quadro] {verbo} slot={slot} {(falhou ? "falhou" : "proximo=" + ConferenciaQuadro.ProximoQuadro(nucleo))}");
    }

    /// <summary>
    /// A máquina de atalhos do pedido (T-032): sem <c>controles</c> (spikes e medições), o padrão de fábrica. Teclas pelo
    /// nome da SDL (<c>F1</c>, <c>Backspace</c>); atalho que a máquina não entende fica de fora, com aviso no log.
    /// </summary>
    internal static MaquinaAtalhos CriarAtalhos(Controles? controles)
    {
        var maquina = new MaquinaAtalhos(controles ?? RegrasControles.Padrao, Scancode);
        foreach (var atalho in maquina.Ignorados)
        {
            Log.Aviso($"Atalho sem suporte nesta versão: {RegrasControles.Rotulo(atalho)}.");
        }
        return maquina;
    }

    internal static int? Scancode(string nome) => SDL_GetScancodeFromName(nome) is var t && t != SDL_Scancode.SDL_SCANCODE_UNKNOWN
        ? (int)t : null;

    /// <summary>Frequência da tela principal (0 se a SDL não souber; o <see cref="Ritmo"/> cai no relógio).</summary>
    private static double HzTelaPrincipal()
    {
        var modo = SDL_GetCurrentDisplayMode(SDL_GetPrimaryDisplay());
        return modo != null ? modo->refresh_rate : 0;
    }

    /// <summary>Chamado na thread do pipe: um evento de usuário tira o laço do <c>SDL_WaitEventTimeout</c>.</summary>
    internal static void Acordar()
    {
        var ev = new SDL_Event { type = (uint)SDL_EventType.SDL_EVENT_USER };
        SDL_PushEvent(&ev);
    }

    internal static byte[] Gravar(Nucleo nucleo)
    {
        var sw = Stopwatch.StartNew();
        var estado = nucleo.Serializar();
        Log.Info($"Estado gravado em memória: {estado.Length:N0} bytes em {sw.Elapsed.TotalMilliseconds:0.00} ms");
        return estado;
    }

    internal static void Carregar(Nucleo nucleo, byte[] estado)
    {
        var sw = Stopwatch.StartNew();
        var ok = nucleo.Desserializar(estado);
        Log.Info($"Estado carregado da memória: {(ok ? "ok" : "FALHOU")} em {sw.Elapsed.TotalMilliseconds:0.00} ms");
    }
}

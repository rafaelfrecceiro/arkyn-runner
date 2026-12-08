// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Diagnostico;
using SDL;
using static SDL.SDL3;

namespace Arkyn.Runner.Entrada;

/// <summary>
/// Gamepad da SDL3 → RetroPad (porta 0 = primeiro controle conectado). Teclado nunca chega ao núcleo (RN-03), e o
/// Guide fica de fora (é do sistema, ADR-006 v9).
/// </summary>
internal sealed unsafe class EntradaSdl : IEntradaRetroPad, IDisposable
{
    private static readonly (SDL_GamepadButton Sdl, BotaoControle Botao)[] Mapa =
    [
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH, BotaoControle.Sul),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_EAST, BotaoControle.Leste),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_WEST, BotaoControle.Oeste),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_NORTH, BotaoControle.Norte),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_BACK, BotaoControle.Voltar),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_GUIDE, BotaoControle.Guia),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START, BotaoControle.Iniciar),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_STICK, BotaoControle.AnalogicoEsquerdo),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_STICK, BotaoControle.AnalogicoDireito),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_SHOULDER, BotaoControle.OmbroEsquerdo),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_SHOULDER, BotaoControle.OmbroDireito),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_UP, BotaoControle.Cima),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_DOWN, BotaoControle.Baixo),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_LEFT, BotaoControle.Esquerda),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_RIGHT, BotaoControle.Direita),
    ];

    private readonly List<BotaoControle> _apertados = new(16);
    private SDL_Gamepad* _pad;
    private ushort _mascara;
    private short _lx, _ly, _rx, _ry;
    private bool _l2, _r2;

    /// <summary>(T-104) Há um controle aberto: antes de qualquer entrada, a cola de atalhos mostra os glifos do controle.</summary>
    public bool TemControle => _pad != null;

    public void Conectado(SDL_JoystickID id)
    {
        if (_pad != null)
        {
            return;
        }
        _pad = SDL_OpenGamepad(id);
        if (_pad != null)
        {
            Log.Info($"Controle conectado: {SDL_GetGamepadName(_pad)}");
        }
    }

    public void Desconectado(SDL_JoystickID id)
    {
        if (_pad != null && SDL_GetGamepadID(_pad) == id)
        {
            Log.Info("Controle desconectado.");
            SDL_CloseGamepad(_pad);
            _pad = null;
        }
    }

    public void Atualizar()
    {
        if (_pad == null)
        {
            _mascara = 0;
            _l2 = _r2 = false;
            _lx = _ly = _rx = _ry = 0;
            return;
        }
        _apertados.Clear();
        foreach (var (sdl, botao) in Mapa)
        {
            if (SDL_GetGamepadButton(_pad, sdl))
            {
                _apertados.Add(botao);
            }
        }
        // Gatilhos como botão, com histerese (§6.4: aperta em 50%, solta abaixo de 30%).
        _l2 = MapaRetroPad.Gatilho(_l2, SDL_GetGamepadAxis(_pad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFT_TRIGGER));
        _r2 = MapaRetroPad.Gatilho(_r2, SDL_GetGamepadAxis(_pad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHT_TRIGGER));
        _mascara = MapaRetroPad.Mascara(_apertados, _l2, _r2);
        _lx = SDL_GetGamepadAxis(_pad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTX);
        _ly = SDL_GetGamepadAxis(_pad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTY);
        _rx = SDL_GetGamepadAxis(_pad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTX);
        _ry = SDL_GetGamepadAxis(_pad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTY);
    }

    public ushort Botoes(uint porta) => porta == 0 ? _mascara : (ushort)0;

    public short Analogico(uint porta, uint indice, uint id)
    {
        if (porta != 0)
        {
            return 0;
        }
        return (indice, id) switch
        {
            (0, 0) => _lx,
            (0, 1) => _ly,
            (1, 0) => _rx,
            (1, 1) => _ry,
            _ => 0,
        };
    }

    public void Dispose()
    {
        if (_pad != null)
        {
            SDL_CloseGamepad(_pad);
            _pad = null;
        }
    }
}

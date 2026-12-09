// SPDX-License-Identifier: GPL-2.0-or-later
using System.Security.Cryptography;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Entrada;
using Arkyn.Runner.Laco;
using Arkyn.Runner.Libretro;
using Arkyn.Runner.Painel;
using SDL;
using Xunit.Abstractions;
using static SDL.SDL3;

namespace Arkyn.Runner.Tests;

/// <summary>
/// QA da 0.4.1 (Grace, T-159): o analógico esquerdo move o personagem <b>dentro do jogo</b>, com o núcleo de verdade e a
/// ROM de teste. O eixo entra por um controle virtual da SDL (<c>SDL_AttachVirtualJoystick</c>), pelo mesmo caminho do
/// controle físico: <see cref="EntradaSdl"/> → <see cref="EntradaComLatch"/> (com a <see cref="MaquinaAtalhos"/> padrão) →
/// callback de entrada do núcleo. Do mesmo estado salvo, roda N quadros com o D-pad e N com o analógico e compara o quadro
/// final: iguais = o jogo recebeu a mesma direção; diferentes do "parado" = o personagem andou.
/// Um núcleo por processo: só roda com <c>ARKYN_QA_ANALOGICO=1</c>, um teste por vez (<c>--filter</c>).
/// </summary>
public sealed unsafe class QaAnalogicoNoJogoTests(ITestOutputHelper saida)
{
    private static readonly string PastaCapturas = Environment.GetEnvironmentVariable("ARKYN_QA_CAPTURAS")
        ?? Path.Combine(Path.GetTempPath(), "Arkyn", "qa-analogico");

    private static bool Ligado => Environment.GetEnvironmentVariable("ARKYN_QA_ANALOGICO") == "1";

    private const short Max = 32767, Min = -32768, D45 = 23170;

    // Roteiros de entrada até o jogo (quadro, botão SDL apertado por 6 quadros).
    [Fact]
    public void NES_thwaite() => Provar("nes", "fceumm_libretro.dll", "thwaite.nes",
        [(240, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START), (420, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START), (600, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START)],
        ramo: Ler("ARKYN_QA_RAMO", 1200), segurar: 40);

    [Fact]
    public void SNES_shmup() => Provar("snes", "snes9x_libretro.dll", "shmup.sfc",
        [(300, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START), (480, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START), (660, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START)],
        ramo: Ler("ARKYN_QA_RAMO", 1200), segurar: 40);

    [Fact]
    public void MD_alexvsbus() => Provar("md", "genesis_plus_gx_libretro.dll", "alexvsbus.md",
        [(300, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START), (480, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START), (660, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START)],
        ramo: Ler("ARKYN_QA_RAMO", 1200), segurar: 40);

    /// <summary>PS1 com DualShock (DU-37a): o dispositivo vai à porta 1 e o eixo chega cru ao núcleo (sem virar D-pad).</summary>
    [Fact]
    public void PS1_tetrade_dualshock()
    {
        if (!Ligado || !InsumosSpike.Existem("pcsx_rearmed_libretro.dll", "TETRADE_PSX.cue"))
        {
            return;
        }
        Directory.CreateDirectory(PastaCapturas);
        var log = Path.Combine(PastaCapturas, "ps1.log");
        File.Delete(log);
        Log.Abrir(log);
        using var ctx = new Contexto(analogicoNoDirecional: false, "pcsx_rearmed_libretro.dll", "TETRADE_PSX.cue", "dualshock");
        ctx.Eixos(D45, (short)-D45);
        for (var q = 0; q < 900; q++)
        {
            ctx.Quadro();
        }
        Log.Fechar();
        var texto = File.ReadAllText(log);
        saida.WriteLine(string.Join('\n', texto.Split('\n').Where(l => l.Contains("porta 1") || l.Contains("Controle"))));
        saida.WriteLine($"Consultas de eixo pelo núcleo: {ctx.Espiao.Consultas}; com valor ≠ 0: {ctx.Espiao.ComValor}; " +
                        $"últimos lidos LX={ctx.Espiao.UltimoX} LY={ctx.Espiao.UltimoY}; direcional no D-pad: {ctx.Espiao.DirecaoNoDpad}");
        Assert.Contains("Controle na porta 1: dualshock", texto, StringComparison.OrdinalIgnoreCase);
        Assert.True(ctx.Espiao.ComValor > 0, "o núcleo não recebeu o eixo");
        Assert.Equal(D45, ctx.Espiao.UltimoX);
        Assert.False(ctx.Espiao.DirecaoNoDpad, "no PS1 o analógico não pode virar D-pad");
    }

    private void Provar(string sistema, string dll, string rom, (int Quadro, SDL_GamepadButton Botao)[] roteiro, int ramo, int segurar)
    {
        if (!Ligado || !InsumosSpike.Existem(dll, rom))
        {
            return;
        }
        Directory.CreateDirectory(PastaCapturas);
        Log.Abrir(Path.Combine(PastaCapturas, sistema + ".log"));
        using var ctx = new Contexto(analogicoNoDirecional: true, dll, rom, null);
        for (var q = 0; q < ramo; q++)
        {
            var aperto = roteiro.Where(r => q >= r.Quadro && q < r.Quadro + 6).Select(r => r.Botao).ToList();
            ctx.Botoes(aperto);
            ctx.Quadro();
        }
        ctx.Botoes([]);
        ctx.Quadro();
        var estado = ctx.Nucleo.Serializar();
        ctx.Gravar(Path.Combine(PastaCapturas, $"{sistema}-0-ramo.png"));

        var up = SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_UP;
        var down = SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_DOWN;
        var left = SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_LEFT;
        var right = SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_RIGHT;
        (string Nome, SDL_GamepadButton[] Dpad, short X, short Y)[] casos =
        [
            ("direita", [right], Max, 0),
            ("esquerda", [left], Min, 0),
            ("cima", [up], 0, Min),
            ("baixo", [down], 0, Max),
            ("cima-direita", [up, right], D45, (short)-D45),
            ("baixo-esquerda", [down, left], (short)-D45, D45),
            ("cima-esquerda", [up, left], (short)-D45, (short)-D45),
            ("baixo-direita", [down, right], D45, D45),
        ];

        string Rodar(string nome, IReadOnlyList<SDL_GamepadButton> dpad, short x, short y)
        {
            Assert.True(ctx.Nucleo.Desserializar(estado));
            ctx.Botoes(dpad);
            ctx.Eixos(x, y);
            for (var q = 0; q < segurar; q++)
            {
                ctx.Quadro();
            }
            ctx.Botoes([]);
            ctx.Eixos(0, 0);
            ctx.Gravar(Path.Combine(PastaCapturas, $"{sistema}-{nome}.png"));
            return ctx.Hash();
        }

        var parado = Rodar("parado", [], 0, 0);
        var leve = Rodar("analogico-leve-0.2", [], 6553, 0); // dentro da zona morta (0,30)
        saida.WriteLine($"{sistema}: parado {parado[..12]} · analógico a 0,2 {leve[..12]}");
        var falhas = new List<string>();
        if (leve != parado)
        {
            falhas.Add("analógico a 0,2 (zona morta) mexeu no jogo");
        }
        var porDpad = new Dictionary<string, string>();
        foreach (var (nome, dpad, x, y) in casos)
        {
            var hDpad = Rodar("dpad-" + nome, dpad, 0, 0);
            var hAnalogico = Rodar("analogico-" + nome, [], x, y);
            porDpad[nome] = hDpad;
            var andou = hDpad != parado;
            var igual = hDpad == hAnalogico;
            saida.WriteLine($"{sistema} {nome,-15} D-pad {hDpad[..12]} · analógico {hAnalogico[..12]} · igual={igual} · mexeu={andou}");
            if (!igual)
            {
                falhas.Add($"{nome}: analógico ≠ D-pad");
            }
        }
        foreach (var (diag, a, b) in new[] { ("cima-direita", "cima", "direita"), ("baixo-esquerda", "baixo", "esquerda") })
        {
            saida.WriteLine($"{sistema} diagonal {diag} ≠ {a} e ≠ {b}: {porDpad[diag] != porDpad[a] && porDpad[diag] != porDpad[b]}");
        }
        Log.Fechar();
        Assert.True(falhas.Count == 0, string.Join("; ", falhas));
    }

    private static int Ler(string nome, int padrao) =>
        int.TryParse(Environment.GetEnvironmentVariable(nome), out var v) ? v : padrao;

    /// <summary>Repassa ao <see cref="EntradaComLatch"/> e conta o que o núcleo pede de eixo.</summary>
    private sealed class Espiao(EntradaComLatch interna) : IEntradaRetroPad
    {
        public int Consultas, ComValor;
        public short UltimoX, UltimoY;
        public bool DirecaoNoDpad;

        public void Atualizar()
        {
            interna.Atualizar();
            if ((interna.Botoes(0) & 0xF0) != 0)
            {
                DirecaoNoDpad = true;
            }
        }

        public ushort Botoes(uint porta) => interna.Botoes(porta);

        public short Analogico(uint porta, uint indice, uint id)
        {
            var v = interna.Analogico(porta, indice, id);
            if (porta == 0 && indice == 0)
            {
                Consultas++;
                if (v != 0)
                {
                    ComValor++;
                }
                if (id == 0)
                {
                    UltimoX = v;
                }
                else
                {
                    UltimoY = v;
                }
            }
            return v;
        }
    }

    private sealed class Contexto : IDisposable
    {
        private readonly SDL_Joystick* _joy;
        private readonly SDL_JoystickID _id;
        private readonly EntradaSdl _sdl = new();
        public Nucleo Nucleo { get; }
        public Espiao Espiao { get; }

        public Contexto(bool analogicoNoDirecional, string dll, string rom, string? dispositivo)
        {
            Assert.True(SDL_Init(SDL_InitFlags.SDL_INIT_GAMEPAD), SDL_GetError());
            var desc = new SDL_VirtualJoystickDesc
            {
                version = (uint)sizeof(SDL_VirtualJoystickDesc),
                type = (ushort)SDL_JoystickType.SDL_JOYSTICK_TYPE_GAMEPAD,
                naxes = (ushort)SDL_GamepadAxis.SDL_GAMEPAD_AXIS_COUNT,
                nbuttons = (ushort)SDL_GamepadButton.SDL_GAMEPAD_BUTTON_COUNT,
            };
            _id = SDL_AttachVirtualJoystick(&desc);
            Assert.True(_id != 0, SDL_GetError());
            _joy = SDL_OpenJoystick(_id);
            Assert.True(_joy != null, SDL_GetError());
            Assert.True(SDL_IsGamepad(_id), "o controle virtual não é gamepad");
            _sdl.Conectado(_id);
            Assert.True(_sdl.TemControle);
            SDL_SetJoystickVirtualAxis(_joy, (int)SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFT_TRIGGER, Min);
            SDL_SetJoystickVirtualAxis(_joy, (int)SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHT_TRIGGER, Min);

            var tmp = Directory.CreateDirectory(Path.Combine(PastaCapturas, "tmp")).FullName;
            Nucleo = Nucleo.Carregar(InsumosSpike.Nucleo(dll), new ConfigNucleo(tmp, tmp, null, 60, dispositivo));
            Assert.True(Nucleo.CarregarJogo(InsumosSpike.Jogo(rom), tmp));
            var entrada = new EntradaComLatch([_sdl]) { AnalogicoNoDirecional = analogicoNoDirecional, Atalhos = LacoJogo.CriarAtalhos(null) };
            Espiao = new Espiao(entrada);
            Nucleo.Entrada = Espiao;
        }

        public void Botoes(IReadOnlyCollection<SDL_GamepadButton> apertados)
        {
            for (var b = 0; b < (int)SDL_GamepadButton.SDL_GAMEPAD_BUTTON_COUNT; b++)
            {
                SDL_SetJoystickVirtualButton(_joy, b, apertados.Contains((SDL_GamepadButton)b));
            }
        }

        public void Eixos(short x, short y)
        {
            SDL_SetJoystickVirtualAxis(_joy, (int)SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTX, x);
            SDL_SetJoystickVirtualAxis(_joy, (int)SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTY, y);
        }

        public void Quadro()
        {
            SDL_UpdateJoysticks();
            Nucleo.Rodar();
        }

        public string Hash() => Convert.ToHexString(SHA256.HashData(Nucleo.Quadro));

        public void Gravar(string caminho) =>
            QuadroPng.Gravar(caminho, Nucleo.Quadro, Nucleo.LarguraQuadro, Nucleo.AlturaQuadro, Nucleo.Formato);

        public void Dispose()
        {
            Nucleo.Dispose();
            _sdl.Dispose();
            SDL_CloseJoystick(_joy);
            SDL_DetachVirtualJoystick(_id);
            SDL_Quit();
        }
    }
}

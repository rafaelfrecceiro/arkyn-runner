// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.InteropServices;

namespace Arkyn.Runner.Video;

/// <summary>
/// (T-194) O mesmo truque da abertura do Shell (B-005): a janela fica em <i>cloak</i> no DWM enquanto aparece e recebe o
/// primeiro present, e só sai dele depois de o quadro estar composto (<c>DwmFlush</c>). Assim a janela do jogo nunca é
/// vista sem a imagem (nem branca, nem preta, nem num tamanho intermediário da tela cheia).
/// </summary>
internal static partial class JanelaDwm
{
    private const uint DwmwaCloak = 13;

    /// <summary>Liga ou desliga o cloak; falso se o DWM recusou (a janela aparece sem ele, como antes).</summary>
    public static bool Cloak(nint hwnd, bool esconder)
    {
        if (hwnd == 0)
        {
            return false;
        }
        var valor = esconder ? 1 : 0;
        return DwmSetWindowAttribute(hwnd, DwmwaCloak, ref valor, sizeof(int)) == 0;
    }

    /// <summary>Espera o DWM compor o próximo quadro (o present já feito entra nele).</summary>
    public static void EsperarComposicao() => _ = DwmFlush();

    /// <summary>Se a janela tem <c>WS_VISIBLE</c> (o teste de "carregado sem janela visível").</summary>
    public static bool Visivel(nint hwnd) => hwnd != 0 && IsWindowVisible(hwnd);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint hwnd, uint atributo, ref int valor, int tamanho);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmFlush();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint hwnd);
}

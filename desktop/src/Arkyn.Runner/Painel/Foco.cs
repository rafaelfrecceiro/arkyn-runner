// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Arkyn.Runner.Diagnostico;
using SDL;
using static SDL.SDL3;

namespace Arkyn.Runner.Painel;

/// <summary>
/// Troca de janelas com o Shell (§6.4, T-009). O Windows só deixa trazer uma janela para a frente quem já está em
/// primeiro plano ou recebeu permissão dele: ao abrir o painel, o Runner (em foco) chama
/// <c>AllowSetForegroundWindow(pidDoShell)</c>; na volta, o Shell faz o mesmo para o Runner antes do <c>retomar</c>.
/// </summary>
internal static partial class Foco
{
    public static bool PermitirPrimeiroPlano(int pid) => AllowSetForegroundWindow((uint)pid);

    /// <summary>Traz a janela para a frente e confere se ela ficou mesmo em primeiro plano.</summary>
    public static bool TrazerParaFrente(nint hwnd) => SetForegroundWindow(hwnd) && GetForegroundWindow() == hwnd;

    public static bool EmPrimeiroPlano(nint hwnd) => GetForegroundWindow() == hwnd;

    /// <summary>Pid do processo que criou o pipe (o Shell): sem argumento a mais na linha de comando.</summary>
    public static int PidDoServidor(SafeHandle pipe) =>
        GetNamedPipeServerProcessId(pipe, out var pid) ? (int)pid : throw new InvalidOperationException("GetNamedPipeServerProcessId falhou.");

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(uint dwProcessId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    /// <summary>Sobe a janela para o topo da ordem Z sem ativá-la (B-012: o jogo aparece por cima do Shell sem o foco).</summary>
    public static void ElevarSemAtivar(nint hwnd) =>
        SetWindowPos(hwnd, HwndTop, 0, 0, 0, 0, SwpNoSize | SwpNoMove | SwpNoActivate | SwpNoOwnerZOrder);

    /// <summary>
    /// Pisca o botão da barra de tarefas (B-012, regra da T-062): <c>FLASHW_TRAY | FLASHW_TIMERNOFG</c> pisca até a
    /// janela ganhar o foco; <c>ligar = false</c> para (<c>FLASHW_STOP</c>).
    /// </summary>
    public static void Piscar(nint hwnd, bool ligar)
    {
        var info = new FlashWInfo
        {
            CbSize = (uint)Marshal.SizeOf<FlashWInfo>(),
            Hwnd = hwnd,
            Flags = ligar ? FlashwTray | FlashwTimerNoFg : FlashwStop,
        };
        FlashWindowEx(ref info);
    }

    private static readonly nint HwndTop = 0;
    private const uint SwpNoSize = 0x0001, SwpNoMove = 0x0002, SwpNoActivate = 0x0010, SwpNoOwnerZOrder = 0x0200;
    private const uint FlashwStop = 0, FlashwTray = 0x2, FlashwTimerNoFg = 0xC;

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashWInfo
    {
        public uint CbSize;
        public nint Hwnd;
        public uint Flags;
        public uint Count;
        public uint Timeout;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FlashWindowEx(ref FlashWInfo info);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeServerProcessId(SafeHandle pipe, out uint serverProcessId);
}

/// <summary>A janela real do jogo para a <see cref="VoltaAoPrimeiroPlano"/> (B-012).</summary>
internal sealed class JanelaWin32(nint hwnd) : IJanelaPrimeiroPlano
{
    public bool TrazerParaFrente() => Foco.TrazerParaFrente(hwnd);

    public bool EmPrimeiroPlano() => Foco.EmPrimeiroPlano(hwnd);

    public void ElevarSemAtivar() => Foco.ElevarSemAtivar(hwnd);

    public void Piscar(bool ligar) => Foco.Piscar(hwnd, ligar);
}

/// <summary>
/// Metade "teclado" do latch: descarta todo <c>WM_KEYDOWN</c> que chega com a tecla já apertada (bit 30 do lParam).
/// Uma tecla segurada durante a troca de janela só manda repetições para o Runner, e a SDL, que zera o teclado ao
/// perder o foco, as veria como um toque novo (Esc fecharia o jogo). As teclas do Runner nunca usam repetição.
/// </summary>
internal static unsafe class GanchoTeclado
{
    private const uint WmKeyDown = 0x0100, WmSysKeyDown = 0x0104;

    private static long _descartadas;

    public static long Descartadas => Interlocked.Read(ref _descartadas);

    public static void Instalar()
    {
        SDL_SetWindowsMessageHook(&Gancho, 0);
        Log.Info("Gancho de teclado: repetições (tecla já apertada) não chegam ao Runner.");
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static SDLBool Gancho(nint dados, MSG* msg)
    {
        if ((msg->message == WmKeyDown || msg->message == WmSysKeyDown) && ((long)msg->lParam & (1L << 30)) != 0)
        {
            Interlocked.Increment(ref _descartadas);
            return false; // descarta: a SDL nunca vê
        }
        return true;
    }
}

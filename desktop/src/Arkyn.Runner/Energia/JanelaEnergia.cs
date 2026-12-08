// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.InteropServices;
using Arkyn.Runner.Diagnostico;

namespace Arkyn.Runner.Energia;

/// <summary>
/// Janela escondida que recebe os avisos de energia do Windows (§6.4): <c>RegisterPowerSettingNotification</c> com
/// <c>GUID_CONSOLE_DISPLAY_STATE</c> (tela apagando, inclusive no Modern Standby do Ally) e
/// <c>RegisterSuspendResumeNotification</c> (suspensão). É de nível superior e nunca é mostrada (também recebe o
/// broadcast de <c>PBT_APMSUSPEND</c>), sem foco nem botão na barra. Criada na thread do laço: as mensagens chegam
/// quando a fila do Windows da thread é lida (pela SDL, no <c>SDL_PollEvent</c>, ou pelo <see cref="Bombear"/>), entre
/// um quadro e outro, então o <paramref name="aoMudar"/> pode mexer no núcleo e gravar antes de devolver a mensagem ao
/// Windows.
/// </summary>
internal sealed unsafe partial class JanelaEnergia : IDisposable
{
    private const string NomeClasse = "ArkynRunnerEnergia";
    private const int GwlpUserData = -21;
    private const uint WsPopup = 0x80000000;
    private const uint WsExToolWindow = 0x00000080, WsExNoActivate = 0x08000000;
    private const uint DeviceNotifyWindowHandle = 0;
    private const uint PmRemove = 0x0001;

    private static readonly Lock Trava = new();
    private static bool _classeRegistrada;

    private readonly Action<EventoEnergia> _aoMudar;
    private readonly GCHandle _eu;
    private nint _avisoTela;
    private nint _avisoSuspensao;

    public JanelaEnergia(Action<EventoEnergia> aoMudar)
    {
        _aoMudar = aoMudar;
        var modulo = GetModuleHandleW(null);
        RegistrarClasse(modulo);
        Hwnd = CreateWindowExW(WsExToolWindow | WsExNoActivate, NomeClasse, "Arkyn energia", WsPopup, 0, 0, 0, 0, 0, 0, modulo, 0);
        if (Hwnd == 0)
        {
            throw new InvalidOperationException($"CreateWindowEx da janela de energia falhou ({Marshal.GetLastPInvokeError()}).");
        }
        _eu = GCHandle.Alloc(this);
        SetWindowLongPtrW(Hwnd, GwlpUserData, GCHandle.ToIntPtr(_eu));
        var guid = TraducaoEnergia.TelaDoConsole;
        _avisoTela = RegisterPowerSettingNotification(Hwnd, &guid, DeviceNotifyWindowHandle);
        _avisoSuspensao = RegisterSuspendResumeNotification(Hwnd, DeviceNotifyWindowHandle);
        if (_avisoTela == 0 || _avisoSuspensao == 0)
        {
            Log.Aviso($"Energia: registro incompleto (tela {_avisoTela != 0}, suspensão {_avisoSuspensao != 0}; erro {Marshal.GetLastPInvokeError()}).");
        }
    }

    /// <summary>A janela (os testes mandam <c>WM_POWERBROADCAST</c> simulados para ela).</summary>
    public nint Hwnd { get; private set; }

    public bool Registrada => _avisoTela != 0 && _avisoSuspensao != 0;

    /// <summary>
    /// Trata os avisos pendentes desta janela. Com o driver de vídeo do Windows a SDL já faz isso ao ler os eventos;
    /// com o <c>offscreen</c> (testes) ninguém lê a fila do Windows da thread, e os avisos nunca chegariam. Barato
    /// (<c>PeekMessage</c> filtrado pela janela) e chamado uma vez por volta do laço.
    /// </summary>
    public void Bombear()
    {
        Msg m;
        while (PeekMessageW(&m, Hwnd, 0, 0, PmRemove))
        {
            DispatchMessageW(&m);
        }
    }

    private static void RegistrarClasse(nint modulo)
    {
        lock (Trava)
        {
            if (_classeRegistrada)
            {
                return;
            }
            fixed (char* nome = NomeClasse)
            {
                var classe = new WndClassExW
                {
                    cbSize = (uint)sizeof(WndClassExW),
                    lpfnWndProc = &Procedimento,
                    hInstance = modulo,
                    lpszClassName = nome,
                };
                if (RegisterClassExW(&classe) == 0)
                {
                    throw new InvalidOperationException($"RegisterClassEx da janela de energia falhou ({Marshal.GetLastPInvokeError()}).");
                }
            }
            _classeRegistrada = true;
        }
    }

    [UnmanagedCallersOnly]
    private static nint Procedimento(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        if (msg != TraducaoEnergia.WmPowerBroadcast)
        {
            return DefWindowProcW(hwnd, msg, wParam, lParam);
        }
        try
        {
            var ptr = GetWindowLongPtrW(hwnd, GwlpUserData);
            if (ptr != 0 && GCHandle.FromIntPtr(ptr).Target is JanelaEnergia eu)
            {
                var ajuste = wParam == TraducaoEnergia.PbtPowerSettingChange && lParam != 0
                    ? new ReadOnlySpan<byte>((void*)lParam, 20 + (int)Math.Min(*(uint*)((byte*)lParam + 16), 64u))
                    : [];
                if (TraducaoEnergia.Traduzir(wParam, ajuste) is { } evento)
                {
                    eu._aoMudar(evento);
                }
            }
        }
        catch (Exception ex)
        {
            // Exceção não pode atravessar para o Windows (derrubaria o processo sem log).
            Log.Erro("Energia: falha ao tratar o aviso: " + ex);
        }
        return 1; // TRUE: o aviso foi tratado
    }

    public void Dispose()
    {
        if (_avisoTela != 0)
        {
            UnregisterPowerSettingNotification(_avisoTela);
            _avisoTela = 0;
        }
        if (_avisoSuspensao != 0)
        {
            UnregisterSuspendResumeNotification(_avisoSuspensao);
            _avisoSuspensao = 0;
        }
        if (Hwnd != 0)
        {
            SetWindowLongPtrW(Hwnd, GwlpUserData, 0);
            DestroyWindow(Hwnd);
            Hwnd = 0;
        }
        if (_eu.IsAllocated)
        {
            _eu.Free();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WndClassExW
    {
        public uint cbSize;
        public uint style;
        public delegate* unmanaged<nint, uint, nint, nint, nint> lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        public char* lpszMenuName;
        public char* lpszClassName;
        public nint hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public nint hwnd;
        public uint message;
        public nint wParam;
        public nint lParam;
        public uint time;
        public int x;
        public int y;
        public uint lPrivate;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PeekMessageW(Msg* msg, nint hwnd, uint min, uint max, uint remover);

    [LibraryImport("user32.dll")]
    private static partial nint DispatchMessageW(Msg* msg);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetModuleHandleW(string? nome);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial ushort RegisterClassExW(WndClassExW* classe);

    [LibraryImport("user32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowExW(uint exStyle, string classe, string titulo, uint estilo, int x, int y, int w, int h,
        nint pai, nint menu, nint instancia, nint parametro);

    [LibraryImport("user32.dll")]
    private static partial nint DefWindowProcW(nint hwnd, uint msg, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    private static partial nint SetWindowLongPtrW(nint hwnd, int indice, nint valor);

    [LibraryImport("user32.dll")]
    private static partial nint GetWindowLongPtrW(nint hwnd, int indice);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint RegisterPowerSettingNotification(nint destino, Guid* ajuste, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterPowerSettingNotification(nint aviso);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint RegisterSuspendResumeNotification(nint destino, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterSuspendResumeNotification(nint aviso);
}

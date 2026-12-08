// SPDX-License-Identifier: GPL-2.0-or-later
using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Arkyn.Runner.Diagnostico.Entrada;

/// <summary>
/// Raw Input numa thread própria, com uma janela só de mensagens (T-008). Registra:
/// <list type="bullet">
/// <item>teclado (página 0x01, uso 0x06) com <c>RIDEV_INPUTSINK</c>: chega mesmo com outra janela em foco, e traz o
/// aparelho de origem (o teclado virtual da ASUS que o Armoury Crate usa para M1/M2, ou um teclado de verdade);</item>
/// <item>as coleções HID dos aparelhos da ASUS (VID 0x0B05) que não são teclado, mouse nem gamepad: páginas de
/// fornecedor e de consumidor. As de gamepad (0x01/0x04, 0x05, 0x08) ficam com a SDL, que registra as mesmas
/// para o driver RAWINPUT dela; registrar de novo aqui roubaria os eventos do controle.</item>
/// </list>
/// Os eventos vão para uma fila que a thread da SDL esvazia a cada quadro.
/// </summary>
internal sealed unsafe class MonitorRawInput : IDisposable
{
    private const uint WmInput = 0x00FF;
    private const uint WmInputDeviceChange = 0x00FE;
    private const uint WmClose = 0x0010;
    private const uint WmDestroy = 0x0002;
    private const uint RidInput = 0x10000003;
    private const uint RidiDeviceName = 0x20000007;
    private const uint RidiDeviceInfo = 0x2000000b;
    private const uint RimTypeKeyboard = 1;
    private const uint RimTypeHid = 2;
    private const uint RidevInputSink = 0x00000100;
    private const uint RidevDevNotify = 0x00002000;
    private const ushort RiKeyBreak = 1;
    private const ushort RiKeyE0 = 2;
    private static readonly nint HwndMessage = -3;

    private static MonitorRawInput? _atual;

    private readonly Thread _thread;
    private readonly ManualResetEventSlim _pronto = new();
    private readonly Dictionary<nint, string> _nomes = [];
    private readonly Toques _toques = new();
    private nint _hwnd;

    public MonitorRawInput()
    {
        _atual = this;
        _thread = new Thread(Laco) { IsBackground = true, Name = "Arkyn.RawInput" };
        _thread.Start();
        _pronto.Wait(TimeSpan.FromSeconds(5));
    }

    public ConcurrentQueue<EventoEntrada> Eventos { get; } = new();

    /// <summary>Aparelhos HID e teclados encontrados na abertura (para a tela e o log).</summary>
    public List<string> Aparelhos { get; } = [];

    /// <summary>Coleções registradas (para o log).</summary>
    public List<string> Registrados { get; } = [];

    public string? Erro { get; private set; }

    private void Laco()
    {
        try
        {
            fixed (char* nomeClasse = "ArkynRawInput")
            {
                var wc = new WndClassEx
                {
                    CbSize = (uint)sizeof(WndClassEx),
                    LpfnWndProc = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint>)&WndProc,
                    HInstance = GetModuleHandleW(null),
                    LpszClassName = nomeClasse,
                };
                if (RegisterClassExW(&wc) == 0)
                {
                    throw new InvalidOperationException($"RegisterClassEx: {Marshal.GetLastPInvokeError()}");
                }
                _hwnd = CreateWindowExW(0, nomeClasse, null, 0, 0, 0, 0, 0, HwndMessage, 0, wc.HInstance, 0);
            }
            if (_hwnd == 0)
            {
                throw new InvalidOperationException($"CreateWindowEx: {Marshal.GetLastPInvokeError()}");
            }
            Enumerar(out var colecoesAsus);
            Registrar(colecoesAsus);
        }
        catch (Exception ex)
        {
            Erro = ex.Message;
            _pronto.Set();
            return;
        }
        _pronto.Set();

        Msg msg;
        while (GetMessageW(&msg, 0, 0, 0) > 0)
        {
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
    }

    private void Enumerar(out HashSet<(ushort Pagina, ushort Uso)> colecoesAsus)
    {
        colecoesAsus = [];
        uint n = 0;
        GetRawInputDeviceList(null, &n, (uint)sizeof(RawInputDeviceList));
        var lista = new RawInputDeviceList[n];
        fixed (RawInputDeviceList* p = lista)
        {
            n = GetRawInputDeviceList(p, &n, (uint)sizeof(RawInputDeviceList));
        }
        for (var i = 0; i < (int)n && i < lista.Length; i++)
        {
            var d = lista[i];
            if (d.DwType is not (RimTypeKeyboard or RimTypeHid))
            {
                continue;
            }
            var nome = Nome(d.HDevice);
            var info = new RidDeviceInfo { CbSize = (uint)sizeof(RidDeviceInfo) };
            var tamanho = (uint)sizeof(RidDeviceInfo);
            if (GetRawInputDeviceInfoW(d.HDevice, RidiDeviceInfo, &info, &tamanho) == unchecked((uint)-1))
            {
                continue;
            }
            if (d.DwType == RimTypeKeyboard)
            {
                Aparelhos.Add($"teclado  {TextoEntrada.NomeCurto(nome)}");
                continue;
            }
            var asus = TextoEntrada.IdHardware(nome)?.Vid == TextoEntrada.VidAsus;
            Aparelhos.Add(string.Create(CultureInfo.InvariantCulture,
                $"hid      VID_{info.Hid.DwVendorId:X4} PID_{info.Hid.DwProductId:X4} uso {info.Hid.UsUsagePage:X2}/{info.Hid.UsUsage:X2}{(asus ? " ASUS" : "")}"));
            if (asus && Interessa(info.Hid.UsUsagePage, info.Hid.UsUsage))
            {
                colecoesAsus.Add((info.Hid.UsUsagePage, info.Hid.UsUsage));
            }
        }
    }

    /// <summary>Página de fornecedor (0xFF00+) ou de consumidor (0x0C); nunca teclado, mouse ou gamepad (esses são da SDL).</summary>
    internal static bool Interessa(ushort pagina, ushort uso) =>
        pagina >= 0xFF00 || pagina == 0x0C || (pagina == 0x01 && uso is not (0x02 or 0x04 or 0x05 or 0x06 or 0x08));

    private void Registrar(HashSet<(ushort Pagina, ushort Uso)> colecoesAsus)
    {
        var lista = new List<RawInputDevice>
        {
            new() { UsUsagePage = 0x01, UsUsage = 0x06, DwFlags = RidevInputSink | RidevDevNotify, HwndTarget = _hwnd },
        };
        lista.AddRange(colecoesAsus.Select(c => new RawInputDevice { UsUsagePage = c.Pagina, UsUsage = c.Uso, DwFlags = RidevInputSink, HwndTarget = _hwnd }));
        var arr = lista.ToArray();
        fixed (RawInputDevice* p = arr)
        {
            if (RegisterRawInputDevices(p, (uint)arr.Length, (uint)sizeof(RawInputDevice)) == 0)
            {
                throw new InvalidOperationException($"RegisterRawInputDevices: {Marshal.GetLastPInvokeError()}");
            }
        }
        Registrados.AddRange(arr.Select(r => string.Create(CultureInfo.InvariantCulture, $"{r.UsUsagePage:X2}/{r.UsUsage:X2}")));
    }

    private string Nome(nint hDevice)
    {
        if (hDevice == 0)
        {
            return "";
        }
        if (_nomes.TryGetValue(hDevice, out var nome))
        {
            return nome;
        }
        uint chars = 0;
        GetRawInputDeviceInfoW(hDevice, RidiDeviceName, null, &chars);
        var buf = new char[chars + 1];
        fixed (char* p = buf)
        {
            GetRawInputDeviceInfoW(hDevice, RidiDeviceName, p, &chars);
        }
        nome = new string(buf).TrimEnd('\0');
        _nomes[hDevice] = nome;
        return nome;
    }

    private void Entrada(nint hRawInput)
    {
        uint tamanho = 0;
        GetRawInputData(hRawInput, RidInput, null, &tamanho, (uint)sizeof(RawInputHeader));
        if (tamanho == 0)
        {
            return;
        }
        var buf = stackalloc byte[(int)tamanho];
        if (GetRawInputData(hRawInput, RidInput, buf, &tamanho, (uint)sizeof(RawInputHeader)) != tamanho)
        {
            return;
        }
        var cab = (RawInputHeader*)buf;
        var corpo = buf + sizeof(RawInputHeader);
        var agora = DateTime.Now;
        var aparelho = TextoEntrada.NomeCurto(Nome(cab->HDevice));
        if (cab->DwType == RimTypeKeyboard)
        {
            var k = (RawKeyboard*)corpo;
            if (k->VKey == 0xFF)
            {
                return; // parte de uma sequência de escape, sem tecla própria
            }
            var codigo = string.Create(CultureInfo.InvariantCulture, $"{TextoEntrada.NomeVk(k->VKey)} 0x{k->VKey:X2}");
            var scan = string.Create(CultureInfo.InvariantCulture, $"scan {((k->Flags & RiKeyE0) != 0 ? "E0 " : "")}0x{k->MakeCode:X2}");
            var chave = $"raw:{cab->HDevice}:{k->VKey}";
            if ((k->Flags & RiKeyBreak) == 0)
            {
                if (_toques.Apertou(chave, agora))
                {
                    Eventos.Enqueue(new EventoEntrada(agora, FonteEntrada.TeclaRaw, codigo, $"apertou ({scan})", aparelho));
                }
            }
            else
            {
                Eventos.Enqueue(new EventoEntrada(agora, FonteEntrada.TeclaRaw, codigo, $"{Toques.Descrever(_toques.Soltou(chave, agora))} ({scan})", aparelho));
            }
        }
        else if (cab->DwType == RimTypeHid)
        {
            var tam = *(uint*)corpo;
            var qtd = *(uint*)(corpo + 4);
            var dados = new ReadOnlySpan<byte>(corpo + 8, (int)Math.Min(tam * qtd, tamanho - (uint)sizeof(RawInputHeader) - 8));
            Eventos.Enqueue(new EventoEntrada(agora, FonteEntrada.HidAsus, string.Create(CultureInfo.InvariantCulture, $"{tam} bytes x{qtd}"), TextoEntrada.Hex(dados), aparelho));
        }
    }

    private void AparelhoMudou(nint wParam, nint hDevice)
    {
        var chegou = wParam == 1;
        var nome = chegou ? Nome(hDevice) : _nomes.GetValueOrDefault(hDevice, "");
        Eventos.Enqueue(new EventoEntrada(DateTime.Now, FonteEntrada.Aparelho, chegou ? "teclado-raw +" : "teclado-raw -", chegou ? "conectou" : "desconectou", TextoEntrada.NomeCurto(nome)));
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        try
        {
            switch (msg)
            {
                case WmInput:
                    _atual?.Entrada(lParam);
                    break; // e ainda chama o DefWindowProc, como a documentação pede
                case WmInputDeviceChange:
                    _atual?.AparelhoMudou(wParam, lParam);
                    return 0;
                case WmClose:
                    DestroyWindow(hwnd);
                    return 0;
                case WmDestroy:
                    PostQuitMessage(0);
                    return 0;
            }
        }
        catch
        {
            // diagnóstico nunca derruba o processo
        }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        if (_hwnd != 0)
        {
            PostMessageW(_hwnd, WmClose, 0, 0);
            _thread.Join(1000);
        }
        _pronto.Dispose();
        _atual = null;
    }

    // ---------- Win32 ----------

    [StructLayout(LayoutKind.Sequential)]
    private struct WndClassEx
    {
        public uint CbSize;
        public uint Style;
        public nint LpfnWndProc;
        public int CbClsExtra;
        public int CbWndExtra;
        public nint HInstance;
        public nint HIcon;
        public nint HCursor;
        public nint HbrBackground;
        public char* LpszMenuName;
        public char* LpszClassName;
        public nint HIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public nint Hwnd;
        public uint Message;
        public nint WParam;
        public nint LParam;
        public uint Time;
        public int X;
        public int Y;
        public uint LPrivate;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice
    {
        public ushort UsUsagePage;
        public ushort UsUsage;
        public uint DwFlags;
        public nint HwndTarget;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDeviceList
    {
        public nint HDevice;
        public uint DwType;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputHeader
    {
        public uint DwType;
        public uint DwSize;
        public nint HDevice;
        public nint WParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawKeyboard
    {
        public ushort MakeCode;
        public ushort Flags;
        public ushort Reserved;
        public ushort VKey;
        public uint Message;
        public uint ExtraInformation;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RidDeviceInfoHid
    {
        public uint DwVendorId;
        public uint DwProductId;
        public uint DwVersionNumber;
        public ushort UsUsagePage;
        public ushort UsUsage;
    }

    /// <summary>RID_DEVICE_INFO: cabeçalho + união de 24 bytes (aqui só o ramo HID é lido).</summary>
    [StructLayout(LayoutKind.Explicit, Size = 32)]
    private struct RidDeviceInfo
    {
        [FieldOffset(0)] public uint CbSize;
        [FieldOffset(4)] public uint DwType;
        [FieldOffset(8)] public RidDeviceInfoHid Hid;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandleW(string? nome);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern ushort RegisterClassExW(WndClassEx* wc);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint CreateWindowExW(uint exStyle, char* classe, char* titulo, uint estilo, int x, int y, int w, int h, nint pai, nint menu, nint instancia, nint param);

    [DllImport("user32.dll")]
    private static extern int GetMessageW(Msg* msg, nint hwnd, uint min, uint max);

    [DllImport("user32.dll")]
    private static extern int TranslateMessage(Msg* msg);

    [DllImport("user32.dll")]
    private static extern nint DispatchMessageW(Msg* msg);

    [DllImport("user32.dll")]
    private static extern nint DefWindowProcW(nint hwnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern int PostMessageW(nint hwnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern int DestroyWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int codigo);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int RegisterRawInputDevices(RawInputDevice* lista, uint n, uint tamanho);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputDeviceList(RawInputDeviceList* lista, uint* n, uint tamanho);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputDeviceInfoW(nint hDevice, uint comando, void* dados, uint* tamanho);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputData(nint hRawInput, uint comando, void* dados, uint* tamanho, uint tamanhoCabecalho);
}

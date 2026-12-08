// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Arkyn.Runner.Diagnostico.Hid;

/// <summary>
/// Win32 do diagnóstico HID (T-091, ADR-018): só enumerar, consultar e ler. De propósito, este arquivo não declara
/// nenhuma função que mande dados ao aparelho, e o acesso pedido ao abrir é <see cref="AcessoLeitura"/> ou
/// <see cref="SemAcesso"/>. Um teste confere no código-fonte da pasta que nenhuma chamada de escrita aparece.
/// </summary>
internal static unsafe partial class NativoHid
{
    /// <summary>Só consulta (atributos, capacidades, nome): não lê relatórios e abre até teclado e mouse.</summary>
    public const uint SemAcesso = 0;

    /// <summary>GENERIC_READ: o identificador aberto não aceita escrita.</summary>
    public const uint AcessoLeitura = 0x80000000;

    /// <summary>FILE_SHARE_READ | FILE_SHARE_WRITE: o Armoury Crate, a SDL e o Windows seguem usando o aparelho.</summary>
    public const uint Compartilhado = 0x1 | 0x2;

    private const uint AbrirExistente = 3; // OPEN_EXISTING
    private const uint Sobreposto = 0x40000000; // FILE_FLAG_OVERLAPPED (leitura assíncrona, cancelável)
    private const uint DigcfPresent = 0x2;
    private const uint DigcfDeviceInterface = 0x10;
    private const int HidpStatusSuccess = 0x00110000;

    [StructLayout(LayoutKind.Sequential)]
    public struct Atributos
    {
        public uint Size;
        public ushort VendorId;
        public ushort ProductId;
        public ushort VersionNumber;
    }

    /// <summary>HIDP_CAPS (64 bytes).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Capacidades
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        public fixed ushort Reserved[17];
        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DadosInterface
    {
        public uint CbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public nint Reserved;
    }

    /// <summary>Caminhos (<c>\\?\HID#VID_...</c>) de todas as coleções HID presentes.</summary>
    public static List<string> Caminhos()
    {
        var lista = new List<string>();
        Guid guid;
        HidD_GetHidGuid(&guid);
        var conjunto = SetupDiGetClassDevsW(&guid, null, 0, DigcfPresent | DigcfDeviceInterface);
        if (conjunto == -1)
        {
            return lista;
        }
        try
        {
            for (uint i = 0; ; i++)
            {
                var d = new DadosInterface { CbSize = (uint)sizeof(DadosInterface) };
                if (!SetupDiEnumDeviceInterfaces(conjunto, null, &guid, i, &d))
                {
                    break;
                }
                uint necessario = 0;
                SetupDiGetDeviceInterfaceDetailW(conjunto, &d, null, 0, &necessario, null);
                if (necessario < 8)
                {
                    continue;
                }
                var buf = (byte*)NativeMemory.Alloc(necessario);
                try
                {
                    // SP_DEVICE_INTERFACE_DETAIL_DATA_W: cbSize é o tamanho da parte fixa (8 em 64 bits), e o caminho vem logo depois.
                    *(uint*)buf = IntPtr.Size == 8 ? 8u : 6u;
                    if (SetupDiGetDeviceInterfaceDetailW(conjunto, &d, buf, necessario, &necessario, null))
                    {
                        lista.Add(new string((char*)(buf + 4)));
                    }
                }
                finally
                {
                    NativeMemory.Free(buf);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(conjunto);
        }
        return lista;
    }

    /// <summary>Abre em modo compartilhado; com <see cref="AcessoLeitura"/>, assíncrono (para cancelar a leitura).</summary>
    public static SafeFileHandle Abrir(string caminho, uint acesso)
    {
        if (acesso is not (SemAcesso or AcessoLeitura))
        {
            throw new ArgumentOutOfRangeException(nameof(acesso), "O diagnóstico HID só consulta ou lê.");
        }
        return CreateFileW(caminho, acesso, Compartilhado, 0, AbrirExistente, acesso == AcessoLeitura ? Sobreposto : 0, 0);
    }

    /// <summary>VID/PID, página e uso, tamanhos dos relatórios e o nome do produto (se o aparelho disser).</summary>
    public static bool Consultar(SafeFileHandle h, out Atributos atributos, out Capacidades caps, out string? produto)
    {
        atributos = new Atributos { Size = (uint)sizeof(Atributos) };
        caps = default;
        produto = null;
        fixed (Atributos* pa = &atributos)
        {
            if (!HidD_GetAttributes(h, pa))
            {
                return false;
            }
        }
        nint preparado;
        if (!HidD_GetPreparsedData(h, &preparado))
        {
            return false;
        }
        try
        {
            fixed (Capacidades* pc = &caps)
            {
                if (HidP_GetCaps(preparado, pc) != HidpStatusSuccess)
                {
                    return false;
                }
            }
        }
        finally
        {
            HidD_FreePreparsedData(preparado);
        }
        var nome = stackalloc char[128];
        if (HidD_GetProductString(h, nome, 254)) // 127 caracteres: o último fica para o terminador
        {
            nome[127] = '\0';
            var texto = new string(nome).Trim();
            produto = texto.Length > 0 ? texto : null;
        }
        return true;
    }

    [LibraryImport("hid.dll")]
    private static partial void HidD_GetHidGuid(Guid* guid);

    [LibraryImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool HidD_GetAttributes(SafeFileHandle h, Atributos* atributos);

    [LibraryImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool HidD_GetPreparsedData(SafeFileHandle h, nint* preparado);

    [LibraryImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool HidD_FreePreparsedData(nint preparado);

    [LibraryImport("hid.dll")]
    private static partial int HidP_GetCaps(nint preparado, Capacidades* caps);

    [LibraryImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool HidD_GetProductString(SafeFileHandle h, char* buffer, uint bytes);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    private static partial nint SetupDiGetClassDevsW(Guid* classe, char* enumerador, nint janela, uint flags);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiEnumDeviceInterfaces(nint conjunto, void* info, Guid* classe, uint indice, DadosInterface* dados);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiGetDeviceInterfaceDetailW(nint conjunto, DadosInterface* dados, void* detalhe, uint tamanho, uint* necessario, void* info);

    [LibraryImport("setupapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiDestroyDeviceInfoList(nint conjunto);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFileW(string caminho, uint acesso, uint compartilhamento, nint seguranca, uint criacao, uint flags, nint modelo);
}

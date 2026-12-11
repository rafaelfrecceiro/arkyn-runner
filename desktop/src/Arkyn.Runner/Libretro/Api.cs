// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.InteropServices;

namespace Arkyn.Runner.Libretro;

// Tradução mínima da libretro.h (API v1) usada pelo Runner. Só o que o host chama ou responde.

internal static class Retro
{
    public const uint VersaoApi = 1;

    public const uint DispositivoJoypad = 1;
    public const uint DispositivoAnalogico = 5;

    public const uint MemoriaSaveRam = 0;

    // Botões do RetroPad (RETRO_DEVICE_ID_JOYPAD_*).
    public const uint B = 0, Y = 1, Select = 2, Start = 3, Cima = 4, Baixo = 5, Esquerda = 6, Direita = 7;
    public const uint A = 8, X = 9, L = 10, R = 11, L2 = 12, R2 = 13, L3 = 14, R3 = 15;
    public const uint Mascara = 256; // RETRO_DEVICE_ID_JOYPAD_MASK (com GET_INPUT_BITMASKS)

    public const uint Experimental = 0x10000;

    public const uint IdiomaPortuguesBrasil = 7; // RETRO_LANGUAGE_PORTUGUESE_BRAZIL
}

internal enum FormatoPixel
{
    Rgb1555 = 0, // padrão da API quando o núcleo não pede outro
    Xrgb8888 = 1,
    Rgb565 = 2,
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RetroSystemInfo
{
    public byte* LibraryName;
    public byte* LibraryVersion;
    public byte* ValidExtensions;
    public byte NeedFullpath;
    public byte BlockExtract;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RetroGameGeometry
{
    public uint BaseWidth;
    public uint BaseHeight;
    public uint MaxWidth;
    public uint MaxHeight;
    public float AspectRatio;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RetroSystemTiming
{
    public double Fps;
    public double SampleRate;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RetroSystemAvInfo
{
    public RetroGameGeometry Geometry;
    public RetroSystemTiming Timing;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RetroGameInfo
{
    public byte* Path;
    public void* Data;
    public nuint Size;
    public byte* Meta;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RetroVariable
{
    public byte* Key;
    public byte* Value;
}

/// <summary><c>retro_controller_description</c>: um tipo de controle que o núcleo aceita numa porta.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RetroControllerDescription
{
    public byte* Desc;
    public uint Id;
}

/// <summary><c>retro_controller_info</c> (<c>SET_CONTROLLER_INFO</c>): os tipos de uma porta.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RetroControllerInfo
{
    public RetroControllerDescription* Types;
    public uint NumTypes;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RetroMessage
{
    public byte* Msg;
    public uint Frames;
}

/// <summary>
/// <c>retro_disk_control_callback</c> (<c>SET_DISK_CONTROL_INTERFACE</c>): as 7 funções de troca de disco. O
/// <c>bool</c> da libretro.h é 1 byte (<c>stdbool</c>).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RetroDiskControlCallback
{
    public delegate* unmanaged[Cdecl]<byte, byte> SetEjectState;
    public delegate* unmanaged[Cdecl]<byte> GetEjectState;
    public delegate* unmanaged[Cdecl]<uint> GetImageIndex;
    public delegate* unmanaged[Cdecl]<uint, byte> SetImageIndex;
    public delegate* unmanaged[Cdecl]<uint> GetNumImages;
    public delegate* unmanaged[Cdecl]<uint, RetroGameInfo*, byte> ReplaceImageIndex;
    public delegate* unmanaged[Cdecl]<byte> AddImageIndex;
}

/// <summary>
/// <c>retro_disk_control_ext_callback</c> (<c>SET_DISK_CONTROL_EXT_INTERFACE</c>, depois de o host responder 1 ao
/// <c>GET_DISK_CONTROL_INTERFACE_VERSION</c>): as 7 da antiga, na mesma ordem, mais disco inicial, caminho e rótulo.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RetroDiskControlExtCallback
{
    public RetroDiskControlCallback Basica;
    public delegate* unmanaged[Cdecl]<uint, byte*, byte> SetInitialImage;
    public delegate* unmanaged[Cdecl]<uint, byte*, nuint, byte> GetImagePath;
    public delegate* unmanaged[Cdecl]<uint, byte*, nuint, byte> GetImageLabel;
}

/// <summary>Nomes dos comandos de ambiente, para o relatório de quais cada núcleo pediu.</summary>
internal static class ComandosAmbiente
{
    public const uint GetOverscan = 2, GetCanDupe = 3, SetMessage = 6, Shutdown = 7, SetPerformanceLevel = 8;
    public const uint GetSystemDirectory = 9, SetPixelFormat = 10, SetInputDescriptors = 11, SetKeyboardCallback = 12;
    public const uint SetDiskControlInterface = 13, SetHwRender = 14, GetVariable = 15, SetVariables = 16;
    public const uint GetVariableUpdate = 17, SetSupportNoGame = 18, GetLibretroPath = 19, SetFrameTimeCallback = 21;
    public const uint SetAudioCallback = 22, GetRumbleInterface = 23, GetInputDeviceCapabilities = 24;
    public const uint GetSensorInterface = 25, GetCameraInterface = 26, GetLogInterface = 27, GetPerfInterface = 28;
    public const uint GetLocationInterface = 29, GetCoreAssetsDirectory = 30, GetSaveDirectory = 31;
    public const uint SetSystemAvInfo = 32, SetProcAddressCallback = 33, SetSubsystemInfo = 34, SetControllerInfo = 35;
    public const uint SetMemoryMaps = 36, SetGeometry = 37, GetUsername = 38, GetLanguage = 39;
    public const uint GetCurrentSoftwareFramebuffer = 40, GetHwRenderInterface = 41, SetSupportAchievements = 42;
    public const uint SetSerializationQuirks = 44, GetVfsInterface = 45, GetLedInterface = 46, GetAudioVideoEnable = 47;
    public const uint GetMidiInterface = 48, GetFastforwarding = 49, GetTargetRefreshRate = 50, GetInputBitmasks = 51;
    public const uint GetCoreOptionsVersion = 52, SetCoreOptions = 53, SetCoreOptionsIntl = 54, SetCoreOptionsDisplay = 55;
    public const uint GetPreferredHwRender = 56, GetDiskControlInterfaceVersion = 57, SetDiskControlExtInterface = 58;
    public const uint GetMessageInterfaceVersion = 59, SetMessageExt = 60, GetInputMaxUsers = 61;
    public const uint SetAudioBufferStatusCallback = 62, SetMinimumAudioLatency = 63, SetFastforwardingOverride = 64;
    public const uint SetContentInfoOverride = 65, GetGameInfoExt = 66, SetCoreOptionsV2 = 67, SetCoreOptionsV2Intl = 68;
    public const uint SetCoreOptionsUpdateDisplayCallback = 69, SetVariable = 70, GetThrottleState = 71;
    public const uint GetSavestateContext = 72, GetHwRenderContextNegotiationInterfaceSupport = 73, GetJitCapable = 74;
    public const uint GetMicrophoneInterface = 75, GetDevicePower = 77, SetNetpacketInterface = 78;
    public const uint GetPlaylistDirectory = 79, GetFileBrowserStartDirectory = 80, GetTargetSampleRate = 81;
    public const uint GetNetplayClientIndex = 82, ExecMemAlloc = 83, ExecMemFree = 84, GetAudioSampleBatchFloat = 85;
    public const uint GetMemoryStatus = 86;
    public const uint SetHwSharedContext = 44 | Retro.Experimental;

    private static readonly Dictionary<uint, string> Nomes = typeof(ComandosAmbiente)
        .GetFields()
        .Where(f => f.IsLiteral && f.FieldType == typeof(uint))
        .ToDictionary(f => (uint)f.GetRawConstantValue()!, f => ParaNomeLibretro(f.Name));

    public static string Nome(uint comando)
    {
        if (Nomes.TryGetValue(comando, out var nome))
        {
            return nome;
        }
        var limpo = comando & ~Retro.Experimental;
        return Nomes.TryGetValue(limpo, out nome) ? nome : $"DESCONHECIDO_{limpo}";
    }

    // GetCanDupe -> GET_CAN_DUPE
    private static string ParaNomeLibretro(string pascal)
    {
        var sb = new System.Text.StringBuilder();
        for (var i = 0; i < pascal.Length; i++)
        {
            if (i > 0 && char.IsUpper(pascal[i]) && !char.IsUpper(pascal[i - 1]))
            {
                sb.Append('_');
            }
            sb.Append(char.ToUpperInvariant(pascal[i]));
        }
        return sb.ToString();
    }
}

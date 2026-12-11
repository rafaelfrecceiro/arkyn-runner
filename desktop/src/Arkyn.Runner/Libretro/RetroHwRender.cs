// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.InteropServices;

namespace Arkyn.Runner.Libretro;

internal enum ContextoHw : uint
{
    OpenGl = 1,
    OpenGlCore = 3,
}

/// <summary>ABI de retro_hw_render_callback (libretro.h).</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RetroHwRender
{
    public ContextoHw Tipo;
    public delegate* unmanaged[Cdecl]<void> Reset;
    public delegate* unmanaged[Cdecl]<nuint> Framebuffer;
    public delegate* unmanaged[Cdecl]<byte*, nint> Endereco;
    public byte Profundidade;
    public byte Stencil;
    public byte OrigemEmbaixo;
    public uint VersaoMaior;
    public uint VersaoMenor;
    public byte CacheContexto;
    public delegate* unmanaged[Cdecl]<void> Destruir;
    public byte Debug;
}

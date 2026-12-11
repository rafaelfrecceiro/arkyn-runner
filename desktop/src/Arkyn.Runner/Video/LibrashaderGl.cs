// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.InteropServices;

namespace Arkyn.Runner.Video;

/// <summary>Bindings do backend OpenGL da librashader.</summary>
internal sealed unsafe partial class Librashader
{
    public nint CriarCadeiaGl(ref nint preset, nint carregador, ushort versaoGlsl)
    {
        var criar = (delegate* unmanaged<nint*, nint, OpcoesGl*, nint*, nint>)Exportada("libra_gl_filter_chain_create");
        nint cadeia;
        var opcoes = new OpcoesGl { Versao = VersaoApi, VersaoGlsl = versaoGlsl };
        fixed (nint* p = &preset)
        {
            Conferir(criar(p, carregador, &opcoes, &cadeia), "libra_gl_filter_chain_create");
        }
        return cadeia;
    }

    public void QuadroGl(ref nint cadeia, ulong numero, ImagemGl entrada, ImagemGl saida)
    {
        var quadro = (delegate* unmanaged<nint*, nuint, ImagemGl, ImagemGl, Viewport*, float*, void*, nint>)Exportada("libra_gl_filter_chain_frame");
        var viewport = new Viewport { Largura = saida.Largura, Altura = saida.Altura };
        fixed (nint* c = &cadeia)
        {
            Conferir(quadro(c, (nuint)numero, entrada, saida, &viewport, null, null), "libra_gl_filter_chain_frame");
        }
    }

    public void LiberarCadeiaGl(ref nint cadeia)
    {
        var liberar = (delegate* unmanaged<nint*, nint>)Exportada("libra_gl_filter_chain_free");
        fixed (nint* c = &cadeia)
        {
            liberar(c);
        }
    }
}

/// <summary><c>libra_image_gl_t</c>: nome da textura, formato interno do GL e tamanho.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct ImagemGl
{
    public uint Textura;
    public uint Formato;
    public uint Largura;
    public uint Altura;
}

/// <summary><c>filter_chain_gl_opt_t</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct OpcoesGl
{
    public nuint Versao;
    public ushort VersaoGlsl;
    public byte UsarDsa;
    public byte SemMipmaps;
    public byte SemCache;
}

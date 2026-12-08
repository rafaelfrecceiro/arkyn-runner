// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.InteropServices;
using Arkyn.Runner.Libretro;

namespace Arkyn.Runner.Tests;

public class FormatoCTests
{
    [Fact]
    public void Formata_inteiros_hex_e_texto_como_o_printf()
    {
        var texto = Marshal.StringToCoTaskMemUTF8("LIBBET");
        var curto = Marshal.StringToCoTaskMemUTF8("ab");
        try
        {
            var r = FormatoC.Formatar("[Gambatte] %s: %d bancos, 0x%04X, %u%%, %5s|", [texto, -2, 0xAB, 100, curto]);
            Assert.Equal("[Gambatte] LIBBET: -2 bancos, 0x00AB, 100%,    ab|", r);
        }
        finally
        {
            Marshal.FreeCoTaskMem(texto);
            Marshal.FreeCoTaskMem(curto);
        }
    }

    [Fact]
    public void Respeita_LLP64_e_tamanhos_de_64_bits()
    {
        // %ld no Windows é 32 bits: o slot de 64 bits é truncado; %lld e %zu leem o slot inteiro.
        var r = FormatoC.Formatar("%ld %lld %zu", [unchecked((nint)0x1_0000_0005), unchecked((nint)0x1_0000_0005), unchecked((nint)12345678901)]);

        Assert.Equal("5 4294967301 12345678901", r);
    }

    [Fact]
    public void Double_vem_pelos_bits_do_slot()
    {
        var r = FormatoC.Formatar("%.2f fps", [(nint)BitConverter.DoubleToInt64Bits(59.7275)]);

        Assert.Equal("59.73 fps", r);
    }

    [Fact]
    public void Texto_nulo_e_argumento_faltando_nao_quebram()
    {
        Assert.Equal("(null) 0", FormatoC.Formatar("%s %d", [0]));
    }
}

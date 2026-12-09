// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.InteropServices;

namespace Arkyn.Runner.Libretro;

/// <summary>Troca de disco de um jogo (O2-E6b): o núcleo de verdade ou o falso do modo de teste do pipe.</summary>
internal interface IControleDiscos
{
    /// <summary>Quantos discos o núcleo carregou (do <c>.m3u</c>); 1 num jogo de um disco só.</summary>
    int Total { get; }

    /// <summary>Índice do disco na bandeja (0 até <see cref="Total"/> - 1).</summary>
    int Atual { get; }

    /// <summary>Ejeta, põe o disco <paramref name="indice"/> e fecha a bandeja. Falso = o núcleo recusou.</summary>
    bool Trocar(int indice);

    /// <summary>Rótulo que o núcleo dá ao disco (só na interface estendida), ou nulo.</summary>
    string? Rotulo(int indice);
}

/// <summary>
/// A interface de discos do libretro (§7.1 v9): a estendida (<c>SET_DISK_CONTROL_EXT_INTERFACE</c>), que o núcleo
/// registra quando o host responde 1 ao <c>GET_DISK_CONTROL_INTERFACE_VERSION</c>, ou a antiga
/// (<c>SET_DISK_CONTROL_INTERFACE</c>) como reserva. As funções são copiadas no registro (o núcleo pode reaproveitar a
/// struct) e chamadas só na thread do laço, como o resto do núcleo (§6.4).
/// </summary>
internal sealed unsafe class ControleDiscosLibretro : IControleDiscos
{
    private const int TamanhoRotulo = 512;

    private readonly RetroDiskControlCallback _f;
    private readonly delegate* unmanaged[Cdecl]<uint, byte*, nuint, byte> _rotulo;

    private ControleDiscosLibretro(RetroDiskControlCallback f, delegate* unmanaged[Cdecl]<uint, byte*, nuint, byte> rotulo, bool estendida)
    {
        _f = f;
        _rotulo = rotulo;
        Estendida = estendida;
    }

    /// <summary>Verdadeiro com a interface estendida; falso com a antiga.</summary>
    public bool Estendida { get; }

    /// <summary>A interface antiga; nulo se faltar alguma das funções que a troca usa.</summary>
    public static ControleDiscosLibretro? DeBasica(RetroDiskControlCallback* f) =>
        f is not null && Completa(*f) ? new ControleDiscosLibretro(*f, null, estendida: false) : null;

    /// <summary>A interface estendida; nulo se faltar alguma das funções que a troca usa.</summary>
    public static ControleDiscosLibretro? DeEstendida(RetroDiskControlExtCallback* f) =>
        f is not null && Completa(f->Basica) ? new ControleDiscosLibretro(f->Basica, f->GetImageLabel, estendida: true) : null;

    public int Total => (int)Math.Min(_f.GetNumImages(), int.MaxValue);

    public int Atual => (int)Math.Min(_f.GetImageIndex(), int.MaxValue);

    public bool Trocar(int indice)
    {
        if (indice < 0 || indice >= Total)
        {
            return false;
        }
        if (_f.GetEjectState() == 0 && _f.SetEjectState(1) == 0)
        {
            return false;
        }
        var trocou = _f.SetImageIndex((uint)indice) != 0;
        // A bandeja fecha mesmo se o índice foi recusado: o jogo segue no disco de antes.
        var fechou = _f.SetEjectState(0) != 0;
        return trocou && fechou;
    }

    public string? Rotulo(int indice)
    {
        if (_rotulo is null || indice < 0)
        {
            return null;
        }
        var buffer = stackalloc byte[TamanhoRotulo];
        buffer[0] = 0;
        if (_rotulo((uint)indice, buffer, TamanhoRotulo) == 0)
        {
            return null;
        }
        buffer[TamanhoRotulo - 1] = 0;
        var texto = Marshal.PtrToStringUTF8((nint)buffer)?.Trim();
        return string.IsNullOrEmpty(texto) ? null : texto;
    }

    private static bool Completa(RetroDiskControlCallback f) =>
        f.SetEjectState is not null && f.GetEjectState is not null && f.GetImageIndex is not null
        && f.SetImageIndex is not null && f.GetNumImages is not null;
}

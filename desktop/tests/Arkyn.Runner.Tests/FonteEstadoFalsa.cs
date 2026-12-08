// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Saves;

namespace Arkyn.Runner.Tests;

/// <summary>Núcleo falso para os testes de slots: o estado é o que o teste mandar.</summary>
internal sealed class FonteEstadoFalsa : IFonteEstado
{
    public byte[]? Estado { get; set; } = [7, 7];
    public bool Aceita { get; set; } = true;
    public byte[]? Desserializado { get; private set; }

    public byte[]? Serializar() => Estado?.ToArray();

    public bool Desserializar(ReadOnlySpan<byte> estado)
    {
        Desserializado = estado.ToArray();
        return Aceita;
    }

    public Func<byte[]> CapturarPng() => () => [0x89, 0x50, 0x4E, 0x47];
}

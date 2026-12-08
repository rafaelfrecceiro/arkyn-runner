// SPDX-License-Identifier: GPL-2.0-or-later
using System.Globalization;
using System.Runtime.InteropServices;

namespace Arkyn.Runner.Laco;

/// <summary>Memória do Runner num instante (§15.2: Runner inteiro ≤ 700 MB), em bytes.</summary>
/// <param name="Privada">Memória privada comprometida (o que o processo realmente reservou para si).</param>
/// <param name="ConjuntoTrabalho">Conjunto de trabalho (o que está na RAM agora, inclui DLLs compartilhadas).</param>
/// <param name="PicoPrivada">Maior memória privada da vida do processo (contado pelo Windows).</param>
/// <param name="PicoConjuntoTrabalho">Maior conjunto de trabalho da vida do processo.</param>
internal readonly partial record struct MemoriaProcesso(long Privada, long ConjuntoTrabalho, long PicoPrivada, long PicoConjuntoTrabalho)
{
    private const double Mb = 1024 * 1024;

    /// <summary>Lê do próprio processo (<c>K32GetProcessMemoryInfo</c>, ~µs). Zeros se o Windows recusar.</summary>
    public static unsafe MemoriaProcesso Ler()
    {
        var c = new Contadores { Cb = (uint)sizeof(Contadores) };
        if (!K32GetProcessMemoryInfo(-1, &c, c.Cb))
        {
            return default;
        }
        return new MemoriaProcesso((long)c.PrivateUsage, (long)c.WorkingSetSize, (long)c.PeakPagefileUsage, (long)c.PeakWorkingSetSize);
    }

    /// <summary>Trecho da linha de 1 s do log.</summary>
    public string Linha() => string.Create(CultureInfo.InvariantCulture, $"mem=priv {Privada / Mb:0}MB/ws {ConjuntoTrabalho / Mb:0}MB");

    public string Resumo() => string.Create(CultureInfo.InvariantCulture,
        $"Memória do Runner: privada {Privada / Mb:0} MB (pico {PicoPrivada / Mb:0} MB) · conjunto de trabalho {ConjuntoTrabalho / Mb:0} MB (pico {PicoConjuntoTrabalho / Mb:0} MB)");

    [StructLayout(LayoutKind.Sequential)]
    private struct Contadores
    {
        public uint Cb;
        public uint PageFaultCount;
        public nuint PeakWorkingSetSize;
        public nuint WorkingSetSize;
        public nuint QuotaPeakPagedPoolUsage;
        public nuint QuotaPagedPoolUsage;
        public nuint QuotaPeakNonPagedPoolUsage;
        public nuint QuotaNonPagedPoolUsage;
        public nuint PagefileUsage;
        public nuint PeakPagefileUsage;
        public nuint PrivateUsage;
    }

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool K32GetProcessMemoryInfo(nint processo, Contadores* contadores, uint tamanho);
}

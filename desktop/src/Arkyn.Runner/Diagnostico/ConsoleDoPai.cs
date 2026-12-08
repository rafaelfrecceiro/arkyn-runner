// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.InteropServices;

namespace Arkyn.Runner.Diagnostico;

/// <summary>
/// O Runner é <c>WinExe</c> desde a T-019 (o Shell lança sem console piscando). Saída redirecionada (testes,
/// <c>| Out-Null</c> dos scripts) continua funcionando sozinha; rodado à mão num terminal, ele se anexa ao console
/// de quem chamou, para o log e o <c>--diagnostico</c> aparecerem ali. Lançado pelo Shell, não há console e nada muda.
/// </summary>
internal static partial class ConsoleDoPai
{
    private const int SaidaPadrao = -11; // STD_OUTPUT_HANDLE
    private const uint ProcessoPai = unchecked((uint)-1); // ATTACH_PARENT_PROCESS

    public static void Anexar()
    {
        var h = GetStdHandle(SaidaPadrao);
        if (h != 0 && h != -1)
        {
            if (Console.IsOutputRedirected)
            {
                // Redirecionada (testes, scripts): UTF-8 sem BOM, em vez da página OEM, para os acentos chegarem.
                Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false)) { AutoFlush = true });
            }
            return;
        }
        if (AttachConsole(ProcessoPai))
        {
            var saida = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
            Console.SetOut(saida);
            Console.SetError(saida);
        }
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint GetStdHandle(int nStdHandle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(uint dwProcessId);
}

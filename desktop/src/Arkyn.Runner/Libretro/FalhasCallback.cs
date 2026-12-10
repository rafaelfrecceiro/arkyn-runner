// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Diagnostico;

namespace Arkyn.Runner.Libretro;

/// <summary>Os callbacks do núcleo protegidos por <see cref="FalhasCallback"/>.</summary>
internal enum CallbackNucleo
{
    Video,
    AudioAmostra,
    AudioLote,
    EntradaPoll,
    EntradaEstado,
}

/// <summary>
/// (T-147, A-12) Exceção gerenciada num callback <c>UnmanagedCallersOnly</c> do núcleo não pode atravessar para o código
/// nativo: seria FailFast do processo, sem a causa no log. Os callbacks de vídeo, áudio e entrada pegam a exceção, passam
/// por aqui e devolvem neutro (o quadro anterior fica, o som some, o botão vale 0), e o jogo segue.
/// A 1ª falha de cada callback vai inteira para o log; as seguintes só contam (um núcleo que falha a cada quadro não
/// enche o disco nem pesa no laço), e o resumo da sessão diz quantas foram.
/// </summary>
internal static class FalhasCallback
{
    private static readonly long[] Contagem = new long[Enum.GetValues<CallbackNucleo>().Length];

    /// <summary>Chamado no <c>catch</c> do callback; nunca lança.</summary>
    public static void Registrar(CallbackNucleo callback, Exception ex)
    {
        try
        {
            if (Interlocked.Increment(ref Contagem[(int)callback]) == 1)
            {
                Log.Erro($"Callback de {Nome(callback)} do núcleo lançou exceção; devolvido neutro e o jogo segue (as próximas só contam): {ex}");
            }
        }
        catch
        {
            // o registro da falha também não pode derrubar o jogo
        }
    }

    public static long Vezes(CallbackNucleo callback) => Interlocked.Read(ref Contagem[(int)callback]);

    /// <summary>Uma linha por callback que falhou nesta sessão (nada se nenhum falhou).</summary>
    public static void Resumo()
    {
        foreach (var callback in Enum.GetValues<CallbackNucleo>())
        {
            if (Vezes(callback) is var n and > 0)
            {
                Log.Aviso($"Callback de {Nome(callback)} do núcleo: {n} falha(s) nesta sessão.");
            }
        }
    }

    internal static string Nome(CallbackNucleo callback) => callback switch
    {
        CallbackNucleo.Video => "vídeo",
        CallbackNucleo.AudioAmostra => "áudio (amostra)",
        CallbackNucleo.AudioLote => "áudio (lote)",
        CallbackNucleo.EntradaPoll => "entrada (poll)",
        _ => "entrada (estado)",
    };

    /// <summary>Só para os testes.</summary>
    internal static void Zerar() => Array.Clear(Contagem);
}

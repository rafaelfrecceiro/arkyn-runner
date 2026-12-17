// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Audio;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Entrada;
using Arkyn.Runner.Libretro;
using Arkyn.Runner.Painel;

namespace Arkyn.Runner.Laco;

/// <summary>O núcleo libretro visto pelo <see cref="PassoQuadro"/>.</summary>
internal sealed class NucleoNoPasso(Nucleo nucleo, Action? depoisDoQuadro = null) : INucleoPasso
{
    public void Rodar()
    {
        nucleo.Rodar();
        depoisDoQuadro?.Invoke();
    }

    public ReadOnlySpan<short> Audio => nucleo.Audio;

    public void DescartarAudio() => nucleo.DescartarAudio();
}

/// <summary>(v28, T-224) O turbo no <see cref="PassoQuadro"/>: um quadro do núcleo a cada <c>retro_run</c> de jogo.</summary>
internal sealed class TurboNoPasso(Turbo turbo) : IAntesDoRetroRun
{
    public void AntesDoRetroRun() => turbo.Avancar();
}

/// <summary>A fila da SDL vista pelo <see cref="PassoQuadro"/>, com a rampa de som ↔ silêncio (<see cref="TransicaoAudio"/>, T-031).</summary>
internal sealed class AudioNoPasso(AudioSdl audio, TransicaoAudio transicao, int amostrasPorQuadro) : ISaidaAudioPasso
{
    public void Som(ReadOnlySpan<short> amostras) => audio.Enviar(transicao.Som(amostras));

    public void Silencio() => audio.Enviar(transicao.Silencio(amostrasPorQuadro));
}

/// <summary>
/// O rewind no <see cref="PassoQuadro"/>: segurado, troca o núcleo no quadro de relógio (<see cref="IVoltaNoTempo"/>);
/// solto, captura depois de cada quadro de relógio (<see cref="IObservadorQuadro"/>, §6.4).
/// </summary>
internal sealed class RewindNoPasso(RewindNoLaco rewind, INucleoRewind nucleoRewind, Nucleo nucleo) : IVoltaNoTempo, IObservadorQuadro
{
    public bool Voltando => rewind.Voltando;

    public void Voltar()
    {
        rewind.Voltar(nucleoRewind);
        if (rewind.TomarChegadaNaMarca() && ConferenciaQuadro.Ligada)
        {
            Log.Info($"[quadro] marca-de-antes quadro={ConferenciaQuadro.QuadroAtual(nucleo)}"); // T-134
        }
    }

    public void DepoisDoQuadro(int quadrosJogo) => rewind.QuadroDeRelogio(nucleoRewind, quadrosJogo);
}

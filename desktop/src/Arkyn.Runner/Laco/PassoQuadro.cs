// SPDX-License-Identifier: GPL-2.0-or-later
namespace Arkyn.Runner.Laco;

/// <summary>Uma volta do laço medida pelo ritmo: o relógio, os quadros de relógio, a velocidade e os quadros de jogo rodados.</summary>
/// <param name="Agora">Segundos do relógio do laço no começo da volta (depois da entrada).</param>
/// <param name="Dt">Segundos desde a volta anterior.</param>
/// <param name="QuadrosRelogio">Quadros de relógio desta volta (o ritmo de 1×, <see cref="Ritmo.Avancar"/>).</param>
/// <param name="Velocidade">N <c>retro_run</c> por quadro de relógio (1 = normal).</param>
/// <param name="QuadrosJogo">Quadros de jogo rodados (preenchido pelo passo; 0 no rewind).</param>
internal readonly record struct VoltaPasso(double Agora, double Dt, int QuadrosRelogio, int Velocidade, int QuadrosJogo = 0);

/// <summary>O núcleo visto pelo passo (o <see cref="Libretro.Nucleo"/> de verdade ou um falso nos testes).</summary>
internal interface INucleoPasso
{
    /// <summary>Um <c>retro_run</c>.</summary>
    void Rodar();

    /// <summary>O som que o último <see cref="Rodar"/> produziu (pares estéreo).</summary>
    ReadOnlySpan<short> Audio { get; }

    void DescartarAudio();
}

/// <summary>A fila de áudio vista pelo passo: som do núcleo ou silêncio de um quadro, sem estalo na troca (§6.4).</summary>
internal interface ISaidaAudioPasso
{
    void Som(ReadOnlySpan<short> amostras);

    /// <summary>Um quadro de silêncio (rewind e aceleração são mudos, §6.4).</summary>
    void Silencio();
}

/// <summary>Etapa de entrada: o controle lido e os atalhos tratados. Verdadeiro = a volta para aqui (o painel abriu ou o jogo vai sair).</summary>
internal interface IEtapaEntrada
{
    /// <summary>Antes do núcleo, a cada volta: no rewind o núcleo não chama o <c>input_poll</c>, e soltar o atalho precisa ser visto.</summary>
    bool AntesDoNucleo();

    /// <summary>Depois do núcleo: o atalho visto no <c>input_poll</c> age aqui, fora do <c>retro_run</c>.</summary>
    bool DepoisDoNucleo();
}

/// <summary>O ritmo do passo: mede a volta (relógio, quadros de relógio e velocidade) e conta os quadros de jogo rodados.</summary>
internal interface IRitmoPasso
{
    VoltaPasso Medir();

    void Contar(in VoltaPasso volta);
}

/// <summary>
/// Ponto de extensão: troca o núcleo num quadro de relógio. Hoje é o rewind segurado (1× para trás, mudo, §6.4).
/// </summary>
internal interface IVoltaNoTempo
{
    bool Voltando { get; }

    /// <summary>Um passo para trás: desempilha, carrega e roda 1 quadro mudo para ter imagem.</summary>
    void Voltar();
}

/// <summary>
/// Ponto de extensão: observa cada quadro de relógio depois do núcleo e do áudio. Hoje é a captura do rewind; o anel do
/// clipe (0.6) e as conquistas (0.7) entram aqui, sem mexer no laço.
/// </summary>
internal interface IObservadorQuadro
{
    /// <param name="quadrosJogo">Quadros de jogo rodados neste quadro de relógio (a velocidade).</param>
    void DepoisDoQuadro(int quadrosJogo);
}

/// <summary>
/// (v28, T-224) Ponto de extensão: um <c>retro_run</c> de jogo vai começar. Hoje é o turbo (a fase anda um quadro do
/// núcleo, §6.4 "Turbo"); o quadro mudo do rewind (<see cref="IVoltaNoTempo.Voltar"/>) não passa aqui.
/// </summary>
internal interface IAntesDoRetroRun
{
    void AntesDoRetroRun();
}

/// <summary>Observa a volta inteira depois dos quadros e antes do vídeo (controle da fila de áudio, medição, log, <c>.srm</c>).</summary>
internal interface IObservadorVolta
{
    void DepoisDosQuadros(in VoltaPasso volta);
}

/// <summary>
/// Ponto de extensão do pipeline de vídeo (0.5, ADR-020): monta o quadro (dessaturar, HUD) e apresenta (bloqueia no
/// vsync). O pipeline v2 e o librashader entram atrás desta etapa.
/// </summary>
internal interface IEtapaVideo
{
    void Apresentar(in VoltaPasso volta);
}

/// <summary>
/// (T-147) Uma volta do laço do jogo, na ordem fixa: <b>entrada</b> (controle e atalhos) → ritmo → para cada quadro de
/// relógio: <b>núcleo</b> (N <c>retro_run</c>, com o <b>áudio</b> de cada um na fila a 1×; acelerado, um quadro de
/// silêncio) → <b>captura</b> (<see cref="IObservadorQuadro"/>) → atalhos vistos no <c>input_poll</c> → observadores da
/// volta (controle da fila de áudio, medição) → <b>vídeo</b>. No rewind segurado, o quadro de relógio volta no tempo e
/// manda silêncio, sem núcleo nem captura. Sem SDL nem núcleo de verdade: a ordem tem teste próprio.
/// </summary>
internal sealed class PassoQuadro(IEtapaEntrada entrada, IRitmoPasso ritmo, INucleoPasso nucleo, ISaidaAudioPasso audio, IEtapaVideo video)
{
    /// <summary>O que troca o núcleo no quadro de relógio (o rewind segurado); nulo = sem rewind.</summary>
    public IVoltaNoTempo? Volta { get; init; }

    /// <summary>Observadores de cada quadro de relógio, nesta ordem (a captura do rewind; o clipe e as conquistas depois).</summary>
    public IReadOnlyList<IObservadorQuadro> Observadores { get; init; } = [];

    /// <summary>(v28, T-224) Chamados antes de cada <c>retro_run</c> de jogo (o turbo), nunca no rewind.</summary>
    public IReadOnlyList<IAntesDoRetroRun> AntesDeCadaRetroRun { get; init; } = [];

    /// <summary>Observadores da volta, nesta ordem, antes do vídeo.</summary>
    public IReadOnlyList<IObservadorVolta> ObservadoresVolta { get; init; } = [];

    /// <summary>Uma volta. Falso = a entrada interrompeu (painel abriu ou o jogo vai sair): a volta não apresenta.</summary>
    public bool Executar()
    {
        if (entrada.AntesDoNucleo())
        {
            return false;
        }
        var volta = ritmo.Medir();
        volta = volta with { QuadrosJogo = RodarQuadros(volta.QuadrosRelogio, volta.Velocidade) };
        ritmo.Contar(volta);
        if (entrada.DepoisDoNucleo())
        {
            return false;
        }
        foreach (var o in ObservadoresVolta)
        {
            o.DepoisDosQuadros(volta);
        }
        video.Apresentar(volta);
        return true;
    }

    /// <summary>Os quadros de relógio da volta: devolve os quadros de jogo rodados (0 no rewind).</summary>
    private int RodarQuadros(int quadrosRelogio, int velocidade)
    {
        var quadrosJogo = 0;
        for (var i = 0; i < quadrosRelogio; i++)
        {
            if (Volta is { Voltando: true })
            {
                Volta.Voltar();
                audio.Silencio(); // §6.4: rewind mudo
                continue;
            }
            for (var v = 0; v < velocidade; v++)
            {
                foreach (var a in AntesDeCadaRetroRun)
                {
                    a.AntesDoRetroRun();
                }
                nucleo.Rodar();
                if (velocidade == 1)
                {
                    audio.Som(nucleo.Audio);
                }
                nucleo.DescartarAudio();
            }
            quadrosJogo += velocidade;
            if (velocidade > 1)
            {
                audio.Silencio(); // §6.4: o áudio acelerado é descartado
            }
            foreach (var o in Observadores)
            {
                o.DepoisDoQuadro(velocidade);
            }
        }
        return quadrosJogo;
    }
}

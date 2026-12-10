// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using Arkyn.Core.Contrato.Pipe;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Libretro;
using Arkyn.Runner.Painel;
using SDL;
using static SDL.SDL3;

namespace Arkyn.Runner.Laco;

/// <summary>A saída da sessão: auto-save, <c>.srm</c>, o <c>fim</c> ao Shell e o resumo no log.</summary>
internal sealed partial class SessaoJogo
{
    private void Encerrar()
    {
        var gravar = PodeGravar;
        if (gravar)
        {
            // Saída: auto-save (RN-02) e .srm vão para o disco antes do fim (o Shell só conta a sessão como encerrada
            // depois deles).
            if (Slots is { Repositorio.Quantidade: > 0 })
            {
                _ = Slots.SalvarAuto();
            }
            Sram?.Gravar(Nucleo.Memoria(Retro.MemoriaSaveRam));
            if (!_gravador.Esvaziar(TimeSpan.FromSeconds(5)))
            {
                Log.Erro("O auto-save e o .srm não terminaram de gravar em 5 s.");
            }
        }
        else
        {
            // v12 (T-194): saiu antes do mostrar (o cancelar): nada vai para a pasta de saves, nem os salvos do núcleo.
            _jogo.SemGravar = true;
            Log.Info("Saída antes do mostrar da abertura: sem auto-save, sem .srm e sem salvos do núcleo.");
        }
        if (_canal is not null)
        {
            // v12: o último quadro "como na tela" e a área vão no fim, para a saída "Janela" da UI (ADR-027).
            var quadro = gravar ? _painel?.GravarQuadro() : null;
            // Quem está na frente dá a vez (§7.2 v2): o Shell volta para a frente quando o jogo fecha (T-022).
            Foco.PermitirPrimeiroPlano(_canal.PidShell);
            _canal.Enviar(new RunnerFim((long)Relogio.Elapsed.TotalSeconds, MotivoEncerramento.Saiu, quadro?.Nome, quadro?.Area));
            if (_saiuPeloAtalho && quadro is not null)
            {
                EsperarFrenteDoShell();
            }
        }
        TerminarAceleracao(); // sessão toda acelerada, ou o M2 ainda segurado
        Rewind?.Terminar(Anterior); // o M1 ainda segurado
        Resumo();
    }

    // O Shell vira a janela da frente assim que compõe o quadro congelado. Se o foco mudar por outro motivo,
    // o pipe fechar ou o Shell não estiver pronto no prazo, a saída segue.
    private unsafe void EsperarFrenteDoShell()
    {
        var hwnd = _video.Hwnd;
        if (_canal is not { } canal || hwnd == 0)
        {
            return;
        }

        var inicio = Stopwatch.GetTimestamp();
        var prazo = TimeSpan.FromSeconds(1);
        while (!canal.Fechado && Foco.EmPrimeiroPlano(hwnd) && Stopwatch.GetElapsedTime(inicio) < prazo)
        {
            SDL_Event evento;
            SDL_WaitEventTimeout(&evento, 10);
        }
    }

    private void Resumo()
    {
        Log.Info("---- Resumo ----");
        var velocidade = _modos.ResumoVelocidade ?? $"1x (M2 = {VelocidadePainel}x)";
        Log.Info($"Núcleo {Nucleo.NomeNucleo} {Nucleo.VersaoNucleo} · tela {_video.HzTela:0.###} Hz · ritmo {(_ritmo.Sincronizado ? $"sincronizado (N={_ritmo.VsyncsPorQuadro})" : "relógio")} · velocidade {velocidade} · quadros repetidos (dupe) {Nucleo.QuadrosRepetidos}");
        foreach (var linha in _stats.Resumo(Relogio.Elapsed.TotalSeconds - AquecimentoS, _audio.Faltas, _audio.MsFaltando))
        {
            Log.Info(linha);
        }
        Log.Info($"Trabalho por volta, sem a espera do vsync (ms): {_trabalho.Resumo("0.00")} · p99 {_trabalho.P(99):0.00} · voltas acima do período: {_trabalho.AcimaDe(_periodoMs)}");
        Rewind?.Resumo();
        FalhasCallback.Resumo(); // T-147 (A-12): callbacks do núcleo que lançaram nesta sessão
        Log.Info(MemoriaProcesso.Ler().Resumo());
        Relatorio.Ambiente(Nucleo);
    }
}

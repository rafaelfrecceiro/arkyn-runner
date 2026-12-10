// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using Arkyn.Core.Contrato.Pipe;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Video;

namespace Arkyn.Runner.Laco;

/// <summary>
/// (v12, T-194, ADR-027) A abertura sem emenda: <c>carregado</c> com a janela escondida e o 1º quadro pronto, espera do
/// <c>mostrar</c> (só batimento, eventos e silêncio na fila de áudio; nada gravado) e a troca: a janela aparece em cloak
/// já com a captura da WebView no 1º present, sai do cloak depois de composta, o Runner se traz para a frente, o
/// <c>pronto</c> vai ao Shell e o jogo começa por baixo da imagem, que some em <c>fusaoMs</c>.
/// </summary>
internal sealed partial class SessaoJogo
{
    /// <summary>Verdadeiro = o <c>mostrar</c> chegou e a janela está à vista; falso = sair sem ter mostrado (nada gravado).</summary>
    private bool EsperarMostrar(AberturaJogo abertura)
    {
        var canal = _canal!;
        abertura.Carregou();
        canal.Enviar(new RunnerCarregado());
        Log.Info($"[abertura] carregado t={Stopwatch.GetTimestamp()} janelaVisivel={JanelaDwm.Visivel(_video.Hwnd)} fusaoMs={abertura.FusaoMs}");
        var espera = Stopwatch.StartNew();
        var proximoBatimento = 2.0;
        while (true)
        {
            TratarEventos();
            if (!_rodando)
            {
                Log.Info("[abertura] a janela fechou antes do mostrar: saindo sem gravar.");
                return false;
            }
            _energia.Parado(); // os avisos do Windows seguem sendo lidos; antes do mostrar, a energia não grava
            while (canal.TentarLer(out var comando))
            {
                switch (AberturaJogo.Classificar(comando))
                {
                    case ComandoAntesDeMostrar.Mostrar:
                        Mostrar(abertura, (ShellMostrar)comando);
                        return true;
                    case ComandoAntesDeMostrar.Sair:
                        Log.Info("[abertura] sair antes do mostrar: o jogo não começou, nada gravado fora do tmp.");
                        return false;
                    default:
                        Log.Erro($"[abertura] comando {comando.GetType().Name} antes do mostrar: ignorado (§7.2 v12).");
                        break;
                }
            }
            if (canal.Fechado)
            {
                Log.Aviso("[abertura] o Shell fechou o pipe antes do mostrar: saindo sem gravar.");
                return false;
            }
            if (espera.Elapsed.TotalSeconds >= proximoBatimento)
            {
                canal.Enviar(new RunnerBatimento(0)); // o vigia do Shell conta desde o carregado (§7.1 v12)
                proximoBatimento += 2.0;
            }
            EsperarPausado();
        }
    }

    /// <summary>A troca (§7.2 <c>mostrar</c>): imagem, janela à vista em cloak, 1º present, frente, latch e <c>pronto</c>.</summary>
    private void Mostrar(AberturaJogo abertura, ShellMostrar mostrar)
    {
        var recebido = Stopwatch.GetTimestamp();
        _video.DefinirAbertura(ImagemAbertura.Ler(_o.PastaTmp, mostrar.Imagem));
        _video.Revelar();
        _video.Apresentar(Nucleo); // 1º present à vista: só a imagem (opacidade 1) por cima do 1º quadro
        _video.ConcluirRevelacao();
        var apresentado = Stopwatch.GetTimestamp();
        abertura.Mostrou(0.0); // o relógio do laço começa logo depois, do zero
        _painel!.Mostrado(0.0);
        _painel.Pronto($"{Nucleo.NomeNucleo} {Nucleo.VersaoNucleo}");
        _prontoEnviado = true;
        Log.Info($"[abertura] mostrado imagem={mostrar.Imagem ?? "(preto)"} recebido={recebido} apresentado={apresentado} " +
            $"ms={(apresentado - recebido) * 1000.0 / Stopwatch.Frequency:0.0}");
    }

    /// <summary>A cada present da fusão: a opacidade da imagem; no fim, solta a textura.</summary>
    private void AtualizarAbertura(double agora)
    {
        if (_abertura is null || _video.AlfaAbertura <= 0f)
        {
            return;
        }
        var alfa = _abertura.Alfa(agora);
        if (alfa > 0f)
        {
            _video.AlfaAbertura = alfa;
            return;
        }
        _video.SoltarAbertura();
        Log.Info($"[abertura] fusão concluída aos {agora * 1000:0} ms do mostrar.");
    }
}

// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using Arkyn.Core.Contrato.Pipe;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Core.Slots;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Entrada;
using Arkyn.Runner.Hud;
using Arkyn.Runner.Libretro;
using Arkyn.Runner.Painel;
using Arkyn.Runner.Pipe;
using SDL;
using static SDL.SDL3;

namespace Arkyn.Runner.Laco;

/// <summary>Uma volta do laço em volta do passo: eventos da SDL, pipe do Shell, pausas e atalhos (§6.4).</summary>
internal sealed unsafe partial class SessaoJogo
{
    private long _faltasNoAperto;
    private bool _avisouSemRewind;
    private bool _prontoEnviado;
    private double _proximoBatimento = 2.0;

    /// <summary>
    /// Uma volta: eventos da SDL; com o Shell, o pipe (painel aberto = pausado por trás dele); tela apagada ou
    /// suspensão = pausado; senão, o <see cref="PassoQuadro"/>.
    /// </summary>
    private void Volta()
    {
        TratarEventos();
        _conquistas?.Atualizar();
        if (_canal is { } canal && _painel is { } painel && _tratador is { } tratador && TratarPipe(canal, painel, tratador))
        {
            return;
        }
        if (_energia.Parado()) // tela apagada ou suspenso (T-034): parado como no painel, com o batimento acima
        {
            Anterior = EsperarPausado();
            return;
        }
        _passo.Executar();
    }

    private void TratarEventos()
    {
        SDL_Event ev;
        while (SDL_PollEvent(&ev))
        {
            if (LacoJogo.OrigemDoEvento(ev) is { } origem)
            {
                Hud.Origem.Recebeu(origem); // a cola mostra os glifos da última entrada (T-104)
            }
            switch ((SDL_EventType)ev.type)
            {
                case SDL_EventType.SDL_EVENT_QUIT:
                    _rodando = false;
                    break;
                case SDL_EventType.SDL_EVENT_GAMEPAD_ADDED:
                    _entradaSdl.Conectado(ev.gdevice.which);
                    break;
                case SDL_EventType.SDL_EVENT_GAMEPAD_REMOVED:
                    _entradaSdl.Desconectado(ev.gdevice.which);
                    break;
                case SDL_EventType.SDL_EVENT_KEY_DOWN when !ev.key.repeat && _painel is { Aberto: true }:
                    break; // painel aberto: o Runner não age (as teclas são da UI)
                case SDL_EventType.SDL_EVENT_KEY_DOWN when !ev.key.repeat && _atalhos.Tecla((int)ev.key.scancode, true, AgoraS()):
                    break; // tecla de atalho (F1, Backspace, Tab no padrão): só do Arkyn, a máquina decide (§6.4)
                case SDL_EventType.SDL_EVENT_KEY_DOWN when !ev.key.repeat:
                    TeclaDoRunner(ev.key.scancode);
                    break;
                case SDL_EventType.SDL_EVENT_KEY_UP:
                    _atalhos.Tecla((int)ev.key.scancode, false, AgoraS());
                    _tecladoJogo?.Soltar((int)ev.key.scancode);
                    break;
                case SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST:
                    _tecladoJogo?.Limpar();
                    break;
            }
        }
    }

    /// <summary>Esc sai; F5 grava o estado em memória e F8 carrega.</summary>
    private void TeclaDoRunner(SDL_Scancode tecla)
    {
        switch (tecla)
        {
            case SDL_Scancode.SDL_SCANCODE_ESCAPE:
                _rodando = false;
                break;
            case SDL_Scancode.SDL_SCANCODE_F5:
                Estado = LacoJogo.Gravar(Nucleo);
                break;
            case SDL_Scancode.SDL_SCANCODE_F8:
                if (Estado is not null)
                {
                    LacoJogo.Carregar(Nucleo, Estado);
                }
                break;
            default:
                _tecladoJogo?.Apertar((int)tecla);
                break;
        }
    }

    /// <summary>Comandos do Shell, batimento e o painel. Verdadeiro = o painel está aberto (a volta para aqui, pausada).</summary>
    private bool TratarPipe(CanalPipe canal, SessaoPainel painel, TratadorComandos tratador)
    {
        while (canal.TentarLer(out var comando))
        {
            TratarComando(comando, painel, tratador);
        }
        if (canal.Fechado)
        {
            Log.Aviso("O Shell fechou o pipe: saindo.");
            _rodando = false;
        }
        if (Relogio.Elapsed.TotalSeconds >= _proximoBatimento)
        {
            canal.Enviar(new RunnerBatimento((long)Relogio.Elapsed.TotalSeconds));
            _proximoBatimento += 2.0;
        }
        if (painel.Aberto)
        {
            // Pausado por trás do Shell: sem retro_run nem present (coberta, a janela não espera o vsync e o laço
            // giraria solto). A fila de áudio recebe silêncio; um comando do pipe acorda.
            Anterior = EsperarPausado();
            return true;
        }
        painel.Vigiar(Relogio.Elapsed.TotalSeconds); // B-012: de volta e ainda fora da frente, tenta de novo
        return false;
    }

    private void TratarComando(ComandoShell comando, SessaoPainel painel, TratadorComandos tratador)
    {
        if (comando is ShellImagem imagem)
        {
            TratarImagem(imagem.Ajustes, painel);
            return;
        }
        if (comando is ShellCarregar)
        {
            GuardarAntesDeCarregar(); // T-134
            _conquistas?.InterromperProgresso();
        }
        var acao = tratador.Tratar(comando);
        if (acao == AcaoLaco.Reiniciar) _conquistas?.InterromperProgresso();
        acao = acao == AcaoLaco.Reiniciar ? LacoJogo.Reiniciar(Nucleo) : acao; // retro_reset (v7: o anel fica); retoma (§7.2 v3)
        switch (comando)
        {
            case ShellSalvar s:
                _rapidos.Usou(s.Slot); // salvar ou carregar pelo painel muda o slot atual (§6.4)
                break;
            case ShellCarregar c when acao == AcaoLaco.Retomar:
                _rapidos.Carregou(c.Slot); // vira o atual; com rewind, "Segure … para desfazer" (T-134)
                Rewind?.MarcarCarregou();
                break;
        }
        if (ConferenciaQuadro.Ligada && comando is ShellSalvar or ShellCarregar or ShellReiniciar)
        {
            LacoJogo.ConferirQuadro(Nucleo, comando, acao);
        }
        switch (acao)
        {
            case AcaoLaco.Retomar when painel.Aberto:
                painel.Retomar(Relogio.Elapsed.TotalSeconds);
                Anterior = Relogio.Elapsed.TotalSeconds; // a pausa não conta no ritmo
                if (_acelerarNoPainel.Voltou(comando, tratador.Velocidade) is { } religar)
                {
                    // T-163: fechar o painel ou trocar o disco religa na velocidade do painel; carregar e reiniciar, não
                    ComecarAceleracao(religar, " (volta do painel)");
                }
                Hud.VoltouDoPainel(); // a cola entra de novo por 5 s (T-104), com o chip se o acelerar religou (T-162)
                break;
            case AcaoLaco.Sair:
                _rodando = false;
                break;
        }
    }

    /// <summary>
    /// (v12, T-197) <c>imagem</c>: só com o painel aberto (fora dele, <c>erro INVALIDO</c>). Aplica os ajustes no vídeo,
    /// redesenha o quadro da pausa "como na tela" e responde <c>quadro</c>; a janela, coberta pelo Shell, só mostra os
    /// ajustes novos no 1º present depois do <c>retomar</c>.
    /// </summary>
    private void TratarImagem(AjustesImagem ajustes, SessaoPainel painel)
    {
        if (!painel.Aberto)
        {
            _canal!.Enviar(new RunnerErro(CodigoErro.Invalido, "A imagem só muda com o painel aberto."));
            Log.Aviso("imagem fora do painel: recusado (INVALIDO).");
            return;
        }
        var t0 = Stopwatch.GetTimestamp();
        _video.DefinirAjustes(ajustes);
        if (painel.Redesenhar() is { } quadro)
        {
            _canal!.Enviar(quadro);
            Log.Info($"[imagem] {ajustes.Proporcao} inteira={ajustes.EscalaInteira} {ajustes.Filtro} → {quadro.Quadro} ({quadro.Area.Largura}x{quadro.Area.Altura} em {quadro.Area.X},{quadro.Area.Y}) em {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0.0} ms");
        }
        else
        {
            _canal!.Enviar(new RunnerErro(CodigoErro.Interno, "Não deu para redesenhar o quadro da pausa."));
        }
    }

    /// <summary>
    /// Pausa (painel aberto, tela apagada ou suspensão, T-034): sem <c>retro_run</c> nem present, a fila de áudio recebe
    /// silêncio e a fila do Windows segue sendo lida (é por ela que a tela volta). Devolve o novo "anterior" do ritmo.
    /// </summary>
    private double EsperarPausado()
    {
        while (_audio.FilaMs < _alvoMs)
        {
            _audio.Enviar(_transicao.Silencio(_amostrasPorQuadro));
        }
        SDL_WaitEventTimeout(null, 10);
        return Relogio.Elapsed.TotalSeconds; // a pausa não conta no ritmo
    }

    /// <summary>Ações da máquina de atalhos (T-032/T-096); verdadeiro se o painel abriu ou o jogo vai sair.</summary>
    private bool TratarAtalhos()
    {
        var abriu = false;
        foreach (var acao in _atalhos.TomarAcoes())
        {
            if (AcelerarNoPainel.AtalhoDesliga(acao))
            {
                EncerrarRewindEAceleracao(); // carregar, reiniciar e sair voltam a 1× antes de agir (T-163)
            }
            abriu |= TratarAtalho(acao);
        }
        return abriu;
    }

    private bool TratarAtalho(AcaoAtalho acao)
    {
        switch (acao)
        {
            case AcaoAtalho.AbrirPainel when _painel is { Aberto: false } painel:
                _acelerarNoPainel.PainelAbriu(Aceleracao.Ativa); // T-163: guarda; o painel pausa e desliga
                AbrirPainel(painel, Stopwatch.GetTimestamp());
                _tecladoJogo?.Limpar();
                _atalhos.PainelAbriu();
                Hud.EsconderCola(); // o painel abriu: a cola some na hora (T-104)
                return true;
            case AcaoAtalho.ComecarRewind:
                ComecarRewind(); // segurar: volta no tempo a 1× (§6.4)
                Avisos.DispensarDesfazer(); // T-134: o "Segure … para desfazer" já foi atendido
                break;
            case AcaoAtalho.TerminarRewind:
                Rewind?.Terminar(Anterior); // soltar retoma a 1× dali
                break;
            case AcaoAtalho.AlternarAceleracao when Aceleracao.Ativa:
                TerminarAceleracao(); // 2º toque: volta a 1x (T-126)
                break;
            case AcaoAtalho.AlternarAceleracao:
                ComecarAceleracao(VelocidadePainel); // liga na velocidade do painel
                break;
            case AcaoAtalho.SalvarRapido:
                _ = _rapidos.Salvar(); // sem perguntar, mesmo ocupado; vale durante rewind e aceleração
                break;
            case AcaoAtalho.CarregarRapido:
                CarregarRapido();
                break;
            case AcaoAtalho.SlotAnterior:
                _rapidos.Anterior();
                break;
            case AcaoAtalho.SlotProximo:
                _rapidos.Proximo();
                break;
            case AcaoAtalho.Captura:
                _ = Capturas.Capturar(FonteQuadro); // o quadro do núcleo, sem o HUD
                break;
            case AcaoAtalho.Reiniciar:
                LacoJogo.Reiniciar(Nucleo);
                _conquistas?.InterromperProgresso();
                Avisos.Mostrar("Jogo reiniciado", IconeAviso.Reiniciado);
                break;
            case AcaoAtalho.SairDoJogo:
                Log.Info("Sair do jogo pelo atalho: auto-save e fim.");
                _saiuPeloAtalho = true;
                _rodando = false; // a saída grava o auto, dá a vez ao Shell e emite fim saiu
                return true;
        }
        return false;
    }

    private void CarregarRapido()
    {
        GuardarAntesDeCarregar();
        if (_rapidos.Carregar()) // o anel fica: rebobinar desfaz o carregar (T-134)
        {
            _conquistas?.InterromperProgresso();
            Rewind?.MarcarCarregou();
            if (ConferenciaQuadro.Ligada)
            {
                Log.Info($"[quadro] carregar-rapido slot={_rapidos.Atual} proximo={ConferenciaQuadro.ProximoQuadro(Nucleo)}");
            }
        }
    }

    /// <summary>
    /// T-134: logo antes de carregar um slot (atalho ou painel), o anel guarda o quadro de agora, para o rebobinar desfazer
    /// o carregar voltando exatamente a ele.
    /// </summary>
    private void GuardarAntesDeCarregar()
    {
        if (Rewind is null)
        {
            return;
        }
        if (ConferenciaQuadro.Ligada)
        {
            Log.Info($"[quadro] antes-de-carregar proximo={ConferenciaQuadro.ProximoQuadro(Nucleo)}");
        }
        Rewind.GuardarAntesDeCarregar(_nucleoRewind);
    }

    private void AbrirPainel(SessaoPainel painel, long qpcEvento)
    {
        Sram?.Gravar(Nucleo.Memoria(Retro.MemoriaSaveRam)); // §6.4: o .srm vai para o disco ao abrir o painel
        // O painel encerra o rewind e pausa a aceleração (§6.4; T-163: o laço religa na volta, se estava ligada).
        Rewind?.Terminar(Anterior);
        TerminarAceleracao();
        var lista = Slots is not null && _o.Slots is { } sp
            ? Slots.Repositorio.ParaContrato(RepositorioSlots.UrlBase(sp.Sistema, sp.Chave))
            : [];
        painel.Abrir(qpcEvento, _video.Area, lista, VelocidadePainel, _jogo.Discos?.ParaContrato());
    }

    /// <summary>Carregar, reiniciar e sair encerram antes o rewind e a aceleração, como o painel (§6.4).</summary>
    private void EncerrarRewindEAceleracao()
    {
        Rewind?.Terminar(Anterior);
        TerminarAceleracao();
    }

    /// <summary>Aperto do M1. Sistema sem rewind: ignora (avisa uma vez no log).</summary>
    public void ComecarRewind()
    {
        _conquistas?.InterromperProgresso();
        if (Rewind is not null)
        {
            Rewind.Comecar(Anterior);
            return;
        }
        if (!_avisouSemRewind)
        {
            _avisouSemRewind = true;
            Log.Info("M1 ignorado: este jogo não tem rewind.");
        }
    }

    /// <summary>Aperto do M2 (ou a volta do painel, T-163, com o <paramref name="motivo"/> no log). Falso se já estava acelerando.</summary>
    public bool ComecarAceleracao(int velocidade, string motivo = "")
    {
        if (!Aceleracao.Comecar(velocidade, Anterior))
        {
            return false;
        }
        _faltasNoAperto = _audio.Faltas;
        Log.Info($"Acelerando a {velocidade}x{motivo}.");
        return true;
    }

    /// <summary>Soltar o M2 (ou o painel abriu): volta a 1× e registra a velocidade medida.</summary>
    public void TerminarAceleracao()
    {
        if (Aceleracao.Terminar(Anterior) is { } m)
        {
            Log.Info($"Velocidade normal (1x). Aceleração: {m}; faltas de áudio nela: {_audio.Faltas - _faltasNoAperto}.");
        }
    }

    /// <summary>O relógio da máquina de atalhos (o mesmo do <see cref="EntradaComLatch"/>).</summary>
    private static double AgoraS() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
}

// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Libretro;

namespace Arkyn.Runner.Laco;

/// <summary>As etapas do <see cref="PassoQuadro"/> nesta sessão: entrada, ritmo, medição da volta e vídeo.</summary>
internal sealed partial class SessaoJogo : IEtapaEntrada, IRitmoPasso, IObservadorVolta, IEtapaVideo
{
    private Estatisticas _stats = new();
    private Amostras _trabalho = new(20_000);
    private double _periodoMs;
    private double _proximoLog = 1.0;
    private bool _medindo;
    private double _colaDesde = -1.0; // relógio do laço na entrada no jogo (a vitrine conta daí)

    bool IEtapaEntrada.AntesDoNucleo()
    {
        // Atalhos a cada volta: no rewind o núcleo não chama o input_poll, e soltar o atalho precisa ser visto.
        _entrada.Atualizar();
        if (TratarAtalhos())
        {
            return true;
        }
        _modos.AntesDoPasso(this); // medições: acelerar e soltar, segurar o M1 (os mesmos caminhos dos atalhos)
        return false;
    }

    bool IEtapaEntrada.DepoisDoNucleo() => TratarAtalhos(); // atalho do painel visto no input_poll: o painel abre aqui, fora do retro_run

    VoltaPasso IRitmoPasso.Medir()
    {
        var agora = Relogio.Elapsed.TotalSeconds;
        var dt = agora - Anterior;
        Anterior = agora;
        // n = quadros de relógio desta volta (o ritmo de 1×); a velocidade multiplica os retro_run.
        var n = _ritmo.Avancar(dt);
        var velocidade = Aceleracao.Ativa ? Aceleracao.Velocidade : _modos.VelocidadeFixa ?? 1;
        return new VoltaPasso(agora, dt, n, velocidade);
    }

    void IRitmoPasso.Contar(in VoltaPasso volta) => Aceleracao.Contar(volta.QuadrosJogo, volta.Agora);

    /// <summary>Controle da fila de áudio, medição depois do aquecimento, a linha de cada segundo, o fim pelo tempo e o <c>.srm</c>.</summary>
    void IObservadorVolta.DepoisDosQuadros(in VoltaPasso volta)
    {
        var agora = volta.Agora;
        var fila = _audio.FilaMs;
        _audio.DefinirRazao(_drc.Atualizar(fila));

        if (!_medindo && agora >= AquecimentoS)
        {
            var faltasAquecimento = _audio.ComecarContagem();
            _stats = new Estatisticas();
            _trabalho = new Amostras(20_000);
            _medindo = true;
            _modos.FimDoAquecimento(this, agora);
            Log.Info($"Fim do aquecimento ({AquecimentoS:0} s, faltas de áudio nele: {faltasAquecimento}). Medição começa agora.");
        }
        if (_medindo)
        {
            _stats.Audio(fila, _drc.Razao);
            _stats.Volta(volta.Dt * 1000, volta.QuadrosRelogio, _periodoMs, contarDt: true);
            _trabalho.Add((Relogio.Elapsed.TotalSeconds - agora) * 1000);
        }

        if (agora >= _proximoLog)
        {
            Log.Info(_stats.FecharJanela(agora, _drc.Razao, _audio.Faltas) + (Rewind is null ? "" : " " + Rewind.Linha()) + " " + MemoriaProcesso.Ler().Linha());
            _proximoLog += 1.0;
        }
        _modos.DepoisDosQuadros(this, agora);
        if (_o.Segundos > 0 && agora >= _o.Segundos)
        {
            _rodando = false;
        }
        Sram?.Talvez(Nucleo.Memoria(Retro.MemoriaSaveRam), agora);
    }

    /// <summary>O quadro dessaturado no rewind, a cola no 1º quadro, o HUD e o present; o <c>pronto</c> ao Shell depois do 1º.</summary>
    void IEtapaVideo.Apresentar(in VoltaPasso volta)
    {
        _video.Dessaturado = Rewind is { Voltando: true }; // design: Voltando = jogo um pouco dessaturado
        if (_colaDesde < 0)
        {
            Hud.MostrarCola(); // 1º quadro do jogo: a cola entra por 5 s (T-104)
            _colaDesde = volta.Agora;
        }
        _modos.AntesDeApresentar(this, volta.Agora - _colaDesde);
        Hud.Atualizar(Rewind, Aceleracao, VelocidadePainel, _entradaSdl.TemControle);
        AtualizarAbertura(volta.Agora); // v12 (T-194): a imagem da WebView some sobre o jogo em fusaoMs
        _video.Apresentar(Nucleo);
        if (_painel is not null && !_prontoEnviado)
        {
            _painel.Pronto($"{Nucleo.NomeNucleo} {Nucleo.VersaoNucleo}");
            _prontoEnviado = true;
        }
    }
}

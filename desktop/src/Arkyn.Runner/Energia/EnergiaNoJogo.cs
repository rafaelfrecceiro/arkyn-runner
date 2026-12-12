// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using System.Globalization;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Libretro;
using Arkyn.Runner.Saves;

namespace Arkyn.Runner.Energia;

/// <summary>
/// Auto-save ao apagar a tela ou suspender (§6.4, T-034, RN-02): a <see cref="JanelaEnergia"/> avisa, a
/// <see cref="PoliticaEnergia"/> decide e, na passagem para "parado", o auto-save e o <c>.srm</c> vão para o disco
/// <b>antes</b> de a mensagem voltar ao Windows (o laço espera o gravador). Enquanto <see cref="Pausado"/>, o laço não
/// roda o núcleo (o jogo não segue no escuro) e continua mandando o batimento ao Shell. A tela voltando retoma.
/// Sem a janela (falha do Windows), o jogo segue sem o aviso: o auto-save ao sair continua valendo.
/// </summary>
internal sealed class EnergiaNoJogo : IDisposable
{
    private readonly PoliticaEnergia _politica = new();
    private readonly Func<bool> _gravar;
    private readonly JanelaEnergia? _janela;
    private readonly Stopwatch _pausa = new();

    /// <param name="gravar">Grava o auto-save e o <c>.srm</c> e só volta quando estão no disco (falso = falhou ou passou do prazo).</param>
    /// <param name="comJanela">Falso nos testes da regra, que chamam <see cref="Tratar"/> direto.</param>
    internal EnergiaNoJogo(Func<bool> gravar, bool comJanela = true)
    {
        _gravar = gravar;
        if (!comJanela)
        {
            return;
        }
        try
        {
            _janela = new JanelaEnergia(Tratar);
            Log.Info($"Energia: avisos de tela e suspensão registrados (janela 0x{_janela.Hwnd:X}{(_janela.Registrada ? "" : ", registro incompleto")}).");
        }
        catch (InvalidOperationException ex)
        {
            Log.Aviso($"Energia: sem avisos de tela e suspensão ({ex.Message}); o auto-save ao sair continua valendo.");
        }
    }

    /// <summary>Tela apagada ou máquina suspensa: o laço não roda o núcleo.</summary>
    public bool Pausado => _politica.Pausado;

    /// <summary>
    /// Uma vez por volta do laço: trata os avisos do Windows que chegaram (gravando o auto-save, se for o caso) e diz se o
    /// jogo deve ficar parado.
    /// </summary>
    public bool Parado()
    {
        _janela?.Bombear();
        return Pausado;
    }

    /// <summary>Auto-saves gravados por aviso de energia nesta sessão.</summary>
    public int Gravacoes { get; private set; }

    /// <summary>
    /// O laço do jogo liga a energia com o que ele tem: o auto-save (se o sistema tem slots), o <c>.srm</c> e o
    /// gravador, que é esperado até 5 s. (v12, T-194) <paramref name="podeGravar"/> falso = a abertura ainda espera o
    /// <c>mostrar</c>: nada vai para a pasta de saves (o jogo nem começou).
    /// </summary>
    public static EnergiaNoJogo Ligar(Nucleo nucleo, SlotsJogo? slots, Sram? sram, GravadorSaves gravador, Func<bool>? podeGravar = null) => new(() =>
    {
        if (podeGravar?.Invoke() == false)
        {
            Log.Info("Energia: antes do mostrar da abertura, nada é gravado.");
            return true;
        }
        var auto = slots is { Repositorio.Quantidade: > 0 } ? slots.SalvarAuto() : null;
        sram?.Gravar(nucleo.Memoria(Retro.MemoriaSaveRam));
        if (!gravador.Esvaziar(TimeSpan.FromSeconds(5)))
        {
            Log.Erro("Energia: o auto-save e o .srm não terminaram de gravar em 5 s.");
            return false;
        }
        return auto is null || (auto.Wait(TimeSpan.FromSeconds(1)) && auto.Result is null);
    }, comJanela: !string.Equals(Environment.GetEnvironmentVariable("SDL_VIDEO_DRIVER"), "offscreen", StringComparison.OrdinalIgnoreCase));

    /// <summary>Um aviso do Windows (na thread do laço, pela janela; nos testes, direto).</summary>
    internal void Tratar(EventoEnergia evento)
    {
        switch (_politica.Tratar(evento))
        {
            case AcaoEnergia.GravarEPausar:
                var sw = Stopwatch.StartNew();
                var ok = _gravar();
                Gravacoes++;
                _pausa.Restart();
                Log.Info(string.Create(CultureInfo.InvariantCulture,
                    $"Energia: {Motivo(evento)}: jogo pausado; auto-save {(ok ? "gravado" : "NÃO gravado")} em {sw.Elapsed.TotalMilliseconds:0.0} ms, antes de devolver o aviso ao Windows."));
                break;
            case AcaoEnergia.Retomar:
                Log.Info(string.Create(CultureInfo.InvariantCulture, $"Energia: {Motivo(evento)}: jogo retomado (pausa de {_pausa.Elapsed.TotalSeconds:0.0} s)."));
                break;
        }
    }

    private static string Motivo(EventoEnergia e) => e switch
    {
        EventoEnergia.TelaApagou => "tela apagando",
        EventoEnergia.TelaAcendeu => "tela de volta",
        EventoEnergia.Suspendendo => "suspendendo",
        _ => "voltou da suspensão",
    };

    public void Dispose() => _janela?.Dispose();
}

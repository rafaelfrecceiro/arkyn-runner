// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Contrato.Pipe;
using Arkyn.Runner.Entrada;

namespace Arkyn.Runner.Laco;

/// <summary>
/// (v20, DU-37, T-163; revê a T-126) O acelerar na volta do painel (§6.4 "Funções da central"). Abrir o painel pausa e
/// guarda se o acelerar estava ligado; voltar pelo <c>retomar</c> (fechar o painel) ou pelo <c>disco</c> (trocar o disco)
/// religa na velocidade do painel, que é a nova se o dono a trocou lá. <c>carregar</c> e <c>reiniciar</c> (pelo painel ou por
/// atalho) voltam a 1×, por escolha do dono; <c>sair</c> desliga. Tela apagando e suspensão (T-034) não passam por aqui:
/// pausam sem tocar no acelerar e voltam como estavam. Pura: o laço chama nos dois pontos.
/// </summary>
internal sealed class AcelerarNoPainel
{
    private bool _ligadoAoAbrir;

    /// <summary>Se o acelerar estava ligado quando o painel abriu (até a volta).</summary>
    public bool LigadoAoAbrir => _ligadoAoAbrir;

    /// <summary>O painel abriu (o laço desliga o acelerar durante a pausa): guarda como estava.</summary>
    public void PainelAbriu(bool acelerando) => _ligadoAoAbrir = acelerando;

    /// <summary>
    /// O painel fechou com <paramref name="comando"/>. Devolve a velocidade em que o acelerar religa (a do painel agora), ou
    /// nulo se volta a 1×. A memória vale para uma volta só.
    /// </summary>
    public int? Voltou(ComandoShell comando, int velocidadeDoPainel)
    {
        var religa = _ligadoAoAbrir && comando is ShellRetomar or ShellDisco;
        _ligadoAoAbrir = false;
        return religa ? velocidadeDoPainel : null;
    }

    /// <summary>Os atalhos que desligam o acelerar antes de agir: carregar o slot, reiniciar e sair do jogo (§6.4).</summary>
    public static bool AtalhoDesliga(AcaoAtalho acao) =>
        acao is AcaoAtalho.CarregarRapido or AcaoAtalho.Reiniciar or AcaoAtalho.SairDoJogo;
}

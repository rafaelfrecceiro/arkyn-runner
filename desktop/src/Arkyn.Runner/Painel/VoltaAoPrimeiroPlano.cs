// SPDX-License-Identifier: GPL-2.0-or-later
namespace Arkyn.Runner.Painel;

/// <summary>A janela do jogo vista pela volta ao primeiro plano (B-012). A real é <see cref="JanelaWin32"/>; os testes simulam.</summary>
internal interface IJanelaPrimeiroPlano
{
    /// <summary><c>SetForegroundWindow</c> e confere se a janela ficou mesmo na frente.</summary>
    bool TrazerParaFrente();

    bool EmPrimeiroPlano();

    /// <summary>Sobe a janela na ordem Z sem ativar: o jogo fica visível por cima do Shell mesmo sem o foco.</summary>
    void ElevarSemAtivar();

    /// <summary>Liga ou desliga o piscar na barra de tarefas (<c>FlashWindowEx</c>).</summary>
    void Piscar(bool ligar);
}

internal enum ResultadoVolta
{
    Nada,
    Conseguiu,
    ComecouAPiscar,
    Desistiu,
}

/// <summary>
/// B-012: ao fechar o painel, o Runner precisa voltar à frente mesmo que outra janela tenha roubado o primeiro plano no
/// meio da troca (Game Bar ou tela cheia do Xbox abertas pelo mesmo botão Guide). Uma tentativa só não basta: com o
/// <c>SetForegroundWindow</c> recusado, o Shell (fundo escuro, WebView2 escondida) ficava por cima do jogo e a tela
/// ficava preta para sempre. Agora: na recusa, sobe na ordem Z sem ativar, tenta de novo a cada
/// <see cref="IntervaloS"/>, pisca na barra de tarefas depois de <see cref="PiscarAposS"/> e para de tentar em
/// <see cref="DesistirAposS"/> (o piscar com <c>FLASHW_TIMERNOFG</c> segue até o jogo ganhar o foco).
/// </summary>
internal sealed class VoltaAoPrimeiroPlano(IJanelaPrimeiroPlano janela)
{
    public const double IntervaloS = 0.1;
    public const double PiscarAposS = 1.0;
    public const double DesistirAposS = 10.0;

    private double _inicio;
    private double _proxima;
    private bool _piscando;

    /// <summary>A janela ainda não está na frente e as tentativas continuam.</summary>
    public bool Pendente { get; private set; }

    public bool Piscando => _piscando;

    public int Tentativas { get; private set; }

    /// <summary>Primeira tentativa (no <c>retomar</c>). Devolve se a janela já ficou na frente.</summary>
    public bool Comecar(double agora)
    {
        Cancelar();
        Tentativas = 1;
        if (janela.TrazerParaFrente())
        {
            return true;
        }
        janela.ElevarSemAtivar();
        Pendente = true;
        _inicio = agora;
        _proxima = agora + IntervaloS;
        return false;
    }

    /// <summary>A cada volta do laço do jogo, enquanto <see cref="Pendente"/>.</summary>
    public ResultadoVolta Vigiar(double agora)
    {
        if (!Pendente)
        {
            return ResultadoVolta.Nada;
        }
        if (janela.EmPrimeiroPlano())
        {
            Concluir(); // o Shell (ou o usuário) deu a frente ao jogo
            return ResultadoVolta.Conseguiu;
        }
        if (agora < _proxima)
        {
            return ResultadoVolta.Nada;
        }
        _proxima = agora + IntervaloS;
        Tentativas++;
        if (janela.TrazerParaFrente())
        {
            Concluir();
            return ResultadoVolta.Conseguiu;
        }
        janela.ElevarSemAtivar();
        if (agora - _inicio >= DesistirAposS)
        {
            Pendente = false; // o piscar continua: o Windows o desliga quando o jogo ganhar o foco
            return ResultadoVolta.Desistiu;
        }
        if (!_piscando && agora - _inicio >= PiscarAposS)
        {
            janela.Piscar(true);
            _piscando = true;
            return ResultadoVolta.ComecouAPiscar;
        }
        return ResultadoVolta.Nada;
    }

    /// <summary>Painel aberto de novo ou fim do jogo: para de tentar e de piscar.</summary>
    public void Cancelar()
    {
        if (_piscando)
        {
            janela.Piscar(false);
        }
        _piscando = false;
        Pendente = false;
    }

    private void Concluir()
    {
        if (_piscando)
        {
            janela.Piscar(false);
        }
        _piscando = false;
        Pendente = false;
    }
}

// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Contrato.Pipe;

namespace Arkyn.Runner.Laco;

/// <summary>Em que ponto está a abertura (ADR-027, §6.4 "Abertura e saída").</summary>
internal enum FaseAbertura
{
    /// <summary>Núcleo e jogo carregando, janela escondida.</summary>
    Carregando,

    /// <summary><c>carregado</c> enviado: o 1º quadro está pronto fora da tela e o Runner espera o <c>mostrar</c>.</summary>
    Esperando,

    /// <summary>Janela à vista: a imagem da WebView (ou o preto) funde para o jogo.</summary>
    Fundindo,

    /// <summary>A fusão acabou: só o jogo.</summary>
    Jogo,
}

/// <summary>O que fazer com um comando do Shell que chegou antes do <c>mostrar</c>.</summary>
internal enum ComandoAntesDeMostrar
{
    /// <summary>Fora de lugar (o Shell só manda <c>mostrar</c> ou <c>sair</c> nessa fase): log de erro e segue esperando.</summary>
    Ignorar,

    Mostrar,

    /// <summary>Sair sem gravar nada (é o cancelar sem matar o processo).</summary>
    Sair,
}

/// <summary>
/// (v12, T-194, ADR-027) A abertura sem emenda do lado do Runner, sem SDL nem núcleo (testável): com <c>abertura</c> no
/// pedido, a janela nasce escondida, o Runner manda <c>carregado</c> e espera o <c>mostrar</c>. <b>Antes dele nada é
/// gravado fora do <c>tmp</c></b> (<see cref="PodeGravar"/>): nem SRAM, nem auto, nem slot, nem os salvos do núcleo,
/// e por isso cancelar é só encerrar o processo. No <c>mostrar</c>, a imagem da WebView cobre o jogo no 1º present e
/// some em <see cref="FusaoMs"/> (<see cref="Alfa"/>, linear, como as fusões da UI).
/// </summary>
internal sealed class AberturaJogo(int fusaoMs)
{
    public int FusaoMs { get; } = Math.Clamp(fusaoMs, 0, AberturaPedido.FusaoMaximaMs);

    public FaseAbertura Fase { get; private set; } = FaseAbertura.Carregando;

    /// <summary>O <c>mostrar</c> chegou: daqui em diante o jogo roda e grava como sempre.</summary>
    public bool Mostrado => Fase >= FaseAbertura.Fundindo;

    /// <summary>A regra que torna o cancelar seguro: antes do <c>mostrar</c>, nada vai para a pasta de saves.</summary>
    public bool PodeGravar => Mostrado;

    private double _inicioS;

    /// <summary>1º quadro pronto fora da tela: o <c>carregado</c> vai ao Shell.</summary>
    public void Carregou()
    {
        if (Fase == FaseAbertura.Carregando)
        {
            Fase = FaseAbertura.Esperando;
        }
    }

    /// <summary>Antes do <c>mostrar</c>, só <c>mostrar</c> e <c>sair</c> valem (§7.2 v12).</summary>
    public static ComandoAntesDeMostrar Classificar(ComandoShell comando) => comando switch
    {
        ShellMostrar => ComandoAntesDeMostrar.Mostrar,
        ShellSair => ComandoAntesDeMostrar.Sair,
        _ => ComandoAntesDeMostrar.Ignorar,
    };

    /// <summary>A janela apareceu com a imagem no relógio <paramref name="agoraS"/>: a fusão conta daqui.</summary>
    public void Mostrou(double agoraS)
    {
        if (Mostrado)
        {
            return;
        }
        Fase = FusaoMs == 0 ? FaseAbertura.Jogo : FaseAbertura.Fundindo;
        _inicioS = agoraS;
    }

    /// <summary>
    /// Opacidade da imagem por cima do jogo: 1 até o <c>mostrar</c> e no 1º present dele, depois cai em linha reta até 0
    /// em <see cref="FusaoMs"/>; 0 = só o jogo (a fase vira <see cref="FaseAbertura.Jogo"/>).
    /// </summary>
    public float Alfa(double agoraS)
    {
        switch (Fase)
        {
            case FaseAbertura.Carregando or FaseAbertura.Esperando:
                return 1f;
            case FaseAbertura.Jogo:
                return 0f;
        }
        var t = (agoraS - _inicioS) * 1000.0 / FusaoMs;
        if (t >= 1.0)
        {
            Fase = FaseAbertura.Jogo;
            return 0f;
        }
        return (float)Math.Clamp(1.0 - t, 0.0, 1.0);
    }
}

// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Contrato.Pipe;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Runner.Entrada;
using Arkyn.Runner.Laco;
using Arkyn.Runner.Pipe;

namespace Arkyn.Runner.Tests;

/// <summary>
/// T-163 (DU-37 item 3; revê a T-126): o acelerar na volta do painel, com o <see cref="TratadorComandos"/> (velocidade do
/// painel e o que cada comando faz) e a <see cref="Aceleracao"/> do laço, na ordem em que o laço chama.
/// </summary>
public sealed class AcelerarNoPainelTests
{
    private readonly TratadorComandos _tratador = new(_ => { }, slots: null, [1, 2, 4, 6, 8, 12], velocidadeInicial: 2);
    private readonly Aceleracao _aceleracao = new(60);
    private readonly AcelerarNoPainel _painel = new();

    [Fact]
    public void Ligado_a_2x_painel_e_fechar_volta_ligado_a_2x()
    {
        Ligar();
        AbrirPainel();
        Assert.False(_aceleracao.Ativa); // pausado com o painel aberto

        Voltar(new ShellRetomar());

        Assert.True(_aceleracao.Ativa);
        Assert.Equal(2, _aceleracao.Velocidade);
    }

    [Fact]
    public void Ligado_e_trocou_de_2x_para_4x_no_painel_volta_a_4x()
    {
        Ligar();
        AbrirPainel();
        Assert.Equal(AcaoLaco.Nada, _tratador.Tratar(new ShellVelocidade(4)));

        Voltar(new ShellRetomar());

        Assert.True(_aceleracao.Ativa);
        Assert.Equal(4, _aceleracao.Velocidade);
    }

    [Fact]
    public void Desligado_volta_desligado()
    {
        AbrirPainel();
        _tratador.Tratar(new ShellVelocidade(8)); // trocar a velocidade no painel não liga

        Voltar(new ShellRetomar());

        Assert.False(_aceleracao.Ativa);
    }

    [Fact]
    public void Ligado_e_carregar_slot_pelo_painel_volta_a_1x()
    {
        Ligar();
        AbrirPainel();

        Voltar(new ShellCarregar(NumeroSlot.De(3)));

        Assert.False(_aceleracao.Ativa);
    }

    [Fact]
    public void Ligado_e_reiniciar_pelo_painel_volta_a_1x()
    {
        Ligar();
        AbrirPainel();

        Voltar(new ShellReiniciar());

        Assert.False(_aceleracao.Ativa);
    }

    [Fact]
    public void Ligado_e_trocar_de_disco_volta_ligado()
    {
        Ligar();
        AbrirPainel();
        Assert.Equal(AcaoLaco.Retomar, _tratador.Tratar(new ShellDisco(1))); // jogo de um disco: só log; o jogo volta mesmo assim

        Voltar(new ShellDisco(1));

        Assert.True(_aceleracao.Ativa);
        Assert.Equal(2, _aceleracao.Velocidade);
    }

    [Fact]
    public void A_memoria_vale_para_uma_volta_so()
    {
        Ligar();
        AbrirPainel();
        Voltar(new ShellRetomar());
        DesligarComOToque();
        AbrirPainel(); // desligado desta vez

        Voltar(new ShellRetomar());

        Assert.False(_aceleracao.Ativa);
    }

    [Theory]
    [InlineData((int)AcaoAtalho.CarregarRapido, true)]
    [InlineData((int)AcaoAtalho.Reiniciar, true)]
    [InlineData((int)AcaoAtalho.SairDoJogo, true)]
    [InlineData((int)AcaoAtalho.SalvarRapido, false)]
    [InlineData((int)AcaoAtalho.SlotAnterior, false)]
    [InlineData((int)AcaoAtalho.SlotProximo, false)]
    [InlineData((int)AcaoAtalho.Captura, false)]
    [InlineData((int)AcaoAtalho.AbrirPainel, false)] // o painel pausa e guarda (acima), não desliga de vez
    public void Atalhos_de_carregar_reiniciar_e_sair_voltam_a_1x(int acao, bool desliga) => // int: o enum é interno (CS0051)
        Assert.Equal(desliga, AcelerarNoPainel.AtalhoDesliga((AcaoAtalho)acao));

    // O laço: o atalho liga na velocidade do painel; o painel guarda e pausa; a volta religa pelo Voltou.
    private void Ligar() => Assert.True(_aceleracao.Comecar(_tratador.Velocidade, 0));

    private void DesligarComOToque() => _aceleracao.Terminar(1);

    private void AbrirPainel()
    {
        _painel.PainelAbriu(_aceleracao.Ativa);
        _aceleracao.Terminar(2);
    }

    private void Voltar(ComandoShell comando)
    {
        if (_painel.Voltou(comando, _tratador.Velocidade) is { } v)
        {
            _aceleracao.Comecar(v, 3);
        }
    }
}

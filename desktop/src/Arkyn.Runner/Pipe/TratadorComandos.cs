// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Contrato.Pipe;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Core.Slots;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Libretro;
using Arkyn.Runner.Saves;

namespace Arkyn.Runner.Pipe;

/// <summary>O que o laço faz depois de um comando do Shell.</summary>
internal enum AcaoLaco
{
    Nada,

    /// <summary>Fecha o painel: foreground, latch e retoma (<c>retomar</c>, ou <c>carregar</c> que deu certo).</summary>
    Retomar,

    /// <summary>Auto-save e fim (<c>sair</c>).</summary>
    Sair,

    /// <summary>
    /// (v3) <c>reiniciar</c>: quem roda o jogo faz o <c>retro_reset</c> (v7: o anel do rewind fica), e depois retoma como no
    /// <see cref="Retomar"/>. Sem resposta no pipe.
    /// </summary>
    Reiniciar,
}

/// <summary>
/// Comandos do Shell (§7.2 v3) para o laço do jogo e para o modo de teste do pipe: slots, velocidade do M2, retomar,
/// reiniciar, (v9) disco e sair. Responde com <c>slot</c> (com a <c>acao</c>) ou <c>erro</c>; o <c>salvar</c> responde quando o
/// trio está no disco (thread de saves), os outros na hora. Roda na thread do laço.
/// </summary>
internal sealed class TratadorComandos(Action<MensagemRunner> enviar, SlotsJogo? slots, IReadOnlyList<int> velocidades, int velocidadeInicial,
    DiscosJogo? discos = null)
{
    /// <summary>Velocidade do M2 (§6.4: N <c>retro_run</c> por quadro enquanto o M2 está segurado).</summary>
    public int Velocidade { get; private set; } = velocidadeInicial;

    public AcaoLaco Tratar(ComandoShell comando)
    {
        switch (comando)
        {
            case ShellRetomar:
                return AcaoLaco.Retomar;
            case ShellSair:
                return AcaoLaco.Sair;
            case ShellReiniciar:
                Log.Info("Reiniciar pedido pelo painel.");
                return AcaoLaco.Reiniciar;
            case ShellDisco d:
                TrocarDisco(d.Indice);
                return AcaoLaco.Retomar; // o Shell já deu o painel como fechado: o jogo volta mesmo se a troca falhar
            case ShellVelocidade v when velocidades.Contains(v.X):
                Velocidade = v.X;
                Log.Info($"Velocidade do M2: {v.X}x.");
                return AcaoLaco.Nada;
            case ShellVelocidade v:
                Responder(new ErroSlot(CodigoErro.Invalido, $"Velocidade {v.X}x não existe neste sistema ({string.Join(", ", velocidades.Select(x => x + "x"))})."), null);
                return AcaoLaco.Nada;
            case ShellSalvar or ShellCarregar or ShellApagar when slots is null:
                Responder(new ErroSlot(CodigoErro.Invalido, "Este jogo não tem saves."), null);
                return AcaoLaco.Nada;
            case ShellSalvar s:
                _ = slots!.Salvar(s.Slot, s.Substituir).ContinueWith(
                    t => Responder(t.Result, new RunnerSlot(AcaoSlot.Salvo, s.Slot)), TaskScheduler.Default);
                return AcaoLaco.Nada;
            case ShellCarregar c:
                var erro = slots!.Carregar(c.Slot);
                Responder(erro, new RunnerSlot(AcaoSlot.Carregado, c.Slot));
                return erro is null ? AcaoLaco.Retomar : AcaoLaco.Nada;
            case ShellApagar a:
                Responder(slots!.Apagar(a.Slot), new RunnerSlot(AcaoSlot.Apagado, a.Slot));
                return AcaoLaco.Nada;
            case ShellMostrar:
                // v12: o mostrar só existe com a abertura no pedido (T-194); sem ela, a janela já apareceu ao carregar.
                Log.Info("Mostrar recebido: a janela já está à vista.");
                return AcaoLaco.Nada;
            case ShellImagem:
                // v12 (T-197): quem tem o vídeo trata o imagem antes (o laço e o --teste-pipe); aqui só chega sem painel.
                Responder(new ErroSlot(CodigoErro.Invalido, "A imagem só muda com o painel aberto."), null);
                return AcaoLaco.Nada;
            default:
                Log.Erro($"Comando do pipe sem tratamento: {comando.GetType().Name}");
                return AcaoLaco.Nada;
        }
    }

    /// <summary>
    /// (v9) <c>disco</c> sem resposta, como o <c>reiniciar</c>: o Shell confere a faixa antes. O que chega fora dela (ou o
    /// núcleo recusando) é bug ou limite do núcleo, e fica no log de erro; o jogo segue no disco em que estava.
    /// </summary>
    private void TrocarDisco(int indice)
    {
        if (discos is null)
        {
            Log.Erro($"Disco {indice + 1} pedido, mas este jogo tem um disco só.");
            return;
        }
        var antes = discos.Atual;
        if (indice < 0 || indice >= discos.Total)
        {
            Log.Erro($"Disco {indice + 1} pedido, mas o jogo tem {discos.Total}: segue no {antes + 1}.");
        }
        else if (!discos.Trocar(indice))
        {
            Log.Erro($"O emulador recusou a troca para o disco {indice + 1}: segue no {antes + 1}.");
        }
        else
        {
            Log.Info($"Disco trocado pelo painel: {antes + 1} → {discos.Atual + 1} de {discos.Total}.");
        }
    }

    private void Responder(ErroSlot? erro, MensagemRunner? sucesso)
    {
        if (erro is not null)
        {
            enviar(new RunnerErro(erro.Codigo, erro.Message));
        }
        else if (sucesso is not null)
        {
            enviar(sucesso);
        }
    }
}

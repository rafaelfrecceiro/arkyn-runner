// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;

namespace Arkyn.Runner.Entrada;

/// <summary>
/// Junta as fontes do RetroPad (gamepad e, no spike, o teclado) e aplica o <see cref="Latch"/> e os atalhos
/// (<see cref="MaquinaAtalhos"/>) antes do núcleo. O laço chama <see cref="Atualizar"/> a cada volta também, porque no
/// rewind e no painel o núcleo não chama o <c>input_poll</c>.
/// <see cref="Armar"/> é chamado na volta do painel (comando <c>retomar</c>), lendo o estado físico do momento.
/// </summary>
/// <param name="latchLigado">Desligado só para o controle negativo do spike T-009 (<c>--sem-latch</c>).</param>
internal sealed class EntradaComLatch(IReadOnlyList<IEntradaRetroPad> fontes, bool latchLigado = true) : IEntradaRetroPad
{
    private readonly Latch _latch = new();
    private ushort _mascara;

    /// <summary>Avisa cada mudança do que chega ao núcleo (o spike registra no log para provar o latch).</summary>
    public Action<ushort>? MudouNoNucleo { get; set; }

    public ushort Presos => _latch.Presos;

    /// <summary>
    /// Atalhos do contrato v6 (T-032): retém os botões dos combos e devolve as ações; nulo nos modos dos spikes, e o
    /// controle passa direto.
    /// </summary>
    public MaquinaAtalhos? Atalhos { get; set; }

    /// <summary>Prende os botões apertados agora; devolve o que ficou preso.</summary>
    public ushort Armar()
    {
        var bruto = LerFontes();
        if (latchLigado)
        {
            _latch.Armar(bruto);
        }
        return latchLigado ? bruto : (ushort)0;
    }

    public void Atualizar()
    {
        // O latch da volta do painel vem antes dos atalhos: um botão preso não conta para combo até ser solto (§6.4).
        var bruto = LerFontes();
        var mascara = latchLigado ? _latch.Filtrar(bruto) : bruto;
        if (Atalhos is not null)
        {
            mascara = Atalhos.Filtrar(mascara, Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
        }
        if (mascara != _mascara)
        {
            _mascara = mascara;
            MudouNoNucleo?.Invoke(mascara);
        }
    }

    public ushort Botoes(uint porta) => porta == 0 ? _mascara : (ushort)0;

    public short Analogico(uint porta, uint indice, uint id)
    {
        foreach (var f in fontes)
        {
            var v = f.Analogico(porta, indice, id);
            if (v != 0)
            {
                return v;
            }
        }
        return 0;
    }

    private ushort LerFontes()
    {
        ushort bruto = 0;
        foreach (var f in fontes)
        {
            f.Atualizar();
            bruto |= f.Botoes(0);
        }
        return bruto;
    }
}

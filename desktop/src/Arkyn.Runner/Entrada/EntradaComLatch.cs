// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;

namespace Arkyn.Runner.Entrada;

/// <summary>
/// Junta as fontes do RetroPad e aplica o <see cref="Latch"/> e os atalhos
/// (<see cref="MaquinaAtalhos"/>) antes do núcleo. O laço chama <see cref="Atualizar"/> a cada volta também, porque no
/// rewind e no painel o núcleo não chama o <c>input_poll</c>.
/// <see cref="Armar"/> é chamado na volta do painel (comando <c>retomar</c>), lendo o estado físico do momento.
/// (v20, T-159) Com <see cref="AnalogicoNoDirecional"/>, o analógico esquerdo vira direcional
/// (<see cref="DirecionalDoAnalogico"/>) somado ao D-pad <b>depois</b> dos atalhos: não forma combo, não retém nada, passa
/// pelo latch (direção empurrada no <c>retomar</c> fica presa até o analógico voltar ao centro), e o núcleo não vê eixo.
/// </summary>
/// <param name="latchLigado">Desligado só para o controle negativo do spike T-009 (<c>--sem-latch</c>).</param>
internal sealed class EntradaComLatch(IReadOnlyList<IEntradaRetroPad> fontes, bool latchLigado = true) : IEntradaRetroPad
{
    private readonly Latch _latch = new();
    private readonly DirecionalDoAnalogico _direcional = new();
    private bool _analogicoPreso;
    private ushort _mascara;

    /// <summary>(v10, T-159) <c>entrada.analogicoNoDirecional</c> do pedido: sistema cujo controle não tem analógico.</summary>
    public bool AnalogicoNoDirecional { get; init; }

    /// <summary>A direção derivada do analógico na última leitura (o <c>--diagnostico</c> e os testes leem).</summary>
    public DirecaoAnalogico Direcao => _direcional.Atual;

    /// <summary>Avisa cada mudança do que chega ao núcleo (o spike registra no log para provar o latch).</summary>
    public Action<ushort>? MudouNoNucleo { get; set; }

    public ushort Presos => _latch.Presos;

    /// <summary>
    /// Atalhos do contrato v6 (T-032): retém os botões dos combos e devolve as ações; nulo nos modos dos spikes, e o
    /// controle passa direto.
    /// </summary>
    public MaquinaAtalhos? Atalhos { get; set; }

    public EntradaTecladoJogo? TecladoJogo { get; init; }

    public MapaControleJogo? ControleJogo { get; init; }

    /// <summary>Prende os botões apertados agora; devolve o que ficou preso.</summary>
    public ushort Armar()
    {
        var bruto = LerFontes();
        var direcao = LerDirecao();
        if (latchLigado)
        {
            _latch.Armar(bruto);
            _analogicoPreso = direcao != DirecaoAnalogico.Nenhuma;
        }
        return latchLigado ? (ushort)(bruto | DirecionalDoAnalogico.Mascara(direcao)) : (ushort)0;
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
        // O mapa fica depois dos atalhos para o painel continuar lendo os botões físicos.
        mascara = ControleJogo?.Aplicar(mascara) ?? mascara;
        mascara |= TecladoJogo?.Botoes ?? 0;
        // O analógico entra depois dos atalhos (OU com o D-pad): View + analógico ← não é o slot anterior (§6.4).
        var direcao = LerDirecao();
        if (_analogicoPreso && direcao == DirecaoAnalogico.Nenhuma)
        {
            _analogicoPreso = false; // voltou ao centro: o próximo empurrão chega ao jogo
        }
        if (!_analogicoPreso)
        {
            mascara |= DirecionalDoAnalogico.Mascara(direcao);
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
        if (AnalogicoNoDirecional)
        {
            return 0; // o analógico já chega como D-pad: nada de entrada dupla (§6.4)
        }
        var controle = Cru(porta, indice, id);
        return controle != 0 ? controle : TecladoJogo?.Analogico(porta, indice, id) ?? 0;
    }

    /// <summary>A direção do analógico esquerdo agora (nenhuma sem a flag: aí o eixo vai cru ao núcleo).</summary>
    private DirecaoAnalogico LerDirecao() =>
        AnalogicoNoDirecional ? _direcional.Atualizar(Cru(0, 0, 0), Cru(0, 0, 1)) : DirecaoAnalogico.Nenhuma;

    private short Cru(uint porta, uint indice, uint id)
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

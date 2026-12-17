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
/// (v28, T-224) Com <see cref="Turbo"/>, os botões do jogo marcados repetem enquanto segurados: o turbo vê a máscara
/// depois do mapa e do teclado do jogo (latch → atalhos → mapa → teclado → turbo → analógico) e a fase do quadro é
/// aplicada na leitura do núcleo (<see cref="Botoes"/>), para valer também com núcleo que não chama o <c>input_poll</c>.
/// Atalhos, combos, o painel e o <see cref="Armar"/> leem a entrada sem turbo.
/// </summary>
/// <param name="latchLigado">Desligado só para o controle negativo do spike T-009 (<c>--sem-latch</c>).</param>
internal sealed class EntradaComLatch(IReadOnlyList<IEntradaRetroPad> fontes, bool latchLigado = true) : IEntradaRetroPad
{
    private readonly Latch _latch = new();
    private readonly DirecionalDoAnalogico _direcional = new();
    private bool _analogicoPreso;
    private ushort _mascara;
    private ushort _visto;

    /// <summary>(v10, T-159) <c>entrada.analogicoNoDirecional</c> do pedido: sistema cujo controle não tem analógico.</summary>
    public bool AnalogicoNoDirecional { get; init; }

    /// <summary>A direção derivada do analógico na última leitura (o <c>--diagnostico</c> e os testes leem).</summary>
    public DirecaoAnalogico Direcao => _direcional.Atual;

    /// <summary>
    /// Avisa cada mudança do que chega ao núcleo (o spike registra no log para provar o latch; com turbo, a rajada
    /// aparece aqui quadro a quadro, como o núcleo lê).
    /// </summary>
    public Action<ushort>? MudouNoNucleo { get; set; }

    public ushort Presos => _latch.Presos;

    /// <summary>
    /// Atalhos do contrato v6 (T-032): retém os botões dos combos e devolve as ações; nulo nos modos dos spikes, e o
    /// controle passa direto.
    /// </summary>
    public MaquinaAtalhos? Atalhos { get; set; }

    public EntradaTecladoJogo? TecladoJogo { get; init; }

    public MapaControleJogo? ControleJogo { get; init; }

    /// <summary>(v28, T-224) Os botões do jogo com turbo; nulo = sem turbo (o filtro nem é montado).</summary>
    public Turbo? Turbo { get; init; }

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
        // O turbo vê o botão do jogo (venha do controle, remapeado ou não, ou da tecla); a fase entra na leitura do núcleo.
        Turbo?.Observar(mascara);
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
        _mascara = mascara;
        Avisar(Turbo?.Previa(mascara) ?? mascara);
    }

    public ushort Botoes(uint porta)
    {
        if (porta != 0)
        {
            return 0;
        }
        if (Turbo is null)
        {
            return _mascara;
        }
        var visto = Turbo.Aplicar(_mascara); // a fase do quadro corrente (§6.4 "Turbo")
        Avisar(visto);
        return visto;
    }

    public short Analogico(uint porta, uint indice, uint id)
    {
        if (AnalogicoNoDirecional)
        {
            return 0; // o analógico já chega como D-pad: nada de entrada dupla (§6.4)
        }
        var controle = Cru(porta, indice, id);
        return controle != 0 ? controle : TecladoJogo?.Analogico(porta, indice, id) ?? 0;
    }

    private void Avisar(ushort visto)
    {
        if (visto != _visto)
        {
            _visto = visto;
            MudouNoNucleo?.Invoke(visto);
        }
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

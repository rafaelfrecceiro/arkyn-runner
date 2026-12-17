// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Contrato.Ponte;

namespace Arkyn.Runner.Entrada;

/// <summary>
/// (v28, F21, ADR-029; T-224) Turbo: um botão DO JOGO marcado repete enquanto está segurado, contado em quadros do
/// núcleo (§6.4 "Turbo"). Filtro puro, sem SDL: o <see cref="EntradaComLatch"/> informa a máscara montada (depois do
/// mapa e do teclado do jogo) em <see cref="Observar"/> e aplica a fase na leitura do núcleo (<see cref="Aplicar"/>); o
/// <see cref="Laco.PassoQuadro"/> chama <see cref="Avancar"/> antes de cada <c>retro_run</c> de jogo (nunca no
/// <c>Atualizar</c>, que roda também na volta do laço e em cada <c>input_poll</c>, nem no quadro mudo do rewind).
/// </summary>
/// <remarks>
/// Cada botão tem o seu quadro de aperto. No quadro <c>k</c> desde o aperto ele chega apertado se
/// <c>k &lt; AtrasoQuadros</c> ou se <c>(k − AtrasoQuadros) % (QuadrosApertado + QuadrosSolto) &lt; QuadrosApertado</c>
/// (com 2 e 2, apertado em 0–1, solto em 2–3...: 15 por segundo a 60 fps). O quadro 0 é sempre apertado: o toque dispara no aperto. Soltar
/// apaga o aperto na hora; o próximo começa do quadro 0. Pausado (painel, tela apagada) ou voltando no tempo, não há
/// <c>retro_run</c> de jogo e a fase não anda.
/// </remarks>
internal sealed class Turbo
{
    /// <summary>Quadros do núcleo com o botão apertado em cada ciclo.</summary>
    public const int QuadrosApertado = 2;

    /// <summary>Quadros do núcleo com o botão solto em cada ciclo (com <see cref="QuadrosApertado"/>: ~15 por segundo).</summary>
    public const int QuadrosSolto = 2;

    /// <summary>
    /// Quadros apertados direto antes da rajada. 0 = rajada desde o aperto (DU-43b = 1, decidida em 2026-12-17); com a
    /// DU-43b = 2 seria 9 (~150 ms: todo toque dá um disparo só).
    /// </summary>
    public const int AtrasoQuadros = 0;

    private const long SemQuadro = long.MinValue;

    private readonly ushort[] _bits;
    private readonly long[] _aperto; // quadro do aperto de cada botão; SemQuadro = apertado, à espera do 1º quadro
    private ushort _segurados;
    private long _quadro;

    /// <param name="botoes">Os botões do jogo com turbo (<c>entrada.botoesJogo.turbo</c>, já validado).</param>
    public Turbo(IEnumerable<BotaoPad> botoes)
    {
        Botoes = [.. botoes.Distinct()];
        _bits = [.. Botoes.Select(MaquinaAtalhos.Bit)];
        _aperto = new long[_bits.Length];
    }

    /// <summary>Os botões com turbo, na ordem do pedido.</summary>
    public IReadOnlyList<BotaoPad> Botoes { get; }

    /// <summary>Os bits dos botões com turbo (bit n = RETRO_DEVICE_ID_JOYPAD n).</summary>
    public ushort Mascara => (ushort)_bits.Aggregate(0, (m, b) => m | b);

    /// <summary>Apertado no quadro <paramref name="k"/> desde o aperto?</summary>
    public static bool Apertado(long k) => k < AtrasoQuadros || (k - AtrasoQuadros) % (QuadrosApertado + QuadrosSolto) < QuadrosApertado;

    /// <summary>
    /// A linha do log no início da sessão (<c>turbo: A, B</c> ou <c>turbo: nenhum</c>), com os nomes do contrato.
    /// </summary>
    public static string Linha(IReadOnlyList<BotaoPad>? botoes) =>
        "turbo: " + (botoes is { Count: > 0 } ? string.Join(", ", botoes.Select(Nome)) : "nenhum");

    /// <summary>Um <c>retro_run</c> de jogo vai começar: a fase de cada botão segurado anda um quadro.</summary>
    public void Avancar()
    {
        _quadro++;
        for (var i = 0; i < _bits.Length; i++)
        {
            if ((_segurados & _bits[i]) != 0 && _aperto[i] == SemQuadro)
            {
                _aperto[i] = _quadro; // apertado entre dois quadros: este é o quadro 0
            }
        }
    }

    /// <summary>A máscara montada mudou (ou foi relida): aperto novo espera o 1º quadro; soltar apaga o aperto.</summary>
    public void Observar(ushort mascara)
    {
        for (var i = 0; i < _bits.Length; i++)
        {
            var agora = (mascara & _bits[i]) != 0;
            var antes = (_segurados & _bits[i]) != 0;
            if (agora && !antes)
            {
                _aperto[i] = SemQuadro;
            }
        }
        _segurados = (ushort)(mascara & Mascara);
    }

    /// <summary>
    /// O que o núcleo vê no quadro corrente. Aperto ainda sem quadro (visto no <c>input_poll</c> deste <c>retro_run</c>)
    /// fica preso a este quadro, que é o 0.
    /// </summary>
    public ushort Aplicar(ushort mascara) => Fase(mascara, prender: true);

    /// <summary>
    /// Como <see cref="Aplicar"/>, sem prender o aperto a um quadro (a leitura fora do núcleo: o aviso do que mudou).
    /// </summary>
    public ushort Previa(ushort mascara) => Fase(mascara, prender: false);

    private ushort Fase(ushort mascara, bool prender)
    {
        for (var i = 0; i < _bits.Length; i++)
        {
            if ((mascara & _bits[i]) == 0)
            {
                continue;
            }
            if (_aperto[i] == SemQuadro)
            {
                if (prender)
                {
                    _aperto[i] = _quadro;
                }
                continue; // quadro 0: apertado
            }
            if (!Apertado(_quadro - _aperto[i]))
            {
                mascara &= (ushort)~_bits[i];
            }
        }
        return mascara;
    }

    private static string Nome(BotaoPad b) => System.Text.Json.JsonSerializer.Serialize(b, JsonPonte.Opcoes).Trim('"');
}

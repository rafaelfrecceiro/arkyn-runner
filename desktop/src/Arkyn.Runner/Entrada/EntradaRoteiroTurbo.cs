// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using System.Globalization;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Runner.Diagnostico;

namespace Arkyn.Runner.Entrada;

/// <summary>
/// <c>--turbo-roteiro</c> (aceite da T-224 sem controle no PC): segura o A do controle de 1 a 5 s (a 1×) e de 7 a 11 s
/// (a 2×, que o <see cref="Laco.ModoRoteiroTurbo"/> liga aos 6 s), pelo mesmo caminho do controle (latch, atalhos, mapa,
/// turbo). Relógio a partir da primeira leitura. Com o turbo no A do pedido, o núcleo vê a rajada; o decorador
/// <see cref="Contador"/> conta os apertos que o núcleo leu em cada trecho.
/// </summary>
internal sealed class EntradaRoteiroTurbo : IEntradaRetroPad
{
    public static readonly (double De, double Ate, int Velocidade)[] Trechos = [(1.0, 5.0, 1), (7.0, 11.0, 2)];

    public const double InicioDo2x = 6.0;

    private static readonly ushort BotaoA = MaquinaAtalhos.Bit(BotaoPad.A);

    private ushort _atual;

    public Stopwatch? Relogio { get; private set; }

    public double Agora => Relogio?.Elapsed.TotalSeconds ?? 0;

    public void Atualizar()
    {
        Relogio ??= Stopwatch.StartNew();
        var s = Agora;
        _atual = Trechos.Any(t => s >= t.De && s < t.Ate) ? BotaoA : (ushort)0;
    }

    public ushort Botoes(uint porta) => porta == 0 ? _atual : (ushort)0;

    public short Analogico(uint porta, uint indice, uint id) => 0;

    /// <summary>
    /// A entrada que o núcleo vê, contando os apertos do A (0 → 1 na leitura do <c>input_state</c>) dentro de cada trecho;
    /// o resumo vai ao log depois do último.
    /// </summary>
    public sealed class Contador(IEntradaRetroPad entrada, EntradaRoteiroTurbo roteiro) : IEntradaRetroPad
    {
        private readonly int[] _apertos = new int[Trechos.Length];
        private bool _anterior;
        private bool _resumido;

        public void Atualizar() => entrada.Atualizar();

        public ushort Botoes(uint porta)
        {
            var b = entrada.Botoes(porta);
            if (porta == 0)
            {
                var a = (b & BotaoA) != 0;
                if (a && !_anterior)
                {
                    var s = roteiro.Agora;
                    for (var i = 0; i < Trechos.Length; i++)
                    {
                        if (s >= Trechos[i].De && s < Trechos[i].Ate + 0.05)
                        {
                            _apertos[i]++;
                        }
                    }
                }
                _anterior = a;
            }
            return b;
        }

        public short Analogico(uint porta, uint indice, uint id) => entrada.Analogico(porta, indice, id);

        /// <summary>Depois do último trecho, uma linha por trecho: apertos vistos pelo núcleo e apertos por segundo.</summary>
        public void TalvezResumir()
        {
            if (_resumido || roteiro.Agora < Trechos[^1].Ate + 0.5)
            {
                return;
            }
            _resumido = true;
            for (var i = 0; i < Trechos.Length; i++)
            {
                var (de, ate, velocidade) = Trechos[i];
                Log.Info(string.Create(CultureInfo.InvariantCulture,
                    $"turbo-roteiro: {velocidade}x, A segurado {ate - de:0.0} s: {_apertos[i]} apertos vistos pelo núcleo = {_apertos[i] / (ate - de):0.0} por segundo"));
            }
        }
    }
}

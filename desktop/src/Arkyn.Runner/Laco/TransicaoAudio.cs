// SPDX-License-Identifier: GPL-2.0-or-later
namespace Arkyn.Runner.Laco;

/// <summary>
/// Passagem sem estalo entre o som do jogo e o silêncio (aceleração e rewind são mudos, §6.4; o painel também).
/// Cortar o som de uma vez cria um degrau na onda (do valor da última amostra para zero), e voltar cria outro: os dois
/// soam como um clique. Aqui, ao entrar no silêncio, a última amostra enviada desce em rampa até zero; ao voltar, o
/// começo do som sobe em rampa de zero até o volume cheio. As rampas duram <see cref="AmostrasRampa"/> pares estéreo
/// (~5 ms). Não aloca depois do primeiro uso; não é thread-safe (roda na thread do laço, como o núcleo).
/// </summary>
internal sealed class TransicaoAudio
{
    private short[] _buffer = new short[4096];
    private short _ultimoL;
    private short _ultimoR;
    private bool _mudo = true;      // o laço começa com a fila de silêncio
    private int _subindo;           // pares já entregues da rampa de entrada (== AmostrasRampa: volume cheio)

    public TransicaoAudio(int taxa, double msRampa = 5)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(taxa);
        AmostrasRampa = Math.Max(1, (int)Math.Round(taxa * msRampa / 1000));
        _subindo = AmostrasRampa;
    }

    /// <summary>Pares estéreo de cada rampa.</summary>
    public int AmostrasRampa { get; }

    /// <summary>Se o último bloco entregue foi silêncio.</summary>
    public bool Mudo => _mudo;

    /// <summary>
    /// Som do jogo (L,R intercalados) pronto para a fila: igual à entrada, salvo o começo depois de um silêncio, que
    /// sobe em rampa (a rampa continua no bloco seguinte se este for curto).
    /// </summary>
    public ReadOnlySpan<short> Som(ReadOnlySpan<short> amostras)
    {
        if (amostras.Length < 2)
        {
            return amostras;
        }
        if (_mudo)
        {
            _mudo = false;
            _subindo = 0;
        }
        ReadOnlySpan<short> saida = amostras;
        if (_subindo < AmostrasRampa)
        {
            var destino = Garantir(amostras.Length);
            amostras.CopyTo(destino);
            var pares = amostras.Length / 2;
            for (var i = 0; i < pares && _subindo < AmostrasRampa; i++, _subindo++)
            {
                var g = (double)_subindo / AmostrasRampa;
                destino[2 * i] = (short)(destino[2 * i] * g);
                destino[(2 * i) + 1] = (short)(destino[(2 * i) + 1] * g);
            }
            saida = destino;
        }
        _ultimoL = saida[^2];
        _ultimoR = saida[^1];
        return saida;
    }

    /// <summary>
    /// <paramref name="pares"/> pares estéreo de silêncio. Logo depois de som, os primeiros descem em rampa da última
    /// amostra enviada até zero (sem mudar a duração).
    /// </summary>
    public ReadOnlySpan<short> Silencio(int pares)
    {
        if (pares <= 0)
        {
            return [];
        }
        var destino = Garantir(pares * 2);
        destino.Clear();
        if (!_mudo)
        {
            _mudo = true;
            var n = Math.Min(pares, AmostrasRampa);
            for (var i = 0; i < n; i++)
            {
                var g = 1 - ((double)(i + 1) / AmostrasRampa);
                destino[2 * i] = (short)(_ultimoL * g);
                destino[(2 * i) + 1] = (short)(_ultimoR * g);
            }
            _ultimoL = 0;
            _ultimoR = 0;
        }
        return destino;
    }

    private Span<short> Garantir(int tamanho)
    {
        if (_buffer.Length < tamanho)
        {
            _buffer = new short[Math.Max(tamanho, _buffer.Length * 2)];
        }
        return _buffer.AsSpan(0, tamanho);
    }
}

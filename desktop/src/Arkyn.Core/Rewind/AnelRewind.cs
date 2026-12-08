// SPDX-License-Identifier: MIT
using System.Numerics;
using System.Runtime.InteropServices;
using K4os.Compression.LZ4;

namespace Arkyn.Core.Rewind;

/// <summary>
/// Anel de rewind em memória (§6.4): a cada <see cref="CapturasPorChave"/> capturas guarda o estado completo
/// (a "chave", comprimida com LZ4) e, entre elas, só o XOR do estado com a chave do seu segmento, comprimido com
/// LZ4. O XOR de dois estados próximos é quase todo zero, e o LZ4 o reduz a poucos KB.
/// <para>
/// Delta contra a chave (e não contra o estado anterior): qualquer captura se reconstrói com 1 descompressão + 1 XOR,
/// sem cadeia, e o descarte é por segmento inteiro (os deltas de um segmento só dependem da chave dele).
/// </para>
/// <para>
/// <see cref="BytesUsados"/> conta as capturas guardadas e os buffers de trabalho, e nunca passa de
/// <see cref="TetoBytes"/>: ao estourar, o segmento mais antigo sai. Se um segmento sozinho não cabe, o anel recomeça
/// do estado atual. Não é thread-safe: roda na thread principal do Runner, como o núcleo.
/// </para>
/// <para>
/// <see cref="LimiteCapturas"/> (T-030) é o orçamento de tempo (30 s de relógio ÷ intervalo): passou dele, o
/// segmento mais antigo sai, desde que o que sobra ainda cubra o limite (o anel fica entre o limite e o limite + 1
/// segmento). Cada captura leva uma <c>marca</c> do chamador (a posição no jogo, em quadros), devolvida ao desempilhar.
/// </para>
/// </summary>
public sealed class AnelRewind
{
    private readonly byte[] _chave;   // chave do segmento mais novo, descomprimida
    private readonly byte[] _xor;     // trabalho: XOR e descompressão
    private readonly byte[] _lz4;     // trabalho: saída do compressor
    private Entrada[] _entradas = new Entrada[64];
    private int _inicio;
    private int _noSegmento;          // capturas no segmento mais novo (a chave conta)

    public AnelRewind(int tamanhoEstado, int capturasPorChave, long tetoBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tamanhoEstado);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capturasPorChave);
        TamanhoEstado = tamanhoEstado;
        CapturasPorChave = capturasPorChave;
        TetoBytes = tetoBytes;
        _chave = new byte[tamanhoEstado];
        _xor = new byte[tamanhoEstado];
        _lz4 = new byte[LZ4Codec.MaximumOutputSize(tamanhoEstado)];
        BytesBuffers = _chave.Length + _xor.Length + _lz4.Length;
        if (BytesBuffers >= tetoBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(tetoBytes), $"O teto ({tetoBytes} bytes) não cobre nem os buffers de trabalho ({BytesBuffers} bytes).");
        }
    }

    public int TamanhoEstado { get; }
    public int CapturasPorChave { get; }
    public long TetoBytes { get; }

    /// <summary>Buffers de trabalho fixos (chave descomprimida, XOR e saída do LZ4).</summary>
    public long BytesBuffers { get; }

    /// <summary>Soma das capturas comprimidas guardadas.</summary>
    public long BytesCapturas { get; private set; }

    /// <summary>Memória do anel: capturas + buffers. Nunca passa de <see cref="TetoBytes"/>.</summary>
    public long BytesUsados => BytesCapturas + BytesBuffers;

    public int Quantidade { get; private set; }
    public int Segmentos { get; private set; }

    /// <summary>Capturas descartadas por falta de espaço desde a criação (o chamador decide se aumenta o intervalo).</summary>
    public long Descartadas { get; private set; }

    /// <summary>
    /// Quantas capturas o anel precisa cobrir (o orçamento de tempo); 0 = sem limite, só o teto de memória.
    /// Mudar não descarta na hora: vale a partir da próxima captura.
    /// </summary>
    public int LimiteCapturas
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            field = value;
        }
    }

    /// <summary>Capturas que saíram por passar do <see cref="LimiteCapturas"/> (fora de <see cref="Descartadas"/>).</summary>
    public long DescartadasPorTempo { get; private set; }

    /// <summary>Marca da captura mais nova (0 com o anel vazio).</summary>
    public long MarcaMaisNova => Quantidade == 0 ? 0 : Em(Quantidade - 1).Marca;

    /// <summary>Marca da captura mais antiga (0 com o anel vazio).</summary>
    public long MarcaMaisAntiga => Quantidade == 0 ? 0 : Em(0).Marca;

    /// <summary>
    /// Guarda o estado como a captura mais nova, com a <paramref name="marca"/> do chamador. Falso se nem uma chave
    /// sozinha cabe no teto (o anel fica vazio).
    /// </summary>
    public bool Empilhar(ReadOnlySpan<byte> estado, long marca = 0)
    {
        if (estado.Length != TamanhoEstado)
        {
            throw new ArgumentException($"Estado de {estado.Length} bytes; o anel é de {TamanhoEstado}.", nameof(estado));
        }
        var chave = Quantidade == 0 || _noSegmento >= CapturasPorChave;
        byte[] dados;
        if (chave)
        {
            dados = Comprimir(estado);
        }
        else
        {
            Xor(estado, _chave, _xor);
            dados = Comprimir(_xor);
        }

        if (!chave && BytesBuffers + dados.Length > TetoBytes)
        {
            chave = true; // o delta não cabe nem sozinho: recomeça desta captura
            dados = Comprimir(estado);
        }
        if (BytesBuffers + dados.Length > TetoBytes)
        {
            Descartadas += Quantidade;
            Limpar();
            return false;
        }

        if (chave)
        {
            estado.CopyTo(_chave);
            Segmentos++;
            _noSegmento = 0;
        }
        Adicionar(new Entrada(dados, chave, marca));
        _noSegmento++;

        // Orçamento de tempo: o segmento mais antigo sai quando o resto ainda cobre o limite.
        while (LimiteCapturas > 0 && Quantidade > LimiteCapturas && Segmentos > 1
            && Quantidade - TamanhoSegmentoMaisAntigo() >= LimiteCapturas)
        {
            DescartadasPorTempo += DescartarSegmentoMaisAntigo();
        }

        while (BytesUsados > TetoBytes)
        {
            if (Segmentos > 1)
            {
                Descartadas += DescartarSegmentoMaisAntigo();
                continue;
            }
            // Um segmento só e ainda estourou: fica só a captura atual, como chave nova.
            Descartadas += Quantidade - 1;
            Limpar();
            return Empilhar(estado, marca);
        }
        return true;
    }

    /// <summary>Tira a captura mais nova e a escreve em <paramref name="destino"/>. Falso se o anel está vazio.</summary>
    public bool Desempilhar(Span<byte> destino) => Desempilhar(destino, out _);

    /// <summary>
    /// Tira a captura mais nova, escreve em <paramref name="destino"/> e devolve a <paramref name="marca"/> dela.
    /// Falso se o anel está vazio.
    /// </summary>
    public bool Desempilhar(Span<byte> destino, out long marca)
    {
        marca = 0;
        if (Quantidade == 0)
        {
            return false;
        }
        if (destino.Length < TamanhoEstado)
        {
            throw new ArgumentException("Destino menor que o estado.", nameof(destino));
        }
        var e = Remover();
        marca = e.Marca;
        if (e.Chave)
        {
            _chave.CopyTo(destino);
            Segmentos--;
            CarregarChaveDoSegmentoMaisNovo();
        }
        else
        {
            Descomprimir(e.Dados, _xor);
            Xor(_xor, _chave, destino);
            _noSegmento--;
        }
        return true;
    }

    public void Limpar()
    {
        Array.Clear(_entradas);
        _inicio = 0;
        Quantidade = 0;
        Segmentos = 0;
        _noSegmento = 0;
        BytesCapturas = 0;
    }

    /// <summary><paramref name="destino"/> = <paramref name="a"/> XOR <paramref name="b"/>, vetorizado.</summary>
    public static void Xor(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, Span<byte> destino)
    {
        var i = 0;
        if (Vector.IsHardwareAccelerated && a.Length >= Vector<byte>.Count)
        {
            var va = MemoryMarshal.Cast<byte, Vector<byte>>(a);
            var vb = MemoryMarshal.Cast<byte, Vector<byte>>(b[..a.Length]);
            var vd = MemoryMarshal.Cast<byte, Vector<byte>>(destino[..a.Length]);
            for (var k = 0; k < va.Length; k++)
            {
                vd[k] = va[k] ^ vb[k];
            }
            i = va.Length * Vector<byte>.Count;
        }
        for (; i < a.Length; i++)
        {
            destino[i] = (byte)(a[i] ^ b[i]);
        }
    }

    private byte[] Comprimir(ReadOnlySpan<byte> origem)
    {
        var n = LZ4Codec.Encode(origem, _lz4, LZ4Level.L00_FAST);
        if (n <= 0)
        {
            throw new InvalidOperationException("LZ4 falhou ao comprimir.");
        }
        return _lz4.AsSpan(0, n).ToArray();
    }

    private void Descomprimir(byte[] dados, Span<byte> destino)
    {
        var n = LZ4Codec.Decode(dados, destino[..TamanhoEstado]);
        if (n != TamanhoEstado)
        {
            throw new InvalidOperationException($"LZ4 devolveu {n} bytes; esperado {TamanhoEstado}.");
        }
    }

    private void CarregarChaveDoSegmentoMaisNovo()
    {
        if (Quantidade == 0)
        {
            _noSegmento = 0;
            return;
        }
        var i = Quantidade - 1;
        while (!Em(i).Chave)
        {
            i--;
        }
        Descomprimir(Em(i).Dados, _chave);
        _noSegmento = Quantidade - i;
    }

    /// <summary>Tira o segmento mais antigo (a chave e os deltas dela) e devolve quantas capturas saíram.</summary>
    private int DescartarSegmentoMaisAntigo()
    {
        var n = 0;
        do
        {
            var e = _entradas[_inicio];
            _entradas[_inicio] = default;
            _inicio = (_inicio + 1) % _entradas.Length;
            Quantidade--;
            BytesCapturas -= e.Dados.Length;
            n++;
        }
        while (Quantidade > 0 && !Em(0).Chave);
        Segmentos--;
        return n;
    }

    /// <summary>Capturas do segmento mais antigo (a chave e os deltas até a próxima chave).</summary>
    private int TamanhoSegmentoMaisAntigo()
    {
        var i = 1;
        while (i < Quantidade && !Em(i).Chave)
        {
            i++;
        }
        return i;
    }

    private ref Entrada Em(int i) => ref _entradas[(_inicio + i) % _entradas.Length];

    private void Adicionar(Entrada e)
    {
        if (Quantidade == _entradas.Length)
        {
            var nova = new Entrada[_entradas.Length * 2];
            for (var i = 0; i < Quantidade; i++)
            {
                nova[i] = Em(i);
            }
            _entradas = nova;
            _inicio = 0;
        }
        Em(Quantidade) = e;
        Quantidade++;
        BytesCapturas += e.Dados.Length;
    }

    private Entrada Remover()
    {
        ref var r = ref Em(Quantidade - 1);
        var e = r;
        r = default;
        Quantidade--;
        BytesCapturas -= e.Dados.Length;
        return e;
    }

    private readonly record struct Entrada(byte[] Dados, bool Chave, long Marca);
}

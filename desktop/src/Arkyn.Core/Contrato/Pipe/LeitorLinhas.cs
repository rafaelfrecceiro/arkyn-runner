// SPDX-License-Identifier: MIT
using System.Text;

namespace Arkyn.Core.Contrato.Pipe;

/// <summary>
/// Uma linha do pipe: o texto, ou o motivo de ter sido descartada (grande demais ou UTF-8 inválido). Linha descartada
/// é bug nosso e vai para o log de erro; a sessão segue (§7.2 v2).
/// </summary>
public readonly record struct LinhaPipe(string? Texto, string? Problema)
{
    public bool Valida => Texto is not null;
}

/// <summary>
/// Lê linhas UTF-8 terminadas em <c>\n</c> de um fluxo (os dois lados do pipe), com teto de
/// <see cref="JsonPipe.TamanhoMaximoLinha"/> bytes: uma linha maior é descartada inteira sem ser guardada na memória,
/// e a leitura continua na próxima. O <see cref="StreamReader.ReadLine"/> não tem teto (um lado com defeito faria o
/// outro crescer sem limite) e aceita <c>\r</c> sozinho como fim de linha, o que o contrato não prevê.
/// </summary>
public sealed class LeitorLinhas(Stream fluxo, int maximo = JsonPipe.TamanhoMaximoLinha)
{
    private static readonly UTF8Encoding Utf8Estrito = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly byte[] _buffer = new byte[16 * 1024];
    private readonly MemoryStream _linha = new();
    private int _inicio;
    private int _fim;
    private long _descartados = -1; // ≥ 0 = descartando a linha atual (bytes contados até aqui)

    /// <summary>A próxima linha, ou nulo no fim do fluxo. Um resto sem <c>\n</c> no fim vira a última linha.</summary>
    public LinhaPipe? Ler()
    {
        while (true)
        {
            if (TentarExtrair(out var linha))
            {
                return linha;
            }
            var lidos = fluxo.Read(_buffer, 0, _buffer.Length);
            if (lidos == 0)
            {
                return Terminar();
            }
            (_inicio, _fim) = (0, lidos);
        }
    }

    /// <inheritdoc cref="Ler"/>
    public async ValueTask<LinhaPipe?> LerAsync(CancellationToken ct)
    {
        while (true)
        {
            if (TentarExtrair(out var linha))
            {
                return linha;
            }
            var lidos = await fluxo.ReadAsync(_buffer, ct).ConfigureAwait(false);
            if (lidos == 0)
            {
                return Terminar();
            }
            (_inicio, _fim) = (0, lidos);
        }
    }

    private bool TentarExtrair(out LinhaPipe linha)
    {
        linha = default;
        if (_inicio >= _fim)
        {
            return false;
        }
        var resto = _buffer.AsSpan(_inicio, _fim - _inicio);
        var nl = resto.IndexOf((byte)'\n');
        var pedaco = nl >= 0 ? resto[..nl] : resto;
        _inicio += nl >= 0 ? nl + 1 : resto.Length;
        Acumular(pedaco);
        if (nl < 0)
        {
            return false;
        }
        linha = Fechar();
        return true;
    }

    private void Acumular(ReadOnlySpan<byte> pedaco)
    {
        if (_descartados >= 0)
        {
            _descartados += pedaco.Length;
            return;
        }
        if (_linha.Length + pedaco.Length > maximo)
        {
            _descartados = _linha.Length + pedaco.Length;
            _linha.SetLength(0);
            return;
        }
        _linha.Write(pedaco);
    }

    private LinhaPipe Fechar()
    {
        if (_descartados >= 0)
        {
            var bytes = _descartados;
            _descartados = -1;
            return new LinhaPipe(null, $"linha de {bytes:N0} bytes, acima do teto de {maximo:N0}");
        }
        try
        {
            return new LinhaPipe(Utf8Estrito.GetString(_linha.GetBuffer(), 0, (int)_linha.Length), null);
        }
        catch (DecoderFallbackException)
        {
            return new LinhaPipe(null, "linha com UTF-8 inválido");
        }
        finally
        {
            _linha.SetLength(0);
        }
    }

    private LinhaPipe? Terminar() => _linha.Length > 0 || _descartados >= 0 ? Fechar() : null;
}

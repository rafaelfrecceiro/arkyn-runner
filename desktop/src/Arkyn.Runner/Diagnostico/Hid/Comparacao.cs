// SPDX-License-Identifier: GPL-2.0-or-later
using System.Globalization;
using System.Text;

namespace Arkyn.Runner.Diagnostico.Hid;

/// <summary>Um byte que mudou entre dois relatórios seguidos do mesmo id.</summary>
internal readonly record struct ByteMudou(int Indice, byte Antes, byte Depois);

/// <summary>Resultado da comparação: o primeiro relatório de cada id é "inicial"; os outros trazem os bytes que mudaram.</summary>
internal sealed record Diferenca(bool Inicial, IReadOnlyList<ByteMudou> Bytes)
{
    public const int MaxNaLinha = 12;

    /// <summary><c>inicial</c> ou <c>mudou b03:00>01 b07:00>20</c> (no máximo 12; o resto vira <c>+N</c>).</summary>
    public string Texto()
    {
        if (Inicial)
        {
            return "inicial";
        }
        var sb = new StringBuilder("mudou");
        foreach (var b in Bytes.Take(MaxNaLinha))
        {
            sb.Append(CultureInfo.InvariantCulture, $" b{b.Indice:00}:{b.Antes:X2}>{b.Depois:X2}");
        }
        if (Bytes.Count > MaxNaLinha)
        {
            sb.Append(CultureInfo.InvariantCulture, $" +{Bytes.Count - MaxNaLinha}");
        }
        return sb.ToString();
    }
}

/// <summary>
/// Guarda o último relatório de cada coleção e id (o byte 0, que o Windows põe como 0 quando o descritor não usa
/// ids) e diz o que mudou. Relatório igual ao anterior não vira linha: o arquivo fica só com o que os botões mexem.
/// </summary>
internal sealed class ComparadorRelatorios
{
    private readonly Dictionary<(int Colecao, byte Id), byte[]> _ultimos = [];

    /// <summary>Nulo se o relatório é igual ao último do mesmo id.</summary>
    public Diferenca? Comparar(int colecao, ReadOnlySpan<byte> dados)
    {
        var chave = (colecao, dados.Length > 0 ? dados[0] : (byte)0);
        if (!_ultimos.TryGetValue(chave, out var anterior))
        {
            _ultimos[chave] = dados.ToArray();
            return new Diferenca(true, []);
        }
        if (anterior.AsSpan().SequenceEqual(dados))
        {
            return null;
        }
        var bytes = new List<ByteMudou>();
        for (var i = 0; i < Math.Max(anterior.Length, dados.Length); i++)
        {
            var antes = i < anterior.Length ? anterior[i] : (byte)0;
            var depois = i < dados.Length ? dados[i] : (byte)0;
            if (antes != depois)
            {
                bytes.Add(new ByteMudou(i, antes, depois));
            }
        }
        _ultimos[chave] = dados.ToArray();
        return new Diferenca(false, bytes);
    }
}

/// <summary>
/// O que aconteceu em cada passo do roteiro: quantas vezes cada fonte apareceu e, no HID, quais bytes mudaram. É a
/// primeira coisa a ler no arquivo: "no passo de M1, a coleção #3 mudou o byte 5" responde a P-3 (ADR-018).
/// </summary>
internal sealed class ResumoPassos
{
    private readonly SortedDictionary<int, SortedDictionary<string, Contagem>> _passos = [];

    public void Anotar(int passo, string fonte, IEnumerable<int>? bytes = null)
    {
        if (!_passos.TryGetValue(passo, out var fontes))
        {
            fontes = new SortedDictionary<string, Contagem>(StringComparer.Ordinal);
            _passos[passo] = fontes;
        }
        if (!fontes.TryGetValue(fonte, out var c))
        {
            c = new Contagem();
            fontes[fonte] = c;
        }
        c.Vezes++;
        if (bytes is not null)
        {
            c.Bytes.UnionWith(bytes);
        }
    }

    /// <summary>Uma linha por passo do roteiro (inclusive os vazios), com o texto do passo e as fontes embaixo.</summary>
    public IEnumerable<string> Linhas(IReadOnlyList<PassoRoteiro> roteiro)
    {
        for (var i = 0; i <= roteiro.Count; i++)
        {
            var temFontes = _passos.TryGetValue(i, out var fontes) && fontes.Count > 0;
            if (i == roteiro.Count && !temFontes)
            {
                break;
            }
            var cabeca = i == roteiro.Count
                ? "depois do roteiro"
                : string.Create(CultureInfo.InvariantCulture, $"passo {i + 1,2}/{roteiro.Count} {roteiro[i].Texto}");
            yield return temFontes ? cabeca : cabeca + " -> nada";
            if (!temFontes)
            {
                continue;
            }
            foreach (var (fonte, c) in fontes!)
            {
                var detalhe = c.Bytes.Count == 0 ? "" : " · bytes " + string.Join(',', c.Bytes);
                yield return string.Create(CultureInfo.InvariantCulture, $"    {fonte}: {c.Vezes}x{detalhe}");
            }
        }
    }

    private sealed class Contagem
    {
        public int Vezes { get; set; }

        public SortedSet<int> Bytes { get; } = [];
    }
}

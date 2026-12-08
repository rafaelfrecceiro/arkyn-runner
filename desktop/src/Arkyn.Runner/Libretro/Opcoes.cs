// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.InteropServices;

namespace Arkyn.Runner.Libretro;

/// <summary>
/// Opções do núcleo: o núcleo declara as chaves e os padrões (SET_VARIABLES, opções v1 ou v2) e o host responde
/// GET_VARIABLE com o valor do pedido (catálogo) ou, na falta dele, com o padrão declarado.
/// Os valores ficam em memória nativa que vive até o fim do processo, porque o núcleo guarda o ponteiro.
/// </summary>
internal sealed unsafe class Opcoes
{
    private const int MaxValores = 128; // RETRO_NUM_CORE_OPTION_VALUES_MAX

    private readonly Dictionary<string, string> _padroes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _forcadas;
    private readonly Dictionary<string, nint> _nativos = new(StringComparer.Ordinal);

    public Opcoes(IReadOnlyDictionary<string, string>? forcadas = null)
    {
        _forcadas = forcadas is null ? new(StringComparer.Ordinal) : new(forcadas, StringComparer.Ordinal);
    }

    public bool Alteradas { get; set; }

    public IReadOnlyDictionary<string, string> Padroes => _padroes;

    public string? Valor(string chave) =>
        _forcadas.TryGetValue(chave, out var v) ? v : _padroes.TryGetValue(chave, out var p) ? p : null;

    /// <summary>Formato legado: <c>"Descrição; valor1|valor2"</c>, o primeiro valor é o padrão.</summary>
    public static string? PadraoLegado(string declaracao)
    {
        var ponto = declaracao.IndexOf("; ", StringComparison.Ordinal);
        if (ponto < 0)
        {
            return null;
        }
        var valores = declaracao[(ponto + 2)..];
        var barra = valores.IndexOf('|');
        return barra < 0 ? valores : valores[..barra];
    }

    public void DeclararLegado(RetroVariable* vars)
    {
        for (var v = vars; v != null && v->Key != null; v++)
        {
            var chave = Utf8(v->Key)!;
            var padrao = v->Value == null ? null : PadraoLegado(Utf8(v->Value)!);
            if (padrao is not null)
            {
                _padroes[chave] = padrao;
            }
        }
        Alteradas = true;
    }

    /// <summary>retro_core_option_definition (v1): key, desc, info, values[128], default_value.</summary>
    public void DeclararV1(byte* definicoes) => Declarar(definicoes, ponteirosAntes: 3);

    /// <summary>retro_core_option_v2_definition: key, desc, desc_categorized, info, info_categorized, category_key, values[128], default_value.</summary>
    public void DeclararV2(byte* opcoesV2)
    {
        // retro_core_options_v2 { categories*, definitions* }
        var definicoes = ((byte**)opcoesV2)[1];
        Declarar(definicoes, ponteirosAntes: 6);
    }

    private void Declarar(byte* definicoes, int ponteirosAntes)
    {
        var tamanhoValores = MaxValores * 2 * sizeof(nint);
        var tamanho = (ponteirosAntes * sizeof(nint)) + tamanhoValores + sizeof(nint);
        for (var d = definicoes; d != null; d += tamanho)
        {
            var chave = *(byte**)d;
            if (chave == null)
            {
                break;
            }
            var valores = (byte**)(d + (ponteirosAntes * sizeof(nint)));
            var padrao = *(byte**)(d + (ponteirosAntes * sizeof(nint)) + tamanhoValores);
            var texto = padrao != null ? Utf8(padrao) : valores[0] != null ? Utf8(valores[0]) : null;
            if (texto is not null)
            {
                _padroes[Utf8(chave)!] = texto;
            }
        }
        Alteradas = true;
    }

    /// <summary>SET_VARIABLE: o próprio núcleo muda o valor de uma opção que ele declarou.</summary>
    public bool Definir(RetroVariable* variavel)
    {
        if (variavel->Key == null || variavel->Value == null)
        {
            return false;
        }
        var chave = Utf8(variavel->Key)!;
        if (!_padroes.ContainsKey(chave))
        {
            return false;
        }
        _forcadas[chave] = Utf8(variavel->Value)!;
        Alteradas = true;
        return true;
    }

    /// <summary>Responde GET_VARIABLE. Devolve falso se a chave não existe.</summary>
    public bool Responder(RetroVariable* variavel)
    {
        if (variavel == null || variavel->Key == null)
        {
            return false;
        }
        var chave = Utf8(variavel->Key)!;
        var valor = Valor(chave);
        if (valor is null)
        {
            variavel->Value = null;
            return false;
        }
        var chaveNativa = chave + "\0" + valor;
        if (!_nativos.TryGetValue(chaveNativa, out var ptr))
        {
            ptr = Marshal.StringToCoTaskMemUTF8(valor);
            _nativos[chaveNativa] = ptr;
        }
        variavel->Value = (byte*)ptr;
        return true;
    }

    private static string? Utf8(byte* p) => p == null ? null : Marshal.PtrToStringUTF8((nint)p);
}

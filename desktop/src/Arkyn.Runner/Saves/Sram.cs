// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Diagnostico;

namespace Arkyn.Runner.Saves;

/// <summary>
/// Memória salva do cartucho (<c>RETRO_MEMORY_SAVE_RAM</c>) em <c>&lt;saves&gt;\&lt;chave&gt;.srm</c> (§4.1, §6.4):
/// volta para a memória do núcleo logo depois do <c>retro_load_game</c> e é gravada de forma atômica ao sair, ao abrir
/// o painel e a cada 30 s se mudou. Núcleo sem SAVE_RAM (tamanho 0) = nada a fazer.
/// </summary>
internal sealed class Sram(string caminho, GravadorSaves gravador)
{
    public const double IntervaloS = 30;

    private byte[]? _gravado;
    private double _proxima = IntervaloS;

    public string Caminho { get; } = caminho;

    /// <summary>Copia o <c>.srm</c> para a memória do núcleo. Tamanho diferente: copia o que cabe e avisa.</summary>
    public void Carregar(Span<byte> memoria)
    {
        if (memoria.IsEmpty)
        {
            return;
        }
        if (!File.Exists(Caminho))
        {
            _gravado = memoria.ToArray(); // estado inicial: só grava quando o jogo escrever algo
            Log.Info($"SRAM: {memoria.Length:N0} bytes, sem .srm ainda ({Caminho}).");
            return;
        }
        var dados = File.ReadAllBytes(Caminho);
        if (dados.Length != memoria.Length)
        {
            Log.Aviso($"SRAM: o .srm tem {dados.Length:N0} bytes e o núcleo espera {memoria.Length:N0}; copiando o que cabe.");
        }
        dados.AsSpan(0, Math.Min(dados.Length, memoria.Length)).CopyTo(memoria);
        _gravado = memoria.ToArray();
        Log.Info($"SRAM: {dados.Length:N0} bytes carregados de {Caminho}.");
    }

    /// <summary>A cada volta do laço: a cada <see cref="IntervaloS"/> s de relógio, grava se mudou.</summary>
    public void Talvez(ReadOnlySpan<byte> memoria, double agoraS)
    {
        if (agoraS < _proxima)
        {
            return;
        }
        _proxima = agoraS + IntervaloS;
        Gravar(memoria);
    }

    /// <summary>Grava (em segundo plano) se a memória mudou desde a última gravação. Verdadeiro = enfileirou.</summary>
    public bool Gravar(ReadOnlySpan<byte> memoria)
    {
        if (memoria.IsEmpty || (_gravado is not null && memoria.SequenceEqual(_gravado)))
        {
            return false;
        }
        _gravado = memoria.ToArray();
        _ = gravador.Enfileirar(Caminho, _gravado.ToArray());
        Log.Info($"SRAM: {memoria.Length:N0} bytes mudaram; gravando {Caminho}.");
        return true;
    }
}

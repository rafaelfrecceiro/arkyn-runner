// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Core.Slots;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Libretro;
using Arkyn.Runner.Painel;

namespace Arkyn.Runner.Saves;

/// <summary>De onde vem o estado do jogo: o núcleo de verdade ou o falso do modo de teste do pipe (T-021).</summary>
internal interface IFonteEstado
{
    /// <summary><c>retro_serialize</c> numa cópia nova. Nulo = o núcleo recusou.</summary>
    byte[]? Serializar();

    /// <summary><c>retro_unserialize</c>. Falso = o núcleo recusou.</summary>
    bool Desserializar(ReadOnlySpan<byte> estado);

    /// <summary>Copia o quadro atual agora e devolve quem o codifica em PNG depois (na thread de saves).</summary>
    Func<byte[]> CapturarPng();
}

internal sealed class FonteEstadoNucleo(Nucleo nucleo) : IFonteEstado
{
    public byte[]? Serializar()
    {
        try
        {
            return nucleo.TamanhoEstado > 0 ? nucleo.Serializar() : null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    public bool Desserializar(ReadOnlySpan<byte> estado) => nucleo.Desserializar(estado);

    public Func<byte[]> CapturarPng()
    {
        var (largura, altura, formato) = (nucleo.LarguraQuadro, nucleo.AlturaQuadro, nucleo.Formato);
        if (largura <= 0)
        {
            return static () => [];
        }
        var quadro = nucleo.Quadro.ToArray();
        return () => QuadroPng.Codificar(quadro, largura, altura, formato);
    }
}

/// <summary>
/// Slots do jogo no Runner (T-020, §4.4/§6.4) sobre o <see cref="RepositorioSlots"/> do Core: o estado e o quadro
/// são copiados na thread do laço (rápido) e o PNG e o trio vão para o disco na thread de saves, para o laço nunca
/// esperar o disco. Carregar e apagar esperam as gravações pendentes (a fila é em ordem).
/// <paramref name="tempoTotalS"/> (v3) dá o <c>tempoS</c> de cada gravação (<c>jogo.tempoS</c> do pedido + segundos
/// jogados), lido no momento do pedido, na thread do laço; nulo = slot sem <c>tempoS</c>.
/// </summary>
internal sealed class SlotsJogo(RepositorioSlots repositorio, GravadorSaves gravador, IFonteEstado fonte, Func<long>? tempoTotalS = null)
{
    private static readonly TimeSpan PrazoDisco = TimeSpan.FromSeconds(10);

    public RepositorioSlots Repositorio => repositorio;

    /// <summary>
    /// Grava um slot numerado em segundo plano. A tarefa termina com nulo (gravado) ou com o erro do contrato
    /// (<c>SLOT_OCUPADO</c>, <c>DISCO_CHEIO</c>, <c>INVALIDO</c>, <c>INTERNO</c>); nunca falha.
    /// </summary>
    public Task<ErroSlot?> Salvar(NumeroSlot n, bool substituir)
    {
        var estado = fonte.Serializar();
        if (estado is null)
        {
            return Task.FromResult<ErroSlot?>(new ErroSlot(CodigoErro.Interno, "O emulador não conseguiu salvar este momento."));
        }
        var png = fonte.CapturarPng();
        var tempo = tempoTotalS?.Invoke();
        return Gravar(() => repositorio.Salvar(n, estado, png(), substituir, tempo), $"slot {n}");
    }

    /// <summary>Auto-save (RN-02: só na saída, na suspensão e com a tela apagando), em segundo plano.</summary>
    public Task<ErroSlot?> SalvarAuto()
    {
        var estado = fonte.Serializar();
        if (estado is null)
        {
            Log.Aviso("Auto-save não gravado: o núcleo não serializou o estado.");
            return Task.FromResult<ErroSlot?>(new ErroSlot(CodigoErro.Interno, "O emulador não conseguiu salvar este momento."));
        }
        var png = fonte.CapturarPng();
        var tempo = tempoTotalS?.Invoke();
        return Gravar(() => repositorio.SalvarAuto(estado, png(), tempo), "auto-save");
    }

    /// <summary>Lê o slot e devolve o núcleo a ele, na thread do laço. Nulo = carregado.</summary>
    public ErroSlot? Carregar(NumeroSlot n)
    {
        gravador.Esvaziar(PrazoDisco);
        try
        {
            var estado = repositorio.Carregar(n);
            if (!fonte.Desserializar(estado))
            {
                return new ErroSlot(CodigoErro.SaveIncompativel, n.EhAuto
                    ? "O emulador não aceitou o auto-save."
                    : $"O emulador não aceitou o save do slot {n}.");
            }
            Log.Info($"Slot {n} carregado ({estado.Length:N0} bytes).");
            return null;
        }
        catch (ErroSlot ex)
        {
            Log.Aviso($"Slot {n} não carregado ({ex.Codigo}): {ex.Message}");
            return ex;
        }
    }

    /// <summary>Apaga um slot numerado, na thread do laço (depois das gravações pendentes). Nulo = apagado.</summary>
    public ErroSlot? Apagar(NumeroSlot n)
    {
        gravador.Esvaziar(PrazoDisco);
        try
        {
            repositorio.Apagar(n);
            Log.Info($"Slot {n} apagado.");
            return null;
        }
        catch (ErroSlot ex)
        {
            Log.Aviso($"Slot {n} não apagado ({ex.Codigo}): {ex.Message}");
            return ex;
        }
    }

    private Task<ErroSlot?> Gravar(Func<MetadadosSlot> gravar, string rotulo) =>
        gravador.Executar(() =>
        {
            var meta = gravar();
            Log.Info($"Gravado: {rotulo} ({meta.Nucleo} {meta.VersaoNucleo}) em {repositorio.Pasta}{(meta.TempoS is { } t ? $", com {t} s de jogo" : "")}.");
        }).ContinueWith(t =>
        {
            var erro = t.Exception?.InnerException as ErroSlot;
            if (t.IsFaulted)
            {
                erro ??= new ErroSlot(CodigoErro.Interno, "Não deu para salvar.", t.Exception!.InnerException);
                Log.Erro($"Não gravado: {rotulo} ({erro.Codigo}): {erro.Message} {erro.InnerException?.Message}");
            }
            return erro;
        }, TaskScheduler.Default);
}

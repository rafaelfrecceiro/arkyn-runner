// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using Arkyn.Core.Contrato;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Core.Slots;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Libretro;
using Arkyn.Runner.Painel;
using Arkyn.Runner.Saves;
using Arkyn.Runner.Video;

namespace Arkyn.Runner.Laco;

/// <summary>
/// (T-147) A primeira parte da <see cref="SessaoJogo"/>, antes da janela (T-019): núcleo, jogo, discos, <c>.srm</c>,
/// slots e o Continuar. Núcleo ausente, ROM ruim, jogo recusado e auto-save incompatível saem daqui com o código certo,
/// sem piscar a tela cheia.
/// </summary>
internal sealed class JogoCarregado : IDisposable
{
    private readonly SalvosSessao? _salvos;

    private JogoCarregado(SalvosSessao? salvos, Nucleo nucleo, DiscosJogo? discos, Sram? sram, SlotsJogo? slots, Stopwatch relogio, VideoSdl? video)
    {
        _salvos = salvos;
        Nucleo = nucleo;
        Discos = discos;
        Sram = sram;
        Slots = slots;
        Relogio = relogio;
        Video = video;
    }

    public Nucleo Nucleo { get; }

    public VideoSdl? Video { get; }

    /// <summary>T-117: os discos do <c>.m3u</c> (nulo num jogo de um disco só).</summary>
    public DiscosJogo? Discos { get; }

    public Sram? Sram { get; }

    public SlotsJogo? Slots { get; }

    /// <summary>Começa com o laço; é o <c>jogadoS</c> do batimento e do <c>tempoS</c> dos slots (v3).</summary>
    public Stopwatch Relogio { get; }

    /// <summary>
    /// Carrega o núcleo e o jogo. Nulo = pronto (<paramref name="jogo"/> preenchido); senão o código de saída, com tudo
    /// descartado. Exceções do núcleo e da ROM sobem para o <see cref="LacoJogo"/>, também com tudo descartado.
    /// </summary>
    public static CodigoSaidaRunner? Carregar(OpcoesJogo o, GravadorSaves gravador, double hzTela, out JogoCarregado? jogo)
    {
        jogo = null;
        // v21 (T-176): criado antes do núcleo, é descartado depois do retro_unload_game (devolve o bram.brm).
        var salvos = SalvosSessao.Criar(o.SalvosNucleo, o.PastaSaves, o.PastaSessaoSalvos);
        Nucleo? nucleo = null;
        VideoSdl? video = null;
        try
        {
            nucleo = Nucleo.Carregar(o.Nucleo, new ConfigNucleo(o.PastaSistema, salvos?.Pasta ?? o.PastaSaves, o.OpcoesNucleo, HzTela: hzTela, o.Dispositivo, PermitirOpenGl: true));
            nucleo.AntesDoLoad = salvos is null ? null : salvos.AntesDoLoad;
            if (!nucleo.CarregarJogo(o.Rom, o.PastaTmp))
            {
                Log.Erro("O núcleo recusou o jogo (retro_load_game falso).");
                return CodigoSaidaRunner.JogoRecusado;
            }
            if (nucleo.PedidoOpenGl is not null)
            {
                var (largura, altura) = LacoJogo.TamanhoJanela();
                video = new VideoSdl(o.TelaCheia, largura, altura, escondida: true, openGl: true);
                video.LigarOpenGl(nucleo, o.OpenGl43);
            }
            // T-117: os discos do .m3u, antes dos slots, que gravam e restauram o disco.
            var discos = DiscosJogo.Criar(nucleo.Discos, nucleo.CaminhoJogo);
            Sram? sram = null;
            if (o.ArquivoSrm is not null)
            {
                sram = new Sram(o.ArquivoSrm, gravador);
                sram.Carregar(nucleo.MemoriaGravavel(Retro.MemoriaSaveRam));
            }
            var relogio = new Stopwatch();
            SlotsJogo? slots = null;
            if (o.Slots is { } sp)
            {
                var identidade = new IdentidadeNucleo(nucleo.NomeNucleo, nucleo.VersaoNucleo, sp.Sistema);
                slots = new SlotsJogo(new RepositorioSlots(sp.Pasta, sp.Quantidade, identidade), gravador, new FonteEstadoNucleo(nucleo),
                    () => sp.TempoS + (long)relogio.Elapsed.TotalSeconds, discos);
                // Continuar (§7.2 carregarAuto): ainda antes da janela, para o código 15 sair sem piscar a tela.
                if (sp.CarregarAuto && !CarregarAuto(slots, sp.Sistema == SistemaId.Ps2 ? nucleo : null))
                {
                    return CodigoSaidaRunner.SaveIncompativel;
                }
            }
            ConferirInicio(nucleo, o.Slots);
            jogo = new JogoCarregado(salvos, nucleo, discos, sram, slots, relogio, video);
            return null;
        }
        finally
        {
            if (jogo is null)
            {
                try
                {
                    nucleo?.Dispose();
                }
                finally
                {
                    video?.Dispose();
                    salvos?.Dispose();
                }
            }
        }
    }

    /// <summary>(v12, T-194) A abertura saiu antes do <c>mostrar</c>: os salvos do núcleo não voltam à pasta do jogo.</summary>
    public bool SemGravar { get; set; }

    /// <summary>O núcleo antes do bram.brm (T-176), como os <c>using</c> do laço de antes.</summary>
    public void Dispose()
    {
        try
        {
            Nucleo.Dispose();
        }
        finally
        {
            Video?.Dispose();
            FecharSalvos();
        }
    }

    private void FecharSalvos()
    {
        if (SemGravar)
        {
            _salvos?.Abandonar();
        }
        else
        {
            _salvos?.Dispose();
        }
    }

    /// <summary>
    /// <c>carregarAuto</c> do pedido: sem auto-save, o jogo começa do início (aviso no log); auto-save que não abre
    /// neste núcleo = falso (código 15). O auto incompatível fica intacto: o Runner sai antes do laço, sem auto-save.
    /// </summary>
    private static bool CarregarAuto(SlotsJogo slots, Nucleo? ps2)
    {
        if (slots.Repositorio.Quantidade == 0 || slots.Repositorio.Ler(NumeroSlot.Auto) is null)
        {
            Log.Aviso("carregarAuto pedido, mas o jogo não tem auto-save: começa do início.");
            return true;
        }
        // O ParaLLEl PS2 escolhe o renderizador no primeiro retro_run. O estado gráfico precisa dele.
        ps2?.Rodar();
        if (slots.Carregar(NumeroSlot.Auto) is { } erro)
        {
            Log.Erro($"Auto-save incompatível ({erro.Codigo}): {erro.Message}");
            return false;
        }
        return true;
    }

    /// <summary>Aceite da T-080 (<see cref="ConferenciaQuadro"/>): o quadro do começo, para comparar com o do reset.</summary>
    private static void ConferirInicio(Nucleo nucleo, SlotsPedido? sp)
    {
        if (ConferenciaQuadro.Ligada && sp is not { CarregarAuto: true })
        {
            // O quadro 1 vai junto só para mostrar que a imagem mudou até o quadro comparado (prova não trivial).
            Log.Info($"[quadro] inicio quadro1={ConferenciaQuadro.ProximoQuadro(nucleo)} quadro{ConferenciaQuadro.QuadrosReinicio}={ConferenciaQuadro.ProximoQuadro(nucleo, ConferenciaQuadro.QuadrosReinicio)}");
        }
    }
}

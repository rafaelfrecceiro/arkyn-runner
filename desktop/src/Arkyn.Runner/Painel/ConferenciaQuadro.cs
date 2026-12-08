// SPDX-License-Identifier: GPL-2.0-or-later
using System.Security.Cryptography;
using Arkyn.Runner.Entrada;
using Arkyn.Runner.Libretro;

namespace Arkyn.Runner.Painel;

/// <summary>
/// Conferência do aceite da T-023 ("carregar o slot volta ao quadro salvo, hash do framebuffer igual"), ligada só
/// com <c>ARKYN_CONFERIR_QUADRO=1</c> no ambiente. Logo depois de salvar e de carregar, roda um quadro com o controle
/// solto, anota o hash do framebuffer e desfaz o quadro (<c>unserialize</c> do estado de antes, como o run-ahead do
/// RetroArch). O estado do jogo não muda; salvar e carregar o mesmo slot dão o mesmo hash.
/// T-080: no começo do jogo e depois do <c>reiniciar</c>, o hash do quadro <see cref="QuadrosReinicio"/> (o reset
/// volta ao mesmo quadro do início).
/// </summary>
internal static class ConferenciaQuadro
{
    public static bool Ligada { get; } = Environment.GetEnvironmentVariable("ARKYN_CONFERIR_QUADRO") == "1";

    /// <summary>Quadros rodados na conferência do reset: longe o bastante do primeiro quadro (que costuma ser preto).</summary>
    public const int QuadrosReinicio = 180;

    /// <summary>Hash (16 dígitos) do <paramref name="quadros"/>-ésimo quadro a partir do estado atual, ou nulo se o núcleo não serializa.</summary>
    public static string? ProximoQuadro(Nucleo nucleo, int quadros = 1)
    {
        if (nucleo.TamanhoEstado <= 0)
        {
            return null;
        }
        var estado = nucleo.Serializar();
        var entrada = nucleo.Entrada;
        nucleo.Entrada = Solta.Instancia;
        try
        {
            for (var i = 0; i < quadros; i++)
            {
                nucleo.Rodar();
                nucleo.DescartarAudio();
            }
            return Convert.ToHexString(SHA256.HashData(nucleo.Quadro))[..16];
        }
        finally
        {
            nucleo.Desserializar(estado);
            nucleo.Entrada = entrada;
        }
    }

    /// <summary>
    /// (T-134) Hash do quadro que está na tela agora (o framebuffer do último <c>retro_run</c>): depois de rebobinar até
    /// o momento de antes do carregar, é o quadro que o <see cref="ProximoQuadro"/> anotou logo antes do carregar.
    /// </summary>
    public static string QuadroAtual(Nucleo nucleo) => Convert.ToHexString(SHA256.HashData(nucleo.Quadro))[..16];

    private sealed class Solta : IEntradaRetroPad
    {
        public static Solta Instancia { get; } = new();

        public void Atualizar()
        {
        }

        public ushort Botoes(uint porta) => 0;

        public short Analogico(uint porta, uint indice, uint id) => 0;
    }
}

// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Libretro;

namespace Arkyn.Runner.Entrada;

/// <summary>Botões do controle no layout da SDL (posição física: sul, leste...), independentes de marca.</summary>
public enum BotaoControle
{
    Sul, Leste, Oeste, Norte, Voltar, Guia, Iniciar, AnalogicoEsquerdo, AnalogicoDireito,
    OmbroEsquerdo, OmbroDireito, Cima, Baixo, Esquerda, Direita,
}

/// <summary>
/// Layout Xbox → RetroPad (como o autoconfig do RetroArch, ADR-006). O RetroPad segue o SNES, em que o botão de
/// baixo é B e o da direita é A. O Guia nunca vai ao jogo nem conta para atalho: é do sistema (ADR-006 v9).
/// </summary>
public static class MapaRetroPad
{
    public const short LimiarGatilho = 16384; // metade do curso

    public static uint? Botao(BotaoControle b) => b switch
    {
        BotaoControle.Sul => Retro.B,
        BotaoControle.Leste => Retro.A,
        BotaoControle.Oeste => Retro.Y,
        BotaoControle.Norte => Retro.X,
        BotaoControle.Voltar => Retro.Select,
        BotaoControle.Iniciar => Retro.Start,
        BotaoControle.OmbroEsquerdo => Retro.L,
        BotaoControle.OmbroDireito => Retro.R,
        BotaoControle.AnalogicoEsquerdo => Retro.L3,
        BotaoControle.AnalogicoDireito => Retro.R3,
        BotaoControle.Cima => Retro.Cima,
        BotaoControle.Baixo => Retro.Baixo,
        BotaoControle.Esquerda => Retro.Esquerda,
        BotaoControle.Direita => Retro.Direita,
        BotaoControle.Guia => null,
        _ => null,
    };

    /// <summary>Solta o gatilho abaixo de 30% do curso (histerese: aperta em 50%, §6.4).</summary>
    public const short LimiarSoltarGatilho = 9830;

    /// <summary>Gatilho como botão com histerese: aperta a partir de 50% do curso e só solta abaixo de 30%.</summary>
    public static bool Gatilho(bool apertadoAntes, short eixo) => eixo >= (apertadoAntes ? LimiarSoltarGatilho : LimiarGatilho);

    /// <summary>Monta a máscara do RetroPad a partir dos botões apertados e dos gatilhos (0..32767), sem histerese.</summary>
    public static ushort Mascara(IEnumerable<BotaoControle> apertados, short gatilhoEsquerdo, short gatilhoDireito) =>
        Mascara(apertados, Gatilho(false, gatilhoEsquerdo), Gatilho(false, gatilhoDireito));

    /// <summary>Monta a máscara do RetroPad a partir dos botões apertados e dos gatilhos já decididos.</summary>
    public static ushort Mascara(IEnumerable<BotaoControle> apertados, bool gatilhoEsquerdo, bool gatilhoDireito)
    {
        var m = 0;
        foreach (var b in apertados)
        {
            if (Botao(b) is { } id)
            {
                m |= 1 << (int)id;
            }
        }
        if (gatilhoEsquerdo)
        {
            m |= 1 << (int)Retro.L2;
        }
        if (gatilhoDireito)
        {
            m |= 1 << (int)Retro.R2;
        }
        return (ushort)m;
    }
}

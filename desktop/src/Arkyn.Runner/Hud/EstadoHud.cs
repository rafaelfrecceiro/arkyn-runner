// SPDX-License-Identifier: GPL-2.0-or-later
namespace Arkyn.Runner.Hud;

/// <summary>Qual pílula aparece no alto da tela (design.md, "Indicadores no jogo").</summary>
internal enum Indicador
{
    Nenhum,

    /// <summary>M1 segurado: ícone de voltar, "Rebobinando" (T-136), barra de 30 s e os segundos que restam.</summary>
    Voltando,

    /// <summary>
    /// (v7, T-096) Aviso de uma função da central: ícone e texto ("Salvo no slot 3"), por 1,5 s (as falhas, 3 s; T-102).
    /// (T-134) Com <see cref="EstadoHud.Combo"/>, o "Slot 3 carregado" ganha o divisor e "Segure [combo] para desfazer".
    /// </summary>
    Aviso,

    /// <summary>(T-134, 3A-solte) O rebobinar voltou ao momento de antes do carregar: visto em sucesso, "Antes de carregar · pode soltar".</summary>
    PodeSoltar,
}

/// <summary>
/// Tudo o que muda o desenho da pílula (T-033). Dois estados iguais dão o mesmo desenho: a pílula só é redesenhada
/// (SkiaSharp) e reenviada para a textura quando o estado muda. A barra entra em pixels da tela, não em fração: a
/// 1080p ela tem 260 px, então o rewind de 30 s redesenha no máximo ~9 vezes por segundo, e nunca parado.
/// </summary>
/// <param name="Segundos">Voltando: segundos que ainda restam no anel (arredondados para cima, como o contador do protótipo).</param>
/// <param name="BarraPx">Voltando: largura do preenchimento da barra, em pixels da saída.</param>
/// <param name="AlturaSaida">Altura da saída em pixels: a pílula é desenhada na resolução da tela (escala = altura ÷ 1080).</param>
/// <param name="Texto">Aviso (v7): o texto da pílula.</param>
/// <param name="Icone">Aviso (v7): o ícone da pílula.</param>
/// <param name="Combo">
/// Aviso (T-134): o atalho do rebobinar na origem da última entrada ("Segure [View]+[LT] para desfazer"); nulo = só o
/// texto. A lista vem do mapa de atalhos (a mesma instância enquanto a origem não muda), então a igualdade é por referência.
/// </param>
/// <param name="MarcaPx">Voltando (T-134): onde fica a marca branca do momento de antes do carregar, em px da barra; -1 = sem marca.</param>
/// <param name="Miniatura">Aviso (T-201): o PNG do slot salvo ou carregado (o quadro cru), no lugar do ícone; nulo = o ícone.</param>
internal readonly record struct EstadoHud(Indicador Indicador, int Segundos, int BarraPx, int AlturaSaida,
    string? Texto = null, IconeAviso Icone = default, IReadOnlyList<Arkyn.Core.Contrato.Ponte.Entrada>? Combo = null, int MarcaPx = -1,
    string? Miniatura = null, double DuracaoBarra = 30)
{
    /// <summary>A pílula foi desenhada para uma tela de 1080 px de altura (o protótipo).</summary>
    public const double AlturaProjeto = 1080;

    public static readonly EstadoHud Nenhum = default;

    public double Escala => AlturaSaida / AlturaProjeto;

    /// <summary>
    /// O estado do quadro atual. Um aviso (v7) tem precedência enquanto dura (é a notícia mais nova); depois, o rewind.
    /// (v20, T-162) O acelerar saiu da pílula do alto: tem o indicador próprio (<see cref="IndicadorAcelerar"/>). Sem saída
    /// (altura 0), nada aparece.
    /// </summary>
    /// <param name="segundosNoAnel"><c>RewindNoLaco.SegundosNoAnel</c>: o que ainda dá para voltar.</param>
    /// <param name="segundosAlvo"><c>rewind.segundos</c> do pedido (30 no MVP): a barra cheia.</param>
    /// <param name="aviso">O aviso na tela (<see cref="AvisosHud.Atual"/>), ou nulo.</param>
    /// <param name="combo">(T-134) O atalho do rebobinar para o "Segure … para desfazer" (só vale com <see cref="Aviso.Desfazer"/>).</param>
    /// <param name="segundosAteMarca">(T-134) <c>RewindNoLaco.SegundosAteMarca</c>: a marca branca do momento de antes, ou nulo.</param>
    /// <param name="podeSoltar">(T-134) <c>RewindNoLaco.PassouDaMarca</c>: voltou ao momento de antes do carregar.</param>
    public static EstadoHud Calcular(bool voltando, double segundosNoAnel, double segundosAlvo, int alturaSaida,
        Aviso? aviso = null, IReadOnlyList<Arkyn.Core.Contrato.Ponte.Entrada>? combo = null, double? segundosAteMarca = null, bool podeSoltar = false)
    {
        if (alturaSaida <= 0)
        {
            return Nenhum;
        }
        if (aviso is { Desfazer: false } a)
        {
            return new EstadoHud(Indicador.Aviso, 0, 0, alturaSaida, a.Texto, a.Icone, Miniatura: a.Miniatura);
        }
        if (voltando && podeSoltar)
        {
            return new EstadoHud(Indicador.PodeSoltar, 0, 0, alturaSaida);
        }
        if (voltando)
        {
            var resta = Math.Clamp(segundosNoAnel, 0, Math.Max(segundosAlvo, 0));
            var fracao = segundosAlvo > 0 ? resta / segundosAlvo : 0;
            var barraTotal = MedidasPilula.LarguraBarra * (alturaSaida / AlturaProjeto);
            var marca = segundosAteMarca is { } m && segundosAlvo > 0
                ? (int)Math.Round(Math.Clamp(m, 0, resta) / segundosAlvo * barraTotal)
                : -1;
            // Folga de 1 ms (bem menos que uma captura, 1/60 s) para a soma em ponto flutuante de 17 s não virar "18 s".
            return new EstadoHud(Indicador.Voltando, (int)Math.Ceiling(resta - 1e-3), (int)Math.Round(fracao * barraTotal), alturaSaida, MarcaPx: marca, DuracaoBarra: segundosAlvo);
        }
        if (aviso is { } d)
        {
            // (T-134) O "Slot N carregado · Segure … para desfazer" cede ao rebobinar (é ele que desfaz).
            return new EstadoHud(Indicador.Aviso, 0, 0, alturaSaida, d.Texto, d.Icone, combo, Miniatura: d.Miniatura);
        }
        return Nenhum;
    }
}

/// <summary>Medidas da pílula no protótipo (app.css, <c>.ind</c> e <c>.vidro</c>), em pixels de uma tela de 1080 px.</summary>
internal static class MedidasPilula
{
    public const float Topo = 56;
    public const float Altura = 84;
    public const float PaddingX = 34;
    public const float Vao = 18;
    public const float Icone = 30;
    public const float Texto = 30;
    public const float Numero = 26;
    public const float LarguraBarra = 260;
    public const float AlturaBarra = 10;

    /// <summary>(T-134, falhas-e-desfazer) <c>.div</c>: 1 × 40 com 4 de margem de cada lado (mais o gap de 18).</summary>
    public const float DivisorAltura = 40;
    public const float DivisorMargem = 4;

    /// <summary>(T-134) <c>.dica</c>: Sora 26 em texto suave, gap de 12 entre o texto e o combo.</summary>
    public const float Dica = 26;
    public const float VaoDica = 12;

    /// <summary>(T-134) <c>.trilho-rb .mk</c>: 4 × 28, raio 2, em primária, com um anel de 3 px no fundo da pílula.</summary>
    public const float MarcaLargura = 4;
    public const float MarcaAltura = 28;
    public const float MarcaAnel = 3;

    /// <summary><c>box-shadow: 0 30px 80px -20px #0009</c>: deslocamento, desfoque (sigma = 80 ÷ 2) e encolhimento.</summary>
    public const float SombraY = 30;
    public const float SombraSigma = 40;
    public const float SombraEncolhe = 20;

    /// <summary>(T-201, cola-hud v1.2 §7) A miniatura do slot no lugar do ícone: 60 × 44, raio 12, 20 de respiro à esquerda.</summary>
    public const float MiniaturaLargura = 60;
    public const float MiniaturaAltura = 44;
    public const float MiniaturaRaio = 12;
    public const float MiniaturaRespiro = 20;
}

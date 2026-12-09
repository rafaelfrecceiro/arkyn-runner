// SPDX-License-Identifier: GPL-2.0-or-later
using System.Globalization;
using Arkyn.Core.Contrato.Ponte;
using EntradaAtalho = Arkyn.Core.Contrato.Ponte.Entrada;

namespace Arkyn.Runner.Hud;

/// <summary>De onde veio a última entrada: a cola mostra os glifos do controle ou as teclas (R-01 = V-30, T-104).</summary>
internal enum OrigemEntrada { Controle, Teclado }

/// <summary>
/// O que o sistema tem (RN-01, <c>recursos</c> do pedido): sem rewind, sem velocidade acima de 1× ou sem slots, a função
/// some da cola.
/// </summary>
/// <param name="DoSistema">(v21, T-177) Os botões do núcleo que a cola explica (<see cref="ColaSistema"/>), só com o controle.</param>
internal sealed record RecursosCola(bool Rewind, IReadOnlyList<int> Velocidades, int Slots, IReadOnlyList<ItemCola>? DoSistema = null)
{
    public bool Acelera => Velocidades.Any(v => v > 1);
}

/// <summary>
/// Um item da cola: a função, o nome curto ("Rebobinar", "Acelerar 4×") e o atalho escolhido para a origem. (v21) Sem
/// função, é um botão do núcleo do sistema (<see cref="ColaSistema"/>: "Teclado do 5200", "Reset").
/// </summary>
internal sealed record ItemCola(FuncaoControle? Funcao, string Rotulo, IReadOnlyList<EntradaAtalho> Atalho);

/// <summary>Combos seguidos com o mesmo 1º botão viram um grupo com o modificador escrito uma vez; o resto fica solto (<c>Mod</c> nulo).</summary>
internal sealed record GrupoCola(EntradaAtalho? Mod, IReadOnlyList<ItemCola> Itens);

internal enum TipoPecaCola { Glifo, Mais, Rotulo, Divisor }

/// <summary>
/// Uma peça posicionada dentro da cola, em pixels da saída (x a partir da borda esquerda da cola). Glifo: a
/// <see cref="Entrada"/> e o <see cref="Nome"/> do atlas da T-103; rótulo: o <see cref="Texto"/>, com x subpixel.
/// </summary>
internal sealed record PecaCola(TipoPecaCola Tipo, float X, float Y, float Largura, float Altura, EntradaAtalho? Entrada = null, string? Texto = null)
{
    public string? Nome => Tipo switch
    {
        TipoPecaCola.Glifo when Entrada is not null => RegrasCola.NomeGlifo(Entrada),
        TipoPecaCola.Mais => "mais",
        _ => null,
    };
}

/// <summary>A cola montada: largura e altura em pixels inteiros da saída, as peças e quantos itens couberam.</summary>
internal sealed record MontagemCola(int Largura, int Altura, IReadOnlyList<PecaCola> Pecas, int Itens)
{
    public static readonly MontagemCola Vazia = new(0, 0, [], 0);

    public bool EhVazia => Itens == 0;
}

/// <summary>Largura de um texto na Sora (o Runner mede com o <c>SKFont.MeasureText</c>; o teste pode medir de mentira).</summary>
internal delegate float MedirTexto(string texto, float tamanho, int peso);

/// <summary>Medidas da cola (T-103, <c>design/cola-hud/especificacao.md</c>), em px de uma tela de 1080 px.</summary>
internal static class MedidasCola
{
    public const float Altura = 64;
    public const float Glifo = 48;
    public const float PadE = 8;
    public const float PadD = 24;
    public const float Topo = 56;
    public const float MargemD = 56;
    public const float LarguraMax = 1240;
    public const float GlifoRotulo = 10;
    public const float EntreItens = 28;
    public const float DivisorAltura = 28;
    public const float DivisorFolga = 20;
    public const float MaisFolga = 8;
    public const float Juntos = 4;
    public const float Rotulo = 24;
    public const float Letra = 24;
    public const float LetraAnalogico = 20;
    public const float Icone = 26;
    public const float Ombro = 72;
    public const float Gatilho = 58;
    public const float Traseiro = 64;
    public const float TeclaMin = 52;
    public const float TeclaPad = 14;
    public const float TeclaBase = 4;
    public const int PesoRotulo = 600;
    public const int PesoLetra = 700;
    public const int PesoTecla = 600;
    public const int PesoMais = 600;

    /// <summary>Linha de base que centraliza a caixa ascendente+descendente da Sora (como o <c>Linha()</c> da pílula).</summary>
    public static float Base(float centro, float tamanho) => centro + (0.34f * tamanho);
}

/// <summary>
/// Montagem da cola de atalhos do HUD (R-01 = V-30, T-104) em lógica pura, sem SDL: as mesmas regras da cola "No jogo"
/// do painel (<c>itensCola</c> + <c>gruposCola</c> da UI) e as medidas da T-103 (<c>glifos.js</c>, <c>montarCola</c>).
/// </summary>
internal static class RegrasCola
{
    /// <summary>As funções da cola no HUD, na ordem do catálogo, com o nome curto da central (<c>textosCentral.ts</c>).</summary>
    public static IReadOnlyList<(FuncaoControle Funcao, string Curto)> Funcoes { get; } =
    [
        (FuncaoControle.Painel, "Painel"),
        (FuncaoControle.Rewind, "Rebobinar"), // T-136 (U-12): "Voltar" fica só para o B
        (FuncaoControle.Acelerar, "Acelerar"),
        (FuncaoControle.SalvarRapido, "Salvar"),
        (FuncaoControle.CarregarRapido, "Carregar"),
    ];

    /// <summary>
    /// O atalho que a cola mostra (o <c>escolherAtalho</c> da UI): com o controle, o 1º que tem alguma entrada do
    /// controle (combo ou traseiro); com o teclado, o 1º só de teclas. Nulo = a função some.
    /// </summary>
    public static IReadOnlyList<EntradaAtalho>? Escolher(IReadOnlyList<IReadOnlyList<EntradaAtalho>> lista, OrigemEntrada origem)
    {
        static bool DoControle(IReadOnlyList<EntradaAtalho> a) => a.Any(e => e.Tipo != TipoEntrada.Tecla);
        return origem == OrigemEntrada.Teclado
            ? lista.FirstOrDefault(a => a.Count > 0 && !DoControle(a))
            : lista.FirstOrDefault(a => a.Count > 0 && DoControle(a));
    }

    /// <summary>Itens da cola: função sem atalho da origem some, e o que o sistema não tem também. "Acelerar" sem o N em 1×.</summary>
    public static IReadOnlyList<ItemCola> Itens(Controles controles, OrigemEntrada origem, int velocidade, RecursosCola recursos)
    {
        // v21 (T-177, B-093): com as teclas do console na cola, Salvar e Carregar saem (ficam no painel).
        var doSistema = origem == OrigemEntrada.Controle && recursos.DoSistema is { Count: > 0 } d ? d : null;
        bool Vale(FuncaoControle f) => f switch
        {
            FuncaoControle.Rewind => recursos.Rewind,
            FuncaoControle.Acelerar => recursos.Acelera,
            FuncaoControle.SalvarRapido or FuncaoControle.CarregarRapido => recursos.Slots > 0 && doSistema is null,
            _ => true,
        };
        var itens = new List<ItemCola>();
        foreach (var (funcao, curto) in Funcoes)
        {
            if (!Vale(funcao) || Escolher(controles.Atalhos(funcao), origem) is not { } atalho)
            {
                continue;
            }
            var rotulo = funcao == FuncaoControle.Acelerar && velocidade > 1
                ? string.Create(CultureInfo.InvariantCulture, $"Acelerar {velocidade}×")
                : curto;
            itens.Add(new ItemCola(funcao, rotulo, atalho));
        }
        if (doSistema is not null)
        {
            // B-093 (design.md v1.12): num bloco próprio depois do divisor, para o bloco de fábrica ficar inteiro.
            itens.AddRange(doSistema.Take(ColaSistema.Maximo));
        }
        return itens;
    }

    /// <summary>O <c>gruposCola</c> da UI: combos de botões seguidos com o mesmo 1º botão viram um grupo.</summary>
    public static IReadOnlyList<GrupoCola> Grupos(IEnumerable<ItemCola> itens)
    {
        var grupos = new List<(EntradaAtalho? Mod, List<ItemCola> Itens)>();
        foreach (var it in itens)
        {
            var mod = it.Atalho.Count > 1 && it.Atalho[0].Tipo == TipoEntrada.Botao ? it.Atalho[0] : null;
            if (mod is not null && grupos.Count > 0 && grupos[^1].Mod is { } ultimo && Mesma(ultimo, mod))
            {
                grupos[^1].Itens.Add(it);
            }
            else
            {
                grupos.Add((mod, [it]));
            }
        }
        return [.. grupos.Select(g => new GrupoCola(g.Mod, g.Itens))];
    }

    /// <summary>
    /// Posiciona as peças (especificação §3). Tudo multiplica por <paramref name="k"/> (altura da saída ÷ 1080); glifos
    /// e "+" ficam no pixel inteiro, rótulos podem ficar no subpixel. Passou de 1240 × k, saem funções do fim (Carregar,
    /// Salvar, Acelerar, Rebobinar); o 1º (o Painel) e as teclas do sistema (B-093) nunca saem. Sem itens, a montagem é
    /// vazia (a cola não aparece).
    /// </summary>
    public static MontagemCola Montar(IReadOnlyList<ItemCola> itens, MedirTexto medir, float k = 1)
    {
        if (itens.Count == 0)
        {
            return MontagemCola.Vazia;
        }
        var visiveis = itens.ToList();
        var m = Tentar(visiveis, medir, k);
        while (m.Largura > MedidasCola.LarguraMax * k
            && visiveis.FindLastIndex(i => i.Funcao is not null) is var ultima and > 0)
        {
            visiveis.RemoveAt(ultima);
            m = Tentar(visiveis, medir, k);
        }
        return m;
    }

    private static MontagemCola Tentar(IReadOnlyList<ItemCola> itens, MedirTexto medir, float k)
    {
        var grupos = Grupos(itens);
        var pecas = new List<PecaCola>();
        var altura = MathF.Round(MedidasCola.Altura * k);
        var alturaGlifo = MathF.Round(MedidasCola.Glifo * k);
        var gy = MathF.Round((altura - alturaGlifo) / 2);
        var x = MedidasCola.PadE * k;

        void PoeGlifo(EntradaAtalho e)
        {
            x = MathF.Round(x); // glifo sempre no pixel inteiro (bordas nítidas)
            var w = LarguraGlifo(e, medir, k);
            pecas.Add(new PecaCola(TipoPecaCola.Glifo, x, gy, w, alturaGlifo, e));
            x += w;
        }
        void PoeMais()
        {
            x = MathF.Round(x + (MedidasCola.MaisFolga * k));
            var w = MathF.Round(medir("+", MedidasCola.Letra * k, MedidasCola.PesoMais));
            pecas.Add(new PecaCola(TipoPecaCola.Mais, x, gy, w, alturaGlifo));
            x += w + (MedidasCola.MaisFolga * k);
        }
        void PoeRotulo(string r)
        {
            x += MedidasCola.GlifoRotulo * k;
            var w = medir(r, MedidasCola.Rotulo * k, MedidasCola.PesoRotulo);
            pecas.Add(new PecaCola(TipoPecaCola.Rotulo, x, 0, w, altura, Texto: r));
            x += w;
        }

        for (var gi = 0; gi < grupos.Count; gi++)
        {
            var g = grupos[gi];
            if (gi > 0)
            {
                var antes = grupos[gi - 1];
                var comecaSistema = g.Itens[0].Funcao is null && antes.Itens[^1].Funcao is not null; // B-093: bloco próprio
                if (g.Itens.Count > 1 || antes.Itens.Count > 1 || comecaSistema)
                {
                    // Entre blocos, quando um dos lados tem 2 ou mais itens (ou começam as teclas do sistema): divisor de
                    // 1×28 com 20 de cada lado.
                    x = MathF.Round(x + (MedidasCola.DivisorFolga * k));
                    var espessura = MathF.Max(1, MathF.Round(k));
                    var hd = MathF.Round(MedidasCola.DivisorAltura * k);
                    pecas.Add(new PecaCola(TipoPecaCola.Divisor, x, MathF.Round((altura - hd) / 2), espessura, hd));
                    x += espessura + (MedidasCola.DivisorFolga * k);
                }
                else
                {
                    x += MedidasCola.EntreItens * k;
                }
            }
            if (g.Mod is { } mod)
            {
                PoeGlifo(mod);
                PoeMais();
                for (var ii = 0; ii < g.Itens.Count; ii++)
                {
                    if (ii > 0)
                    {
                        x += MedidasCola.EntreItens * k;
                    }
                    var resto = g.Itens[ii].Atalho;
                    for (var ei = 1; ei < resto.Count; ei++)
                    {
                        if (ei > 1)
                        {
                            x += MedidasCola.Juntos * k;
                        }
                        PoeGlifo(resto[ei]);
                    }
                    PoeRotulo(g.Itens[ii].Rotulo);
                }
            }
            else
            {
                var it = g.Itens[0];
                for (var ei = 0; ei < it.Atalho.Count; ei++)
                {
                    if (ei > 0)
                    {
                        PoeMais(); // combo solto: glifo + 8 + "+" + 8 + glifo
                    }
                    PoeGlifo(it.Atalho[ei]);
                }
                PoeRotulo(it.Rotulo);
            }
        }
        return new MontagemCola((int)MathF.Round(x + (MedidasCola.PadD * k)), (int)altura, pecas, itens.Count);
    }

    /// <summary>Largura do glifo em pixels inteiros (altura 48 × k): tecla = max(52, texto + 2 × 14).</summary>
    public static float LarguraGlifo(EntradaAtalho e, MedirTexto medir, float k = 1)
    {
        if (e.Tipo == TipoEntrada.Tecla)
        {
            var texto = medir(EntradaAtalho.RotuloTecla(e.Codigo), MedidasCola.Letra * k, MedidasCola.PesoTecla);
            return MathF.Round(MathF.Max(MedidasCola.TeclaMin * k, texto + (2 * MedidasCola.TeclaPad * k)));
        }
        var w = e.Tipo == TipoEntrada.Paddle
            ? MedidasCola.Traseiro
            : e.Codigo switch
            {
                "LEFTSHOULDER" or "RIGHTSHOULDER" => MedidasCola.Ombro,
                "LEFTTRIGGER" or "RIGHTTRIGGER" => MedidasCola.Gatilho,
                _ => MedidasCola.Glifo,
            };
        return MathF.Round(w * k);
    }

    /// <summary>Nome do glifo no atlas da T-103 (<c>nomeGlifo</c> do <c>glifos.js</c>): a forma sai do código, nunca do rótulo.</summary>
    public static string NomeGlifo(EntradaAtalho e) => e.Tipo switch
    {
        TipoEntrada.Tecla => "tecla-" + string.Join('-', EntradaAtalho.RotuloTecla(e.Codigo).ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries)),
        TipoEntrada.Paddle => e.Codigo.ToLowerInvariant(),
        _ => e.Codigo switch
        {
            "BACK" => "view",
            "START" => "menu",
            "LEFTSHOULDER" => "lb",
            "RIGHTSHOULDER" => "rb",
            "LEFTTRIGGER" => "lt",
            "RIGHTTRIGGER" => "rt",
            "LEFTSTICK" => "ls",
            "RIGHTSTICK" => "rs",
            "DPUP" => "dpad-cima",
            "DPDOWN" => "dpad-baixo",
            "DPLEFT" => "dpad-esquerda",
            "DPRIGHT" => "dpad-direita",
            _ => e.Codigo.ToLowerInvariant(),
        },
    };

    private static bool Mesma(EntradaAtalho a, EntradaAtalho b) => a.Tipo == b.Tipo && a.Codigo == b.Codigo;
}

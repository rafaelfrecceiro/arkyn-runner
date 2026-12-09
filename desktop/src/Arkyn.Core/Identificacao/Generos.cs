// SPDX-License-Identifier: MIT
using System.Collections.Frozen;
using System.Globalization;
using System.Text;

namespace Arkyn.Core.Identificacao;

/// <summary>
/// Gêneros normalizados (tecnico.md §4.7, contrato v9). Duas partes com regras diferentes:
/// <list type="bullet">
/// <item><see cref="Todos"/> é a <b>lista fechada</b> do contrato: os 20 nomes em pt-BR, na ordem de exibição, com a
/// grafia exata. É o espelho de <c>contrato/fixtures/generos.json</c> (o <c>GENEROS</c> da UI compara com a mesma
/// fixture). Mudar a lista muda o contrato: decisão do Brooks.</item>
/// <item>O <b>mapa</b> (rótulo de origem → gênero) é dado do Core e cresce sem mexer no contrato: rótulo novo entra no
/// mapa com teste, nunca vira gênero novo.</item>
/// </list>
/// "Sem gênero" é <c>null</c>, nunca um valor.
/// </summary>
public static class Generos
{
    /// <summary>Os 20 gêneros, na ordem de exibição do §4.7 (volume aproximado de jogos nos 7 sistemas).</summary>
    public static IReadOnlyList<string> Todos { get; } =
    [
        "Ação", "Esporte", "Plataforma", "RPG", "Aventura", "Corrida", "Estratégia", "Tabuleiro e cartas", "Quebra-cabeça",
        "Tiro", "Simulação", "Luta", "Coletânea", "Nave", "Cassino", "Briga de rua", "Educativo", "Música e ritmo", "Quiz",
        "Pinball",
    ];

    /// <summary>
    /// Rótulos de origem (o <c>genre</c> do libretro-database, tabela do §4.7) → gênero da lista, ou <c>null</c> quando o
    /// rótulo é conhecido e de propósito "sem gênero" (conta como mapeado para a <c>Arkyn.Dats</c>, T-110).
    /// </summary>
    private static readonly (string Genero, string[] Rotulos)[] Origens =
    [
        ("Ação", ["Action", "Arcade", "Breakout"]),
        ("Esporte", ["Sports", "Sports with Animals", "Hunting and Fishing", "Basketball", "Football", "Tennis", "Boxing", "Wrestling"]),
        ("Plataforma", ["Platform"]),
        ("RPG", ["Role-playing (RPG)"]),
        ("Aventura", ["Adventure", "Survival Horror", "Interactive Movie", "Interactive Comic", "Sound Novel", "Visual Novel", "Dating"]),
        ("Corrida", ["Racing"]),
        ("Estratégia", ["Strategy"]),
        ("Tabuleiro e cartas", ["Board", "Card", "Mahjong", "Mahjong & Puzzle", "Shogi", "Chess", "Go", "Tarot"]),
        ("Quebra-cabeça", ["Puzzle", "Thinking", "Tetris"]),
        ("Tiro", ["Shooter", "Lightgun Shooter", "Gun"]),
        ("Simulação", ["Simulation", "Flight Simulator", "Cooking", "Breeding", "Constructing", "Building"]),
        ("Luta", ["Fighting"]),
        ("Coletânea", ["Compilation", "Mini Games", "Party"]),
        ("Nave", ["Shoot'em Up"]),
        ("Cassino", ["Gambling"]),
        ("Briga de rua", ["Beat'em Up"]),
        ("Educativo", ["Educational", "Colouring Book", "Colouring Game"]),
        ("Música e ritmo", ["Music", "Dancing"]),
        ("Quiz", ["Quiz"]),
        ("Pinball", ["Pinball"]),
    ];

    /// <summary>
    /// (T-110) Sinônimos em inglês do ScreenScraper que não estão na tabela do libretro-database. "Shoot'em up",
    /// "Beat'em up", "Platform", "Fighting", "Racing", "Puzzle" e "Compilation" já batem pela <see cref="Chave"/>.
    /// Pendente: conferir a lista completa uma vez pelo <c>genresListe.php</c>, que exige a credencial de desenvolvedor
    /// (P-4, ainda não existe); até lá, só os palpites do §4.7.
    /// </summary>
    private static readonly (string Genero, string[] Rotulos)[] SinonimosScreenScraper =
    [
        ("Tiro", ["Lightgun"]),
        ("Cassino", ["Casino"]),
    ];

    /// <summary>Rótulos conhecidos que ficam sem gênero de propósito (§4.7, última linha da tabela).</summary>
    private static readonly string[] SemGenero =
        ["Various", "Casual Game", "Adult", "Data", "Pictures", "Picture", "Videos", "Video", "Utility", "PDA", "Email", "Browser"];

    private static readonly FrozenDictionary<string, string?> Mapa = MontarMapa();

    private static readonly FrozenDictionary<string, string> PorChaveDaLista =
        Todos.ToFrozenDictionary(Chave, g => g, StringComparer.Ordinal);

    /// <summary>
    /// O gênero normalizado de um rótulo de origem (regras do §4.7), ou <c>null</c> (sem gênero, desconhecido ou vazio):
    /// <list type="number">
    /// <item>compara pela <see cref="Chave"/> (sem caixa, acento, pontuação nem espaços: "Beat 'em up" = "Beat'em Up");</item>
    /// <item>um nome que já é da lista volta igual (o pt-BR do ScreenScraper e a correção manual);</item>
    /// <item>rótulo composto ("Fighting / Beat'em Up"): as partes separadas por <c>/</c>, na ordem; vale a primeira que
    /// mapeia para um gênero, e a que mapeia para <c>null</c> é pulada;</item>
    /// <item>desconhecido → <c>null</c>.</item>
    /// </list>
    /// </summary>
    public static string? Normalizar(string? rotulo)
    {
        if (string.IsNullOrWhiteSpace(rotulo))
        {
            return null;
        }
        foreach (var parte in rotulo.Split('/'))
        {
            if (Mapa.GetValueOrDefault(Chave(parte)) is { } genero)
            {
                return genero;
            }
        }
        return null;
    }

    /// <summary>
    /// (T-110) O nome da lista que o texto já é (regra 2: "Plataforma", "ação" → "Ação"), ou <c>null</c>. O
    /// <c>ClienteScreenScraper</c> aceita o nome em <c>pt</c> só assim; senão, normaliza o <c>en</c> pelo mapa.
    /// </summary>
    public static string? NaLista(string? texto) =>
        string.IsNullOrWhiteSpace(texto) ? null : PorChaveDaLista.GetValueOrDefault(Chave(texto));

    /// <summary>
    /// Verdadeiro se o rótulo inteiro (ou cada parte de um composto) é conhecido do mapa, mesmo que mapeie para
    /// <c>null</c> de propósito. A <c>Arkyn.Dats</c> (T-110) lista os desconhecidos com a contagem.
    /// </summary>
    public static bool Conhecido(string rotulo) =>
        rotulo.Split('/').All(parte => Mapa.ContainsKey(Chave(parte)));

    /// <summary>Chave de comparação: minúsculas, sem acento e só letras e dígitos.</summary>
    internal static string Chave(string texto)
    {
        var decomposto = texto.Normalize(NormalizationForm.FormD);
        var chave = new StringBuilder(decomposto.Length);
        foreach (var c in decomposto)
        {
            if (char.IsLetterOrDigit(c) && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                chave.Append(char.ToLowerInvariant(c));
            }
        }
        return chave.ToString();
    }

    private static FrozenDictionary<string, string?> MontarMapa()
    {
        var mapa = new Dictionary<string, string?>(StringComparer.Ordinal);
        void Incluir(string rotulo, string? genero)
        {
            if (!mapa.TryAdd(Chave(rotulo), genero) && mapa[Chave(rotulo)] != genero)
            {
                throw new InvalidOperationException($"Rótulo de gênero com dois destinos: '{rotulo}'.");
            }
        }
        foreach (var genero in Todos)
        {
            Incluir(genero, genero); // regra 2: o nome da lista volta igual
        }
        foreach (var (genero, rotulos) in Origens.Concat(SinonimosScreenScraper))
        {
            foreach (var rotulo in rotulos)
            {
                Incluir(rotulo, genero);
            }
        }
        foreach (var rotulo in SemGenero)
        {
            Incluir(rotulo, null);
        }
        return mapa.ToFrozenDictionary(StringComparer.Ordinal);
    }
}

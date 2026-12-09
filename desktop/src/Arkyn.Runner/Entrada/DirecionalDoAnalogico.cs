// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Libretro;

namespace Arkyn.Runner.Entrada;

/// <summary>As 8 direções do analógico como direcional (e nenhuma, no centro). O valor é o setor: k × 45°, a partir da direita.</summary>
public enum DirecaoAnalogico
{
    Nenhuma = -1,
    Direita = 0,
    CimaDireita = 1,
    Cima = 2,
    CimaEsquerda = 3,
    Esquerda = 4,
    BaixoEsquerda = 5,
    Baixo = 6,
    BaixoDireita = 7,
}

/// <summary>
/// (v20, DU-37, T-159; §6.4 "Analógico como direcional") O analógico esquerdo como direcional de 8 setores, nos sistemas
/// cujo controle não tem analógico. Pura (testável sem SDL), com estado só para as duas histereses:
/// <list type="bullet">
/// <item>zona morta radial: liga acima de <see cref="RaioLiga"/> do raio e solta abaixo de <see cref="RaioSolta"/>;</item>
/// <item>cardinais de 50° (±<see cref="MeioCardinal"/>) e diagonais de 40° (±<see cref="MeioDiagonal"/>), para o "correr
/// para a direita" não virar diagonal por engano;</item>
/// <item>histerese angular de <see cref="HistereseGraus"/>: a direção atual só troca quando o ângulo sai do setor dela
/// alargado de 5° de cada lado.</item>
/// </list>
/// Os números são o ponto de partida (afinar no ROG com o <c>--diagnostico</c>, que mostra a direção derivada).
/// </summary>
public sealed class DirecionalDoAnalogico
{
    public const double RaioLiga = 0.30;
    public const double RaioSolta = 0.22;
    public const double MeioCardinal = 25.0;
    public const double MeioDiagonal = 20.0;
    public const double HistereseGraus = 5.0;

    public DirecaoAnalogico Atual { get; private set; } = DirecaoAnalogico.Nenhuma;

    /// <summary>Esquece a direção (o próximo empurrão começa do zero).</summary>
    public void Zerar() => Atual = DirecaoAnalogico.Nenhuma;

    /// <summary>Eixos da SDL (−32768..32767; Y positivo = para baixo). Devolve a direção desta leitura.</summary>
    public DirecaoAnalogico Atualizar(short x, short y)
    {
        var nx = Normalizar(x);
        var ny = -Normalizar(y); // na SDL o Y cresce para baixo; aqui, para cima
        var raio = Math.Sqrt((nx * nx) + (ny * ny));
        var ligado = Atual != DirecaoAnalogico.Nenhuma;
        if (ligado ? raio < RaioSolta : raio <= RaioLiga)
        {
            Atual = DirecaoAnalogico.Nenhuma;
            return Atual;
        }
        var graus = Math.Atan2(ny, nx) * 180.0 / Math.PI;
        if (ligado && Distancia(graus, Centro(Atual)) <= Meio(Atual) + HistereseGraus)
        {
            return Atual;
        }
        Atual = Setor(graus);
        return Atual;
    }

    /// <summary>O setor de um ângulo (graus, 0 = direita, 90 = cima), sem histerese. No limite exato, o cardinal.</summary>
    public static DirecaoAnalogico Setor(double graus)
    {
        for (var k = 0; k < 8; k += 2)
        {
            if (Distancia(graus, k * 45.0) <= MeioCardinal)
            {
                return (DirecaoAnalogico)k;
            }
        }
        var melhor = 1;
        for (var k = 3; k < 8; k += 2)
        {
            if (Distancia(graus, k * 45.0) < Distancia(graus, melhor * 45.0))
            {
                melhor = k;
            }
        }
        return (DirecaoAnalogico)melhor;
    }

    /// <summary>Os bits do D-pad do RetroPad (bit n = RETRO_DEVICE_ID_JOYPAD n) de uma direção.</summary>
    public static ushort Mascara(DirecaoAnalogico d)
    {
        const int cima = 1 << (int)Retro.Cima, baixo = 1 << (int)Retro.Baixo, esquerda = 1 << (int)Retro.Esquerda, direita = 1 << (int)Retro.Direita;
        return (ushort)(d switch
        {
            DirecaoAnalogico.Direita => direita,
            DirecaoAnalogico.CimaDireita => cima | direita,
            DirecaoAnalogico.Cima => cima,
            DirecaoAnalogico.CimaEsquerda => cima | esquerda,
            DirecaoAnalogico.Esquerda => esquerda,
            DirecaoAnalogico.BaixoEsquerda => baixo | esquerda,
            DirecaoAnalogico.Baixo => baixo,
            DirecaoAnalogico.BaixoDireita => baixo | direita,
            _ => 0,
        });
    }

    /// <summary>Nome curto para o log e o <c>--diagnostico</c> (só ASCII: a fonte de depuração da SDL não tem acento).</summary>
    public static string Nome(DirecaoAnalogico d) => d switch
    {
        DirecaoAnalogico.Direita => "direita",
        DirecaoAnalogico.CimaDireita => "cima-direita",
        DirecaoAnalogico.Cima => "cima",
        DirecaoAnalogico.CimaEsquerda => "cima-esquerda",
        DirecaoAnalogico.Esquerda => "esquerda",
        DirecaoAnalogico.BaixoEsquerda => "baixo-esquerda",
        DirecaoAnalogico.Baixo => "baixo",
        DirecaoAnalogico.BaixoDireita => "baixo-direita",
        _ => "centro",
    };

    private static double Normalizar(short v) => Math.Clamp(v / 32767.0, -1.0, 1.0);

    private static double Centro(DirecaoAnalogico d) => (int)d * 45.0;

    private static double Meio(DirecaoAnalogico d) => (int)d % 2 == 0 ? MeioCardinal : MeioDiagonal;

    /// <summary>Distância angular (0..180).</summary>
    private static double Distancia(double a, double b)
    {
        var d = Math.Abs(a - b) % 360.0;
        return d > 180.0 ? 360.0 - d : d;
    }
}

// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Runner.Laco;
using SDL;

namespace Arkyn.Runner.Tests;

public class AceleracaoTests
{
    [Fact]
    public void Mede_a_velocidade_contra_o_1x_do_laco_e_o_pior_segundo()
    {
        var a = new Aceleracao(60);
        Assert.True(a.Comecar(12, 10.0));
        Assert.False(a.Comecar(6, 10.1)); // repetição do aperto não reinicia
        Assert.Equal(12, a.Velocidade);

        // 3 s a 60 voltas por segundo: 12 quadros por volta, menos no 2º segundo (11 por volta).
        var t = 10.0;
        for (var volta = 1; volta <= 180; volta++)
        {
            t = 10.0 + (volta / 60.0);
            a.Contar(volta is > 60 and <= 120 ? 11 : 12, t);
        }
        var m = a.Terminar(t)!.Value;

        Assert.False(a.Ativa);
        Assert.Equal(1, a.Velocidade);
        Assert.Equal(12, m.Pedida);
        Assert.Equal(((12 * 120) + (11 * 60)) / 180.0, m.Medida, 3);
        Assert.Equal(11, m.PiorSegundo, 1);
        Assert.Equal(3, m.Segundos, 3);
        Assert.Null(a.Terminar(t + 1)); // soltar de novo não mede nada
    }

    [Fact]
    public void Nao_conta_quadros_fora_da_aceleracao()
    {
        var a = new Aceleracao(60);
        a.Contar(100, 1);
        a.Comecar(4, 2);
        a.Contar(4 * 30, 2.5);
        var m = a.Terminar(2.5)!.Value;

        Assert.Equal(4, m.Medida, 3);
        Assert.Equal(0, m.PiorSegundo); // menos de 1 s: sem janela
        Assert.Equal(120, m.QuadrosJogo);
    }
}

public class TransicaoAudioTests
{
    private const int Taxa = 48_000;

    /// <summary>Senoide estéreo de volume alto (o pior caso para o clique).</summary>
    private static short[] Seno(int pares, int inicio = 0)
    {
        var s = new short[pares * 2];
        for (var i = 0; i < pares; i++)
        {
            var v = (short)(20_000 * Math.Sin(2 * Math.PI * 440 * (inicio + i) / Taxa));
            s[2 * i] = v;
            s[(2 * i) + 1] = (short)-v;
        }
        return s;
    }

    /// <summary>Maior salto entre pares vizinhos, por canal.</summary>
    private static int MaiorSalto(IReadOnlyList<short> fila)
    {
        var maior = 0;
        for (var i = 2; i < fila.Count; i++)
        {
            maior = Math.Max(maior, Math.Abs(fila[i] - fila[i - 2]));
        }
        return maior;
    }

    [Fact]
    public void Som_silencio_som_sem_degrau_maior_que_o_da_propria_onda()
    {
        var t = new TransicaoAudio(Taxa);
        var fila = new List<short>();
        var quadro = Taxa / 60;
        var pos = 0;

        void Som(int quadros)
        {
            for (var q = 0; q < quadros; q++, pos += quadro)
            {
                fila.AddRange(t.Som(Seno(quadro, pos)).ToArray());
            }
        }

        Som(10);
        var saltoDaOnda = MaiorSalto(fila[(2 * quadro)..]); // a onda sozinha (depois da rampa inicial)
        for (var q = 0; q < 30; q++)
        {
            fila.AddRange(t.Silencio(quadro).ToArray()); // acelerando: mudo
            pos += quadro * 12;
        }
        Som(10); // soltou: volta a 1x

        Assert.Equal((10 + 30 + 10) * quadro * 2, fila.Count); // as rampas não mudam a duração
        // Na rampa, o salto pode passar o da onda em no máximo volume ÷ pares da rampa (20.000 / 240 ≈ 83).
        var folga = (20_000 / t.AmostrasRampa) + 1;
        Assert.True(MaiorSalto(fila) <= saltoDaOnda + folga, $"salto {MaiorSalto(fila)} > {saltoDaOnda} + {folga}");

        // Sem a transição, o corte e a volta dão degraus de até 20.000.
        var cru = new List<short>();
        cru.AddRange(Seno(quadro, 100));
        cru.AddRange(new short[quadro * 2]);
        cru.AddRange(Seno(quadro, 333));
        Assert.True(MaiorSalto(cru) > 5 * saltoDaOnda);
    }

    [Fact]
    public void Rampa_de_entrada_atravessa_blocos_curtos_e_som_sem_transicao_passa_igual()
    {
        var t = new TransicaoAudio(Taxa); // 240 pares de rampa
        Assert.Equal(240, t.AmostrasRampa);
        var bloco = Seno(100);
        var primeiro = t.Som(bloco).ToArray();
        Assert.Equal(0, primeiro[0]);
        var segundo = t.Som(Seno(100, 100)).ToArray();
        Assert.NotEqual(Seno(100, 100), segundo); // ainda na rampa (100..199 de 240)
        _ = t.Som(Seno(100, 200)).ToArray();
        Assert.Equal(Seno(100, 300), t.Som(Seno(100, 300)).ToArray()); // rampa acabou: passa igual
        Assert.False(t.Mudo);
        Assert.True(t.Silencio(0).IsEmpty);
        Assert.False(t.Mudo);
    }

    [Theory]
    [InlineData(new[] { 1, 2, 4, 6, 8, 12 }, 2)]
    [InlineData(new[] { 1, 4, 8 }, 4)]
    [InlineData(new[] { 1 }, 1)]
    public void T126_o_acelerar_comeca_em_2x_ou_na_menor_acima_de_1x(int[] velocidades, int esperada) =>
        Assert.Equal(esperada, OpcoesJogo.VelocidadeInicial(velocidades));
}

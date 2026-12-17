// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Entrada;
using Arkyn.Runner.Hud;

namespace Arkyn.Runner.Laco;

/// <summary>
/// (T-147, A-04) Um modo de medição, vitrine ou spike que decora a <see cref="SessaoJogo"/> pelos ganchos abaixo, sem
/// <c>if</c> no caminho de produção. Cada gancho tem o padrão "não faz nada"; o modo só sobrescreve o que usa.
/// </summary>
internal interface IModoLaco
{
    /// <summary>Na montagem, antes do latch: fontes de entrada a mais (teclado como RetroPad, controle de mentira).</summary>
    void FontesDeEntrada(List<IEntradaRetroPad> fontes) { }

    /// <summary>Na montagem: a entrada que o núcleo vê (um decorador dela).</summary>
    IEntradaRetroPad EntradaDoNucleo(IEntradaRetroPad entrada) => entrada;

    /// <summary>No fim da montagem (logs do modo, vitrines que rodam sozinhas).</summary>
    void Montou(SessaoJogo s) { }

    /// <summary>A cada volta, depois dos atalhos e antes do núcleo (medições pelo mesmo caminho dos atalhos).</summary>
    void AntesDoPasso(SessaoJogo s) { }

    /// <summary>A velocidade de cada volta sem o M2 (nulo = 1×).</summary>
    int? VelocidadeFixa => null;

    /// <summary>No fim do aquecimento (<see cref="SessaoJogo.AquecimentoS"/>), quando a medição começa.</summary>
    void FimDoAquecimento(SessaoJogo s, double agora) { }

    /// <summary>A cada volta, depois da medição e antes do fim pelo tempo.</summary>
    void DepoisDosQuadros(SessaoJogo s, double agora) { }

    /// <summary>A cada volta, logo antes do HUD e do present, com os segundos desde a entrada da cola.</summary>
    void AntesDeApresentar(SessaoJogo s, double desdeCola) { }

    /// <summary>O texto da velocidade no resumo (nulo = o padrão "1x (M2 = N×)").</summary>
    string? ResumoVelocidade => null;
}

/// <summary>
/// (T-147) Os modos ligados nesta sessão, na ordem de chamada. O pedido do Shell não liga nenhum: a lista é vazia e cada
/// gancho é um laço sobre zero itens. As opções vêm da linha de comando (<see cref="Program"/>).
/// </summary>
internal sealed class ModosLaco(IReadOnlyList<IModoLaco> modos)
{
    public static readonly ModosLaco Nenhum = new([]);

    public IReadOnlyList<IModoLaco> Lista => modos;

    public static ModosLaco Criar(OpcoesJogo o)
    {
        var lista = new List<IModoLaco>();
        if (o.AcelerarSempre)
        {
            lista.Add(new ModoAcelerarSempre(o.Velocidade));
        }
        if (o.AlternarAceleracaoS > 0)
        {
            lista.Add(new ModoAlternarAceleracao(o.AlternarAceleracaoS));
        }
        if (o.RoteiroRewind is { } roteiro)
        {
            lista.Add(new ModoRoteiroRewind(roteiro));
        }
        if (o.TecladoRetroPad)
        {
            lista.Add(new ModoTecladoRetroPad());
        }
        if (!o.Latch)
        {
            lista.Add(new ModoSemLatch());
        }
        if (o.RoteiroAtalhos)
        {
            lista.Add(new ModoRoteiroAtalhos());
        }
        if (o.RoteiroTurbo)
        {
            lista.Add(new ModoRoteiroTurbo());
        }
        if (o.FalharEntrada)
        {
            lista.Add(new ModoFalharEntrada());
        }
        if (o.VitrineAvisos)
        {
            lista.Add(new ModoVitrineAvisos());
        }
        if (o.VitrineMovimento)
        {
            lista.Add(new ModoVitrineMovimento());
        }
        if (o.VitrineCola)
        {
            lista.Add(new ModoVitrineCola());
        }
        if (o.AutoEstado)
        {
            lista.Add(new ModoAutoEstado());
        }
        return lista.Count == 0 ? Nenhum : new ModosLaco(lista);
    }

    public void FontesDeEntrada(List<IEntradaRetroPad> fontes)
    {
        foreach (var m in modos)
        {
            m.FontesDeEntrada(fontes);
        }
    }

    public IEntradaRetroPad EntradaDoNucleo(IEntradaRetroPad entrada)
    {
        foreach (var m in modos)
        {
            entrada = m.EntradaDoNucleo(entrada);
        }
        return entrada;
    }

    public void Montou(SessaoJogo s)
    {
        foreach (var m in modos)
        {
            m.Montou(s);
        }
    }

    public void AntesDoPasso(SessaoJogo s)
    {
        foreach (var m in modos)
        {
            m.AntesDoPasso(s);
        }
    }

    public int? VelocidadeFixa
    {
        get
        {
            foreach (var m in modos)
            {
                if (m.VelocidadeFixa is { } v)
                {
                    return v;
                }
            }
            return null;
        }
    }

    public void FimDoAquecimento(SessaoJogo s, double agora)
    {
        foreach (var m in modos)
        {
            m.FimDoAquecimento(s, agora);
        }
    }

    public void DepoisDosQuadros(SessaoJogo s, double agora)
    {
        foreach (var m in modos)
        {
            m.DepoisDosQuadros(s, agora);
        }
    }

    public void AntesDeApresentar(SessaoJogo s, double desdeCola)
    {
        foreach (var m in modos)
        {
            m.AntesDeApresentar(s, desdeCola);
        }
    }

    public string? ResumoVelocidade => modos.Select(m => m.ResumoVelocidade).FirstOrDefault(t => t is not null);
}

/// <summary><c>--acelerar-sempre</c>: a sessão inteira na velocidade pedida (medição do N× com vsync, T-006 e T-031), medida depois do aquecimento.</summary>
internal sealed class ModoAcelerarSempre(int velocidade) : IModoLaco
{
    public void Montou(SessaoJogo s) => Log.Info($"Sessão inteira a {velocidade}x (medição do N× com vsync; medida depois do aquecimento).");

    public int? VelocidadeFixa => velocidade;

    public void FimDoAquecimento(SessaoJogo s, double agora) => s.Aceleracao.Comecar(velocidade, agora);

    public string? ResumoVelocidade => $"{velocidade}x a sessão toda";
}

/// <summary><c>--alternar-aceleracao S</c> (medição da T-031): acelera e solta sozinho a cada S segundos, pelo mesmo caminho do M2.</summary>
internal sealed class ModoAlternarAceleracao(double periodoS) : IModoLaco
{
    private double _proxima = SessaoJogo.AquecimentoS;

    public void Montou(SessaoJogo s) => Log.Info($"Medição: acelera e solta sozinho a cada {periodoS:0.##} s.");

    public void AntesDoPasso(SessaoJogo s)
    {
        if (s.Anterior < _proxima)
        {
            return;
        }
        if (!s.ComecarAceleracao(s.VelocidadePainel))
        {
            s.TerminarAceleracao();
        }
        _proxima += periodoS;
    }
}

/// <summary><c>--rewind-aos S --segurar-rewind D</c> (medição da T-030): o M1 segurado e solto sozinho, pelo mesmo caminho do atalho.</summary>
internal sealed class ModoRoteiroRewind(RoteiroRewind roteiro) : IModoLaco
{
    private bool _segurando;

    public void AntesDoPasso(SessaoJogo s)
    {
        if (roteiro.Segurando(s.Anterior) == _segurando)
        {
            return;
        }
        _segurando = !_segurando;
        if (_segurando)
        {
            s.ComecarRewind();
            s.Avisos.DispensarDesfazer();
        }
        else
        {
            s.Rewind?.Terminar(s.Anterior);
        }
    }
}

/// <summary><c>--teclado-retropad</c> (spike T-009): o teclado chega ao núcleo como RetroPad, para provar o latch sem controle.</summary>
internal sealed class ModoTecladoRetroPad : IModoLaco
{
    public void FontesDeEntrada(List<IEntradaRetroPad> fontes)
    {
        fontes.Add(new EntradaTecladoSpike());
        Log.Aviso("SPIKE: teclado chegando ao núcleo como RetroPad (--teclado-retropad).");
    }
}

/// <summary><c>--sem-latch</c> (controle negativo da T-009): o latch desligado vem das opções; aqui só o aviso.</summary>
internal sealed class ModoSemLatch : IModoLaco
{
    public void FontesDeEntrada(List<IEntradaRetroPad> fontes) => Log.Aviso("SPIKE: latch desligado (--sem-latch), controle negativo da T-009.");
}

/// <summary><c>--atalhos-roteiro</c> (aceite da T-032 sem controle no PC): View + Menu e View + RT de mentira.</summary>
internal sealed class ModoRoteiroAtalhos : IModoLaco
{
    public void FontesDeEntrada(List<IEntradaRetroPad> fontes)
    {
        fontes.Add(new EntradaRoteiroAtalhos());
        Log.Aviso("TESTE: controle de mentira com View + Menu e View + RT (--atalhos-roteiro).");
    }
}

/// <summary>
/// <c>--turbo-roteiro</c> (aceite da T-224 sem controle no PC): o A segurado de 1 a 5 s a 1Ã— e de 7 a 11 s a 2Ã—
/// (<see cref="EntradaRoteiroTurbo"/>); o nÃºcleo vÃª a rajada do turbo do pedido, e o log traz os apertos por segundo.
/// </summary>
internal sealed class ModoRoteiroTurbo : IModoLaco
{
    private readonly EntradaRoteiroTurbo _roteiro = new();
    private EntradaRoteiroTurbo.Contador? _contador;

    public int? VelocidadeFixa => _roteiro.Agora >= EntradaRoteiroTurbo.InicioDo2x ? 2 : null;

    public void FontesDeEntrada(List<IEntradaRetroPad> fontes)
    {
        fontes.Add(_roteiro);
        Log.Aviso("TESTE: A segurado de 1 a 5 s a 1x e de 7 a 11 s a 2x (--turbo-roteiro).");
    }

    public IEntradaRetroPad EntradaDoNucleo(IEntradaRetroPad entrada) => _contador = new EntradaRoteiroTurbo.Contador(entrada, _roteiro);

    public void DepoisDosQuadros(SessaoJogo s, double agora) => _contador?.TalvezResumir();
}

/// <summary>
/// <c>--falhar-entrada</c> (aceite da T-147, A-12): a entrada que o núcleo vê lança no <c>input_poll</c> e no
/// <c>input_state</c>. O callback loga e devolve neutro (<see cref="Libretro.FalhasCallback"/>), e o jogo segue.
/// </summary>
internal sealed class ModoFalharEntrada : IModoLaco
{
    public IEntradaRetroPad EntradaDoNucleo(IEntradaRetroPad entrada)
    {
        Log.Aviso("TESTE: a entrada do núcleo lança exceção a cada chamada (--falhar-entrada).");
        return new EntradaQueFalha(entrada);
    }

    private sealed class EntradaQueFalha(IEntradaRetroPad entrada) : IEntradaRetroPad
    {
        public void Atualizar()
        {
            entrada.Atualizar();
            throw new InvalidOperationException("falha de teste no input_poll (--falhar-entrada)");
        }

        public ushort Botoes(uint porta) => throw new InvalidOperationException("falha de teste no input_state (--falhar-entrada)");

        public short Analogico(uint porta, uint indice, uint id) => entrada.Analogico(porta, indice, id);
    }
}

/// <summary><c>--vitrine-avisos</c> (conferência da T-102): todas as pílulas de aviso, uma por segundo.</summary>
internal sealed class ModoVitrineAvisos : IModoLaco
{
    public void Montou(SessaoJogo s) => _ = VitrineAvisos.Rodar(s.Avisos, s.Hud.Origem);
}

/// <summary><c>--vitrine-movimento</c> (conferência da T-201): cada momento do movimento das pílulas, num relógio parado.</summary>
internal sealed class ModoVitrineMovimento : IModoLaco
{
    private VitrineMovimento? _vitrine;

    public void Montou(SessaoJogo s) => _vitrine = new VitrineMovimento(s.Hud, s.Avisos, s.FonteQuadro);

    public void AntesDeApresentar(SessaoJogo s, double desdeCola) => _vitrine?.Passo();
}

/// <summary><c>--vitrine-cola</c> (conferência da T-104): a cola com o controle, depois com o teclado, e uma captura com ela na tela.</summary>
internal sealed class ModoVitrineCola : IModoLaco
{
    private VitrineCola? _vitrine;

    public void Montou(SessaoJogo s)
    {
        _vitrine = new VitrineCola(s.Hud.Origem);
        _vitrine.Comecar();
    }

    public void AntesDeApresentar(SessaoJogo s, double desdeCola) => _vitrine?.Passo(desdeCola, () =>
    {
        _ = s.Capturas.Capturar(s.FonteQuadro); // o quadro do núcleo, sem a cola
        _ = s.Rapidos.Salvar(); // a miniatura do slot também
    });
}

/// <summary><c>--auto-estado</c> (spike T-005): grava o estado em memória aos 60 s e carrega aos 120 s.</summary>
internal sealed class ModoAutoEstado : IModoLaco
{
    private bool _gravou, _carregou;

    public void DepoisDosQuadros(SessaoJogo s, double agora)
    {
        if (!_gravou && agora >= 60)
        {
            s.Estado = LacoJogo.Gravar(s.Nucleo);
            _gravou = true;
        }
        if (!_carregou && agora >= 120 && s.Estado is not null)
        {
            LacoJogo.Carregar(s.Nucleo, s.Estado);
            _carregou = true;
        }
    }
}

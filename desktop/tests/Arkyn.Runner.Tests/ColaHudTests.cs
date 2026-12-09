// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.InteropServices;
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Runner.Hud;
using Arkyn.Runner.Laco;
using Arkyn.Runner.Libretro;
using Arkyn.Runner.Painel;
using SDL;
using Atalho = System.Collections.Generic.IReadOnlyList<Arkyn.Core.Contrato.Ponte.Entrada>;
using EntradaAtalho = Arkyn.Core.Contrato.Ponte.Entrada;

namespace Arkyn.Runner.Tests;

/// <summary>
/// T-104 (R-01 = V-30): a cola de atalhos do HUD em lógica pura, sem SDL. A montagem segue as regras da cola do painel
/// e as medidas da T-103 (<c>design/cola-hud/montagem.json</c>, cujas posições estão copiadas aqui); os casos são os de
/// <c>variantes.png</c>. As imagens desenhadas vão para <c>%TEMP%\Arkyn\testes-t104\</c> para a conferência visual.
/// </summary>
public sealed class ColaHudTests : IDisposable
{
    private static readonly string PastaImagens = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Arkyn", "testes-t104")).FullName;
    private static readonly RecursosCola Todos = new(true, [1, 2, 4, 6, 8, 12], 10);
    private static readonly EntradaAtalho View = EntradaAtalho.DeBotao(BotaoPad.Back, "View");

    private readonly ColaSkia _skia = new();

    public void Dispose() => _skia.Dispose();

    /// <summary>Largura de mentira (14 px por letra, "+" de 14): os testes de regra não dependem da fonte.</summary>
    private static float Falsa(string texto, float tamanho, int peso) => texto.Length * 14 * (tamanho / 24);

    private static IReadOnlyList<ItemCola> Itens(OrigemEntrada origem, Controles? c = null, int velocidade = 4, RecursosCola? r = null) =>
        RegrasCola.Itens(c ?? CatalogoFuncoes.Padrao, origem, velocidade, r ?? Todos);

    private static Atalho[] Lista(params Atalho[] atalhos) => atalhos;

    private static string[] Nomes(MontagemCola m) =>
        [.. m.Pecas.Select(p => p.Tipo switch { TipoPecaCola.Rotulo => p.Texto!, TipoPecaCola.Divisor => "|", _ => p.Nome! })];

    // ------------------------------------------------------------------ padrão

    [Fact]
    public void Padrao_do_controle_e_um_bloco_so_com_o_View_escrito_uma_vez()
    {
        var itens = Itens(OrigemEntrada.Controle);

        Assert.Equal(["Painel", "Rebobinar", "Acelerar 4×", "Salvar", "Carregar"], itens.Select(i => i.Rotulo));
        var grupos = RegrasCola.Grupos(itens);
        Assert.Single(grupos);
        Assert.Equal("BACK", grupos[0].Mod!.Codigo);
        var m = RegrasCola.Montar(itens, Falsa);
        Assert.Equal(["view", "mais", "menu", "Painel", "lt", "Rebobinar", "rt", "Acelerar 4×", "rb", "Salvar", "lb", "Carregar"], Nomes(m));
        Assert.DoesNotContain(m.Pecas, p => p.Tipo == TipoPecaCola.Divisor);
    }

    [Fact]
    public void Padrao_do_teclado_e_teclas_soltas_a_28_px_sem_divisor()
    {
        var m = RegrasCola.Montar(Itens(OrigemEntrada.Teclado), Falsa);

        Assert.Equal(["tecla-f1", "Painel", "tecla-backspace", "Rebobinar", "tecla-tab", "Acelerar 4×", "tecla-f2", "Salvar", "tecla-f4", "Carregar"], Nomes(m));
        var painel = m.Pecas[1];
        var backspace = m.Pecas[2];
        Assert.Equal(painel.X + painel.Largura + 28, backspace.X, 0.5f); // rótulo → glifo seguinte (arredondado)
        Assert.Equal(56, m.Pecas[0].Largura); // F1: 2 letras de mentira (28) + 2 × 14
        Assert.Equal(m.Pecas[0].X + m.Pecas[0].Largura + 10, painel.X); // glifo → rótulo
    }

    /// <summary>
    /// Com a Sora de verdade, as posições batem com o <c>montagem.json</c> da T-103: ±1 px por texto medido antes da peça
    /// (rótulo ou tecla), porque o <c>SKFont.MeasureText</c> e o Chromium diferem um pouco (Voltar: 75,58 × 74,52).
    /// T-136: o <c>montagem.json</c> ainda é o de "Voltar"; aqui, tudo depois do rótulo do rewind anda os 54 px a mais de
    /// "Rebobinar" na Sora 24/600, até a T-103 ser exportada de novo.
    /// </summary>
    [Theory]
    [InlineData(0, 1108, "view:8,mais:64,menu:86,Painel:144,lt:247,Rebobinar:315,rt:472,Acelerar 4×:540,rb:707,Salvar:789,lb:893,Carregar:975")]
    [InlineData(1, 1121, "tecla-f1:8,Painel:70,tecla-backspace:173,Rebobinar:344,tecla-tab:501,Acelerar 4×:584,tecla-f2:751,Salvar:817,tecla-f4:921,Carregar:988")]
    public void Montagem_com_a_Sora_bate_com_a_referencia_da_T103(int origem, int largura, string esperado)
    {
        var m = RegrasCola.Montar(Itens((OrigemEntrada)origem), _skia.Medir);
        var pecas = esperado.Split(',').Select(p => p.Split(':')).ToArray();

        Assert.Equal(pecas.Select(p => p[0]), Nomes(m));
        var medidos = 0;
        for (var i = 0; i < pecas.Length; i++)
        {
            var real = m.Pecas[i];
            Assert.True(Math.Abs(real.X - float.Parse(pecas[i][1], System.Globalization.CultureInfo.InvariantCulture)) <= medidos + 0.5f,
                $"{pecas[i][0]}: esperado x {pecas[i][1]} ± {medidos}, veio {real.X}");
            if (real.Tipo is TipoPecaCola.Glifo or TipoPecaCola.Mais)
            {
                Assert.Equal(8, real.Y);
                Assert.Equal(48, real.Altura);
            }
            medidos += real.Tipo == TipoPecaCola.Rotulo || real.Entrada?.Tipo == TipoEntrada.Tecla ? 1 : 0;
        }
        Assert.InRange(m.Largura, largura - medidos, largura + medidos);
        Assert.Equal(64, m.Altura);
        Assert.Equal(5, m.Itens);
    }

    [Fact]
    public void Larguras_dos_glifos_da_especificacao()
    {
        float L(EntradaAtalho e) => RegrasCola.LarguraGlifo(e, _skia.Medir);

        Assert.Equal(48, L(EntradaAtalho.DeBotao(BotaoPad.A, "A")));
        Assert.Equal(72, L(EntradaAtalho.DeBotao(BotaoPad.LeftShoulder, "LB")));
        Assert.Equal(58, L(EntradaAtalho.DeBotao(BotaoPad.RightTrigger, "RT")));
        Assert.Equal(64, L(EntradaAtalho.DePaddle(Paddle.M1)));
        Assert.Equal(52, L(EntradaAtalho.DeTecla("F1")));
        Assert.InRange(L(EntradaAtalho.DeTecla("Backspace")), 160, 162); // 161 no Chromium
        Assert.Equal(L(EntradaAtalho.DeTecla("Left Ctrl")), L(EntradaAtalho.DeTecla("Right Ctrl"))); // o rótulo é "Ctrl" nos dois
        Assert.Equal(96, RegrasCola.LarguraGlifo(EntradaAtalho.DeBotao(BotaoPad.A, "A"), _skia.Medir, k: 2)); // escala com a tela
        Assert.Equal("tecla-ctrl", RegrasCola.NomeGlifo(EntradaAtalho.DeTecla("Left Ctrl")));
        Assert.Equal("tecla-esc", RegrasCola.NomeGlifo(EntradaAtalho.DeTecla("Escape")));
    }

    // ------------------------------------------------------------------ função sem atalho

    [Fact]
    public void Funcao_sem_atalho_da_origem_some()
    {
        // Carregar só no teclado: some da cola do controle e fica na do teclado.
        var c = CatalogoFuncoes.Padrao.Com(FuncaoControle.CarregarRapido, Lista([EntradaAtalho.DeTecla("F4")]));
        Assert.Equal(["Painel", "Rebobinar", "Acelerar 4×", "Salvar"], Itens(OrigemEntrada.Controle, c).Select(i => i.Rotulo));
        Assert.Equal("Carregar", Itens(OrigemEntrada.Teclado, c)[^1].Rotulo);

        // Painel sem nenhum atalho: some das duas.
        var semPainel = CatalogoFuncoes.Padrao.Com(FuncaoControle.Painel, []);
        Assert.Equal("Rebobinar", Itens(OrigemEntrada.Controle, semPainel)[0].Rotulo);
        Assert.Equal("Rebobinar", Itens(OrigemEntrada.Teclado, semPainel)[0].Rotulo);

        // Nenhuma das cinco com atalho: a cola não aparece.
        var nada = CatalogoFuncoes.Padrao;
        foreach (var (f, _) in RegrasCola.Funcoes)
        {
            nada = nada.Com(f, []);
        }
        Assert.True(RegrasCola.Montar(Itens(OrigemEntrada.Controle, nada), Falsa).EhVazia);
    }

    [Fact]
    public void Traseiro_solto_depois_de_um_divisor_e_carregar_some()
    {
        // variantes.png, 3º caso: Salvar no M1, Carregar só no teclado.
        var c = CatalogoFuncoes.Padrao
            .Com(FuncaoControle.SalvarRapido, Lista([EntradaAtalho.DePaddle(Paddle.M1)], [EntradaAtalho.DeTecla("F2")]))
            .Com(FuncaoControle.CarregarRapido, Lista([EntradaAtalho.DeTecla("F4")]));

        var m = RegrasCola.Montar(Itens(OrigemEntrada.Controle, c), Falsa);

        Assert.Equal(["view", "mais", "menu", "Painel", "lt", "Rebobinar", "rt", "Acelerar 4×", "|", "m1", "Salvar"], Nomes(m));
        var acelerar = m.Pecas[7];
        var divisor = m.Pecas[8];
        Assert.Equal(MathF.Round(acelerar.X + acelerar.Largura + 20), divisor.X);
        Assert.Equal((1f, 28f, 18f), (divisor.Largura, divisor.Altura, divisor.Y));
        Assert.Equal(divisor.X + 1 + 20, m.Pecas[9].X, 0.5f);
        Assert.Equal(64, m.Pecas[9].Largura);
    }

    [Fact]
    public void Um_vezes_e_sistema_sem_voltar_no_tempo()
    {
        // variantes.png, 5º caso: "Acelerar" sem o N; Voltar some (RN-01).
        Assert.Equal(["Painel", "Acelerar", "Salvar", "Carregar"],
            Itens(OrigemEntrada.Controle, velocidade: 1, r: Todos with { Rewind = false }).Select(i => i.Rotulo));
        // Sem velocidade acima de 1× e sem slots: só o painel e o voltar.
        Assert.Equal(["Painel", "Rebobinar"], Itens(OrigemEntrada.Teclado, r: new RecursosCola(true, [1], 0)).Select(i => i.Rotulo));
    }

    [Fact]
    public void Dois_modificadores_viram_dois_blocos_separados_pelo_divisor()
    {
        // variantes.png, 6º caso: L3 + A Salvar e L3 + ← Carregar.
        var l3 = EntradaAtalho.DeBotao(BotaoPad.LeftStick, "L3");
        var c = CatalogoFuncoes.Padrao
            .Com(FuncaoControle.SalvarRapido, Lista([l3, EntradaAtalho.DeBotao(BotaoPad.A, "A")]))
            .Com(FuncaoControle.CarregarRapido, Lista([l3, EntradaAtalho.DeBotao(BotaoPad.DpLeft, "←")]));

        var grupos = RegrasCola.Grupos(Itens(OrigemEntrada.Controle, c));
        var m = RegrasCola.Montar(Itens(OrigemEntrada.Controle, c), Falsa);

        Assert.Equal(2, grupos.Count);
        Assert.Equal(["view", "mais", "menu", "Painel", "lt", "Rebobinar", "rt", "Acelerar 4×", "|", "ls", "mais", "a", "Salvar", "dpad-esquerda", "Carregar"], Nomes(m));
    }

    // ------------------------------------------------------------------ combo de teclas

    [Fact]
    public void Combo_de_teclas_e_tecla_mais_tecla_como_o_combo_de_botoes()
    {
        // variantes.png, 4º caso: Ctrl + F2 no Salvar.
        var c = CatalogoFuncoes.Padrao.Com(FuncaoControle.SalvarRapido, Lista([View, EntradaAtalho.DeBotao(BotaoPad.RightShoulder, "RB")],
            [EntradaAtalho.DeTecla("Left Ctrl"), EntradaAtalho.DeTecla("F2")]));

        // Com a Sora de verdade (T-136: "Rebobinar" é 54 px mais largo que "Voltar"), as cinco ainda cabem em 1240.
        var m = RegrasCola.Montar(Itens(OrigemEntrada.Teclado, c), _skia.Medir);

        Assert.Equal(["tecla-f1", "Painel", "tecla-backspace", "Rebobinar", "tecla-tab", "Acelerar 4×", "tecla-ctrl", "mais", "tecla-f2", "Salvar", "tecla-f4", "Carregar"], Nomes(m));
        Assert.True(m.Largura <= 1240, $"largura {m.Largura}");
        var (ctrl, mais, f2) = (m.Pecas[6], m.Pecas[7], m.Pecas[8]);
        Assert.Equal(ctrl.X + ctrl.Largura + 8, mais.X);
        Assert.Equal(mais.X + mais.Largura + 8, f2.X);
        Assert.Equal(MathF.Round(_skia.Medir("+", 24, 600)), mais.Largura);
        Assert.DoesNotContain(m.Pecas, p => p.Tipo == TipoPecaCola.Divisor); // combo de teclas fica solto, sem bloco
    }

    [Fact]
    public void Passou_de_1240_sai_do_fim_e_o_painel_nunca_sai()
    {
        var longa = EntradaAtalho.DeTecla("Keypad Enter Muito Longo De Verdade");
        var c = CatalogoFuncoes.Padrao;
        foreach (var (f, _) in RegrasCola.Funcoes)
        {
            c = c.Com(f, Lista([longa]));
        }

        var m = RegrasCola.Montar(Itens(OrigemEntrada.Teclado, c), Falsa);

        Assert.True(m.Itens is >= 1 and < 5, $"itens: {m.Itens}");
        Assert.True(m.Largura <= 1240 || m.Itens == 1);
        Assert.Equal("Painel", m.Pecas[1].Texto);
    }

    // ------------------------------------------------------------------ troca controle ↔ teclado

    [Fact]
    public void Origem_antes_de_qualquer_entrada_e_o_controle_se_houver_um_e_depois_a_ultima_entrada()
    {
        var o = new OrigemCola();
        Assert.Equal(OrigemEntrada.Controle, o.Atual(controleConectado: true));
        Assert.Equal(OrigemEntrada.Teclado, o.Atual(controleConectado: false));

        o.Recebeu(OrigemEntrada.Teclado);
        Assert.Equal(OrigemEntrada.Teclado, o.Atual(controleConectado: true));
        o.Recebeu(OrigemEntrada.Controle);
        Assert.Equal(OrigemEntrada.Controle, o.Atual(controleConectado: false));
    }

    [Fact]
    public void Eventos_da_SDL_dizem_a_origem()
    {
        Assert.Equal(OrigemEntrada.Teclado, LacoJogo.OrigemDoEvento(Tecla(repeticao: false)));
        Assert.Null(LacoJogo.OrigemDoEvento(Tecla(repeticao: true))); // repetição não conta
        Assert.Equal(OrigemEntrada.Controle, LacoJogo.OrigemDoEvento(Botao(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH)));
        Assert.Null(LacoJogo.OrigemDoEvento(Botao(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_GUIDE))); // o Guide é do sistema
        Assert.Equal(OrigemEntrada.Controle, LacoJogo.OrigemDoEvento(Eixo(30000)));
        Assert.Null(LacoJogo.OrigemDoEvento(Eixo(4000))); // analógico parado na zona morta
    }

    [Fact]
    public void Trocar_de_origem_com_a_cola_na_tela_faz_fade_de_120_ms_sem_recomecar_os_5_s()
    {
        var t = new TempoCola();
        t.Comecar(10);
        t.Trocar(12);

        Assert.Equal(0, t.Quadro(12).Troca, 3);
        Assert.Equal(0.5, t.Quadro(12.06).Troca, 3);
        Assert.Equal(1, t.Quadro(12.2).Troca, 3);
        Assert.True(t.Quadro(14.9).Visivel);
        Assert.False(t.Quadro(15.3).Visivel); // o relógio é o da entrada (10 s), não o da troca

        var escondida = new TempoCola();
        escondida.Trocar(1); // sem cola na tela, a troca não acontece
        escondida.Comecar(2);
        Assert.Equal(1, escondida.Quadro(2.5).Troca);
    }

    [Fact]
    public void As_duas_origens_montam_colas_diferentes_com_a_mesma_ancora_a_direita()
    {
        var controle = RegrasCola.Montar(Itens(OrigemEntrada.Controle), _skia.Medir);
        var teclado = RegrasCola.Montar(Itens(OrigemEntrada.Teclado), _skia.Medir);

        Assert.NotEqual(Nomes(controle), Nomes(teclado));
        // Borda direita em 1864 nas duas (1920 − 56): a largura muda para a esquerda.
        Assert.InRange(1920 - 56 - controle.Largura, 756 - 5, 756 + 5); // 810 e 797 no Chromium com "Voltar" (montagem.json); "Rebobinar" + 54
        Assert.InRange(1920 - 56 - teclado.Largura, 743 - 10, 743 + 10);
    }

    // ------------------------------------------------------------------ tempo e pílulas

    [Fact]
    public void Entra_em_240_ms_fica_ate_5_s_e_sai_em_200_ms()
    {
        var t = new TempoCola();
        Assert.False(t.Quadro(0).Visivel); // antes de entrar no jogo

        t.Comecar(1);
        var inicio = t.Quadro(1);
        Assert.True(inicio.Visivel);
        Assert.Equal((0.0, -8.0), (inicio.Opacidade, inicio.Y));
        var meio = t.Quadro(1.12);
        Assert.InRange(meio.Opacidade, 0.85, 0.99); // ease-suave: rápido no começo
        Assert.InRange(meio.Y, -1.2, -0.08);
        Assert.True(t.Quadro(1.24).Parada);
        Assert.True(t.Quadro(5.99).Parada);
        var saindo = t.Quadro(6.1);
        Assert.InRange(saindo.Opacidade, 0.6, 0.95); // acelera ao sair: devagar no começo
        Assert.InRange(saindo.Y, -3.2, -0.4);
        Assert.False(t.Quadro(6.2).Visivel);

        t.Comecar(20); // volta do painel: entra de novo
        Assert.True(t.Quadro(21).Parada);
    }

    [Fact]
    public void Uma_pilula_de_aviso_nova_esconde_a_cola_em_120_ms_e_ela_nao_volta()
    {
        var t = new TempoCola();
        t.Comecar(0);
        Assert.False(t.ObservarPilula(Indicador.Nenhum, 0, 1));

        Assert.True(t.ObservarPilula(Indicador.Aviso, 1, 2)); // "Salvo no slot 3"
        Assert.Equal(1, t.Quadro(2).Opacidade, 3);
        var cortando = t.Quadro(2.06);
        Assert.Equal(0.5, cortando.Opacidade, 3);
        Assert.Equal(0, cortando.Y); // sem translação
        Assert.False(t.Quadro(2.13).Visivel);

        t.ObservarPilula(Indicador.Nenhum, 1, 3.6); // a pílula foi embora
        Assert.False(t.Quadro(4).Visivel); // a cola não volta até a próxima entrada

        t.Comecar(10);
        Assert.True(t.Quadro(10.5).Parada);
    }

    [Fact]
    public void Aviso_novo_com_o_mesmo_texto_e_os_indicadores_tambem_cortam()
    {
        var t = new TempoCola();
        t.ObservarPilula(Indicador.Aviso, 1, 0); // um aviso já na tela antes de a cola entrar
        t.Comecar(0.5);
        Assert.False(t.ObservarPilula(Indicador.Aviso, 1, 0.6)); // o mesmo aviso não corta
        Assert.True(t.ObservarPilula(Indicador.Aviso, 2, 1)); // um aviso novo, mesmo com o mesmo texto, corta

        var r = new TempoCola();
        r.Comecar(0);
        Assert.True(r.ObservarPilula(Indicador.Voltando, 0, 1)); // começou a voltar no tempo
        // (T-162) O acelerar não é mais pílula: o chip fica no alto à esquerda e não corta a cola.
    }

    [Fact]
    public void Painel_abrindo_esconde_na_hora()
    {
        var t = new TempoCola();
        t.Comecar(0);
        t.Esconder();

        Assert.False(t.Quadro(0.5).Visivel);
    }

    [Fact]
    public void Avisos_contam_a_serie()
    {
        var agora = 0.0;
        var avisos = new AvisosHud(() => agora);
        Assert.Equal(0, avisos.Serie);

        avisos.Mostrar("Salvo no slot 3", IconeAviso.Salvo);
        avisos.Mostrar("Salvo no slot 3", IconeAviso.Salvo);

        Assert.Equal(2, avisos.Serie);
    }

    // ------------------------------------------------------------------ botões do sistema (v21, T-177)

    [Fact]
    public void Atari_5200_poe_o_teclado_num_bloco_proprio_depois_do_divisor_so_com_o_controle()
    {
        var r = Todos with { DoSistema = ColaSistema.Itens(SistemaId.A5200) };

        var controle = Itens(OrigemEntrada.Controle, r: r);
        var teclado = Itens(OrigemEntrada.Teclado, r: r);

        // B-093: o bloco de fábrica inteiro; Salvar e Carregar saem (ficam no painel); a tecla do sistema no fim.
        Assert.Equal(["Painel", "Rebobinar", "Acelerar 4×", "Teclado do 5200"], controle.Select(i => i.Rotulo));
        Assert.Null(controle[^1].Funcao);
        Assert.DoesNotContain(teclado, i => i.Funcao is null);
        var m = RegrasCola.Montar(controle, _skia.Medir);
        Assert.Equal(["view", "mais", "menu", "Painel", "lt", "Rebobinar", "rt", "Acelerar 4×", "|", "lb", "Teclado do 5200"], Nomes(m));
        Assert.True(m.Largura <= MedidasCola.LarguraMax);
        Gravar(_skia.Desenhar(m, 1), "cola-a5200-1080.png");
    }

    [Fact]
    public void Atari_2600_poe_Reset_e_Select_num_bloco_proprio_e_o_View_aparece_uma_vez_no_bloco_de_fabrica()
    {
        Assert.Equal(["Reset", "Select", "Dificuldade A", "Dificuldade B", "Cor", "P&B"], ColaSistema.ChavesAtari2600.Select(i => i.Rotulo));
        Assert.Equal(["menu", "view", "lb", "lt", "ls", "rs"], ColaSistema.ChavesAtari2600.Select(i => RegrasCola.NomeGlifo(i.Atalho[0])));

        var itens = Itens(OrigemEntrada.Controle, r: Todos with { DoSistema = ColaSistema.Itens(SistemaId.A2600) });
        Assert.Equal(["Painel", "Rebobinar", "Acelerar 4×", "Reset", "Select"], itens.Select(i => i.Rotulo));
        var m = RegrasCola.Montar(itens, _skia.Medir);
        Assert.Equal(["view", "mais", "menu", "Painel", "lt", "Rebobinar", "rt", "Acelerar 4×", "|", "menu", "Reset", "view", "Select"], Nomes(m));
        Assert.Equal(5, m.Itens);
        Assert.True(m.Largura <= MedidasCola.LarguraMax);
        // Reset e Select são dois soltos a 28 px, sem divisor entre eles.
        var (reset, select) = (m.Pecas[10], m.Pecas[11]);
        Assert.Equal(MathF.Round(reset.X + reset.Largura + MedidasCola.EntreItens), select.X);
        Gravar(_skia.Desenhar(m, 1), "cola-a2600-1080.png");
        Assert.Empty(ColaSistema.Itens(SistemaId.Snes));
        Assert.Empty(ColaSistema.Itens(null));
    }

    [Fact]
    public void Sem_painel_alem_do_modificador_o_bloco_do_sistema_ainda_vem_depois_do_divisor()
    {
        var r = new RecursosCola(false, [1], 0, ColaSistema.Itens(SistemaId.A5200));

        var m = RegrasCola.Montar(Itens(OrigemEntrada.Controle, velocidade: 1, r: r), Falsa);

        Assert.Equal(["view", "mais", "menu", "Painel", "|", "lb", "Teclado do 5200"], Nomes(m));
    }

    [Theory]
    [InlineData(SistemaId.A2600)]
    [InlineData(SistemaId.A5200)]
    public void No_corte_as_teclas_do_sistema_e_o_painel_nunca_saem_e_o_acelerar_sai_antes_do_rebobinar(SistemaId sistema)
    {
        var itens = Itens(OrigemEntrada.Controle, r: Todos with { DoSistema = ColaSistema.Itens(sistema) });
        var doSistema = ColaSistema.Itens(sistema).Select(i => i.Rotulo).ToArray();
        var vistos = new HashSet<string>();
        for (var largura = 40; largura <= 600; largura += 10)
        {
            var w = largura;
            var m = RegrasCola.Montar(itens, (texto, tamanho, peso) => texto.Length > 1 ? w : 14);
            var rotulos = m.Pecas.Where(p => p.Tipo == TipoPecaCola.Rotulo).Select(p => p.Texto!).ToList();
            Assert.Equal("Painel", rotulos[0]);
            Assert.Equal(doSistema, rotulos.TakeLast(doSistema.Length));
            if (!rotulos.Contains("Rebobinar"))
            {
                Assert.DoesNotContain("Acelerar 4×", rotulos);
            }
            Assert.Equal(rotulos.Count, m.Itens);
            vistos.Add(string.Join(",", rotulos));
        }
        Assert.Equal(3, vistos.Count); // inteira, sem o Acelerar, sem os dois
    }

    // ------------------------------------------------------------------ desenho

    [Theory]
    [InlineData(0, "cola-controle-1080.png")]
    [InlineData(1, "cola-teclado-1080.png")]
    public void Desenho_tem_vidro_glifos_claros_e_rotulos(int origem, string arquivo)
    {
        var m = RegrasCola.Montar(Itens((OrigemEntrada)origem), _skia.Medir);
        var img = _skia.Desenhar(m, 1);
        var px = Pixels(img);
        Gravar(img, arquivo);

        Assert.Equal((m.Largura, 64), (img.PilulaLargura, img.PilulaAltura));
        // Vidro forte #0E1422 a 0xB8 entre dois itens (no vão de 28 depois do 1º rótulo).
        var rotulo = m.Pecas.First(p => p.Tipo == TipoPecaCola.Rotulo);
        var vidro = Ler(px, img, img.PilulaX + (int)(rotulo.X + rotulo.Largura + 14), img.PilulaY + 32);
        Assert.InRange(vidro.A, 0xB8 - 3, 0xB8 + 3);
        Assert.True(vidro.R < 20 && vidro.B < 40, $"vidro {vidro}");
        // Corpo do glifo: mais claro que o vidro (branco 24% → 13% por cima).
        var glifo = m.Pecas[0];
        var corpo = Ler(px, img, img.PilulaX + (int)glifo.X + 5, img.PilulaY + (int)glifo.Y + 24);
        Assert.True(corpo.G > vidro.G + 20, $"corpo {corpo} × vidro {vidro}");
        // Rótulo: algum pixel quase branco.
        Assert.Contains(Enumerable.Range((int)rotulo.X, (int)rotulo.Largura), x =>
            Enumerable.Range(20, 24).Any(y => Ler(px, img, img.PilulaX + x, img.PilulaY + y).G > 230));
        // Sombra só por fora.
        Assert.True(Ler(px, img, img.PilulaX + (img.PilulaLargura / 2), img.PilulaY + img.PilulaAltura + 25).A > 10);
    }

    [Fact]
    public void Desenho_das_variantes_e_em_720p()
    {
        var l3 = EntradaAtalho.DeBotao(BotaoPad.LeftStick, "L3");
        var variantes = new (string Nome, Controles C, OrigemEntrada O)[]
        {
            ("traseiro", CatalogoFuncoes.Padrao.Com(FuncaoControle.SalvarRapido, Lista([EntradaAtalho.DePaddle(Paddle.M1)])).Com(FuncaoControle.CarregarRapido, Lista([EntradaAtalho.DeTecla("F4")])), OrigemEntrada.Controle),
            ("combo-teclas", CatalogoFuncoes.Padrao.Com(FuncaoControle.SalvarRapido, Lista([EntradaAtalho.DeTecla("Left Ctrl"), EntradaAtalho.DeTecla("F2")])), OrigemEntrada.Teclado),
            ("dois-modificadores", CatalogoFuncoes.Padrao.Com(FuncaoControle.SalvarRapido, Lista([l3, EntradaAtalho.DeBotao(BotaoPad.A, "A")])).Com(FuncaoControle.CarregarRapido, Lista([l3, EntradaAtalho.DeBotao(BotaoPad.DpLeft, "←")])), OrigemEntrada.Controle),
        };
        foreach (var (nome, c, o) in variantes)
        {
            var img = _skia.Desenhar(RegrasCola.Montar(Itens(o, c), _skia.Medir), 1);
            Assert.False(img.EhVazia);
            Gravar(img, $"cola-{nome}-1080.png");
        }

        var k = 720 / 1080f;
        var m720 = RegrasCola.Montar(Itens(OrigemEntrada.Controle), _skia.Medir, k);
        var m1080 = RegrasCola.Montar(Itens(OrigemEntrada.Controle), _skia.Medir);
        Assert.Equal(43, m720.Altura);
        Assert.InRange(m720.Largura, (m1080.Largura * k) - 6, (m1080.Largura * k) + 6);
        Assert.All(m720.Pecas.Where(p => p.Tipo == TipoPecaCola.Glifo), p => Assert.Equal(MathF.Round(p.X), p.X)); // glifos no pixel inteiro
        Gravar(_skia.Desenhar(m720, k), "cola-controle-720.png");
    }

    // ------------------------------------------------------------------ apoio

    private static SDL_Event Tecla(bool repeticao)
    {
        var ev = default(SDL_Event);
        ev.key.type = SDL_EventType.SDL_EVENT_KEY_DOWN;
        ev.key.repeat = repeticao;
        return ev;
    }

    private static SDL_Event Botao(SDL_GamepadButton botao)
    {
        var ev = default(SDL_Event);
        ev.gbutton.type = SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_DOWN;
        ev.gbutton.button = (byte)botao;
        return ev;
    }

    private static SDL_Event Eixo(short valor)
    {
        var ev = default(SDL_Event);
        ev.gaxis.type = SDL_EventType.SDL_EVENT_GAMEPAD_AXIS_MOTION;
        ev.gaxis.value = valor;
        return ev;
    }

    private readonly record struct Cor(byte B, byte G, byte R, byte A)
    {
        public override string ToString() => $"#{R:X2}{G:X2}{B:X2}/{A:X2}";
    }

    private static byte[] Pixels(ImagemPilula img)
    {
        var dados = new byte[img.Passo * img.Altura];
        Marshal.Copy(img.Pixels, dados, 0, dados.Length);
        return dados;
    }

    private static Cor Ler(byte[] px, ImagemPilula img, int x, int y)
    {
        var o = (y * img.Passo) + (x * 4);
        return new Cor(px[o], px[o + 1], px[o + 2], px[o + 3]);
    }

    /// <summary>Grava a cola sobre um cinza médio (para ver vidro, filete, glifos e sombra).</summary>
    private static void Gravar(ImagemPilula img, string nome)
    {
        var px = Pixels(img);
        var saida = new byte[img.Largura * img.Altura * 4];
        for (var y = 0; y < img.Altura; y++)
        {
            for (var x = 0; x < img.Largura; x++)
            {
                var o = (y * img.Passo) + (x * 4);
                var a = px[o + 3];
                var d = ((y * img.Largura) + x) * 4;
                for (var c = 0; c < 3; c++)
                {
                    saida[d + c] = (byte)(px[o + c] + (0x5A * (255 - a) / 255));
                }
            }
        }
        QuadroPng.Gravar(Path.Combine(PastaImagens, nome), saida, img.Largura, img.Altura, FormatoPixel.Xrgb8888);
    }
}

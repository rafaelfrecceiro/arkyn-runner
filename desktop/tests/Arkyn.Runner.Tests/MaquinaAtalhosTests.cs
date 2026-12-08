// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Contrato.Ponte;
using Arkyn.Runner.Entrada;
using Arkyn.Runner.Libretro;
using EntradaPonte = Arkyn.Core.Contrato.Ponte.Entrada;

namespace Arkyn.Runner.Tests;

/// <summary>
/// T-032 e T-096: a máquina de estados dos atalhos (§6.4 "Entrada e atalhos" e "Funções da central", ADR-006 v9,
/// ADR-019) com o padrão de fábrica do contrato v7 (View + Menu/LT/RT/RB/LB/←/→; F1, Backspace, Tab, F2, F4, F6, F7, F8)
/// e um relógio de mentira, sem SDL.
/// </summary>
public sealed class MaquinaAtalhosTests
{
    private const ushort Select = 1 << (int)Retro.Select, Start = 1 << (int)Retro.Start;
    private const ushort L2 = 1 << (int)Retro.L2, R2 = 1 << (int)Retro.R2, BotaoA = 1 << (int)Retro.A;
    private const ushort Lb = 1 << (int)Retro.L, Rb = 1 << (int)Retro.R, R3 = 1 << (int)Retro.R3;
    private const int F1 = 58, Backspace = 42, Tab = 43; // scancodes da SDL (o teste só precisa de números diferentes)
    private const int F2 = 59, F4 = 61, F6 = 63, F7 = 64, F8 = 65, Shift = 225, Ctrl = 224;

    private readonly MaquinaAtalhos _m = Criar(RegrasControles.Padrao);

    [Fact]
    public void View_solto_sozinho_vira_Select_de_100_ms_no_soltar_e_nada_no_aperto()
    {
        Assert.Equal(0, _m.Filtrar(Select, 0.0));
        Assert.Equal(0, _m.Filtrar(Select, 0.5)); // segurado: retido
        Assert.Equal(Select, _m.Filtrar(0, 0.6)); // soltou: o toque chega agora
        Assert.Equal(Select, _m.Filtrar(0, 0.69));
        Assert.Equal(0, _m.Filtrar(0, 0.71));     // 100 ms depois
        Assert.Empty(_m.TomarAcoes());
    }

    [Fact]
    public void View_e_Menu_abrem_o_painel_e_nem_Select_nem_Start_chegam()
    {
        var chegou = new List<ushort>
        {
            _m.Filtrar(Select, 0.0),
            _m.Filtrar(Select | Start, 0.1),
        };
        Assert.Equal([AcaoAtalho.AbrirPainel], _m.TomarAcoes());
        chegou.Add(_m.Filtrar(Select | Start, 0.2));
        chegou.Add(_m.Filtrar(Start, 0.3));      // soltou o View: formou combo, sem toque de Select
        chegou.Add(_m.Filtrar(Start, 0.45));
        chegou.Add(_m.Filtrar(0, 0.5));

        Assert.All(chegou, m => Assert.Equal(0, m & (Select | Start)));
        Assert.Empty(_m.TomarAcoes());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void View_e_LT_segurados_voltam_no_tempo_ate_soltar_qualquer_um_e_o_LT_nunca_chega(bool soltaViewPrimeiro)
    {
        Assert.Equal(0, _m.Filtrar(Select, 0.0));
        Assert.Equal(0, _m.Filtrar(Select | L2, 0.1));
        Assert.Equal([AcaoAtalho.ComecarRewind], _m.TomarAcoes());
        Assert.Equal(0, _m.Filtrar(Select | L2, 3.0));
        Assert.Empty(_m.TomarAcoes());

        var resto = soltaViewPrimeiro ? L2 : Select;
        Assert.Equal(0, _m.Filtrar(resto, 3.1));
        Assert.Equal([AcaoAtalho.TerminarRewind], _m.TomarAcoes());
        Assert.Equal(0, _m.Filtrar(resto, 3.5)); // o outro continua retido até ser solto (o LT inclusive)
        Assert.Equal(0, _m.Filtrar(0, 3.6) & (Select | L2));
        Assert.Empty(_m.TomarAcoes());
    }

    [Fact]
    public void View_e_LT_na_mesma_amostra_contam_como_View_primeiro()
    {
        Assert.Equal(0, _m.Filtrar(Select | L2, 0.0));
        Assert.Equal([AcaoAtalho.ComecarRewind], _m.TomarAcoes());
    }

    [Fact]
    public void LT_antes_do_View_vai_para_o_jogo_sem_rewind()
    {
        Assert.Equal(L2, _m.Filtrar(L2, 0.0));
        Assert.Equal(L2, _m.Filtrar(L2 | Select, 0.1)); // o View segurado depois não forma combo
        Assert.Equal(L2, _m.Filtrar(L2 | Select, 0.5));
        Assert.Empty(_m.TomarAcoes());
        Assert.Equal(L2 | Select, _m.Filtrar(L2, 0.6)); // View solto sem combo: o toque de Select
    }

    [Fact]
    public void View_e_RT_seguidos_de_View_e_LT_sem_soltar_o_View()
    {
        _m.Filtrar(Select, 0.0);
        _m.Filtrar(Select | R2, 0.1);
        _m.Filtrar(Select, 0.5);
        _m.Filtrar(Select | L2, 0.6);
        _m.Filtrar(Select, 0.9);

        Assert.Equal(
            [AcaoAtalho.AlternarAceleracao, AcaoAtalho.ComecarRewind, AcaoAtalho.TerminarRewind],
            _m.TomarAcoes()); // soltar o RT não desliga o acelerar (T-126)
        Assert.Equal(0, _m.Filtrar(0, 1.0)); // formou combo: sem toque de Select
    }

    [Fact]
    public void Botao_fora_de_combo_com_o_View_segurado_chega_ao_jogo()
    {
        _m.Filtrar(Select, 0.0);

        Assert.Equal(BotaoA, _m.Filtrar(Select | BotaoA, 0.1));
        Assert.Empty(_m.TomarAcoes());
    }

    [Fact]
    public void Start_sozinho_chega_no_aperto_sem_atraso()
    {
        Assert.Equal(Start, _m.Filtrar(Start, 0.0));
        Assert.Equal(0, _m.Filtrar(0, 0.05));
        Assert.Empty(_m.TomarAcoes());
    }

    [Fact]
    public void Guide_nao_abre_o_painel_nem_chega_ao_jogo()
    {
        // O Guide não tem bit no RetroPad: a fonte da SDL o deixa de fora, e a máquina nem o vê.
        var guide = MapaRetroPad.Mascara([BotaoControle.Guia], 0, 0);
        var guideEMenu = MapaRetroPad.Mascara([BotaoControle.Guia, BotaoControle.Iniciar], 0, 0);

        Assert.Equal(0, guide);
        Assert.Null(MapaRetroPad.Botao(BotaoControle.Guia));
        Assert.Equal(0, _m.Filtrar(guide, 0.0));
        Assert.Equal(Start, _m.Filtrar(guideEMenu, 0.1)); // Guide + Menu não é atalho: o Start vai para o jogo
        Assert.Equal(0, _m.Filtrar(guide, 1.0));
        Assert.Empty(_m.TomarAcoes());
    }

    [Fact]
    public void F1_abre_o_painel_no_aperto()
    {
        Assert.True(_m.Tecla(F1, true, 0.0));

        Assert.Equal([AcaoAtalho.AbrirPainel], _m.TomarAcoes());
        Assert.True(_m.Tecla(F1, false, 0.1));
        Assert.Empty(_m.TomarAcoes());
    }

    [Fact]
    public void Tecla_de_rewind_toque_de_200_ms_abre_o_painel_e_400_ms_volta_no_tempo()
    {
        _m.Tecla(Backspace, true, 0.0);
        _m.Passar(0.1);
        Assert.Empty(_m.TomarAcoes());
        _m.Passar(0.15);
        _m.Tecla(Backspace, false, 0.2);
        Assert.Equal([AcaoAtalho.ComecarRewind, AcaoAtalho.TerminarRewind, AcaoAtalho.AbrirPainel], _m.TomarAcoes());

        _m.Tecla(Backspace, true, 1.0);
        _m.Passar(1.2);
        _m.Passar(1.3);
        _m.Tecla(Backspace, false, 1.4);
        Assert.Equal([AcaoAtalho.ComecarRewind, AcaoAtalho.TerminarRewind], _m.TomarAcoes());
    }

    [Fact]
    public void Sem_toqueAbrePainel_o_toque_curto_nao_abre_o_painel()
    {
        var m = Criar(RegrasControles.Padrao with { ToqueAbrePainel = false });

        m.Tecla(Backspace, true, 0.0);
        m.Tecla(Backspace, false, 0.1);

        Assert.Empty(m.TomarAcoes());
    }

    [Fact]
    public void Tab_liga_o_acelerar_no_aperto_e_desliga_no_proximo_aperto()
    {
        _m.Tecla(Tab, true, 0.0);
        Assert.Equal([AcaoAtalho.AlternarAceleracao], _m.TomarAcoes()); // no aperto, sem esperar os 150 ms
        _m.Tecla(Tab, true, 0.3); // repetição do teclado: não alterna de novo
        _m.Passar(0.5);
        _m.Tecla(Tab, false, 2.0);
        Assert.Empty(_m.TomarAcoes()); // soltar não desliga

        _m.Tecla(Tab, true, 5.0);
        Assert.Equal([AcaoAtalho.AlternarAceleracao], _m.TomarAcoes());
        _m.Tecla(Tab, false, 5.1);
        Assert.Empty(_m.TomarAcoes());
    }

    [Fact]
    public void Toque_curto_no_Tab_alterna_o_acelerar_e_nao_abre_o_painel()
    {
        _m.Tecla(Tab, true, 0.0);
        _m.Tecla(Tab, false, 0.1); // toque de 100 ms, com toqueAbrePainel ligado

        Assert.Equal([AcaoAtalho.AlternarAceleracao], _m.TomarAcoes());
    }

    [Fact]
    public void View_e_RT_ligam_e_o_segundo_View_e_RT_desliga_sem_o_RT_chegar_ao_jogo()
    {
        var chegou = new List<ushort>
        {
            _m.Filtrar(Select, 0.0),
            _m.Filtrar(Select | R2, 0.1),
        };
        Assert.Equal([AcaoAtalho.AlternarAceleracao], _m.TomarAcoes());
        chegou.Add(_m.Filtrar(Select | R2, 0.5));
        chegou.Add(_m.Filtrar(0, 0.6));
        Assert.Empty(_m.TomarAcoes()); // soltou tudo: continua ligado

        chegou.Add(_m.Filtrar(Select, 3.0));
        chegou.Add(_m.Filtrar(Select | R2, 3.1));
        Assert.Equal([AcaoAtalho.AlternarAceleracao], _m.TomarAcoes());
        chegou.Add(_m.Filtrar(0, 3.2));
        Assert.Empty(_m.TomarAcoes());
        Assert.All(chegou, m => Assert.Equal(0, m & (Select | R2)));
    }

    [Fact]
    public void RT_segurado_com_o_View_alterna_uma_vez_so()
    {
        _m.Filtrar(Select, 0.0);
        _m.Filtrar(Select | R2, 0.1);
        for (var t = 0.2; t < 3.0; t += 0.1)
        {
            _m.Filtrar(Select | R2, t);
            _m.Passar(t);
        }

        Assert.Equal([AcaoAtalho.AlternarAceleracao], _m.TomarAcoes());
    }

    [Fact]
    public void Painel_aberto_com_o_RT_segurado_nao_alterna_de_novo_no_soltar()
    {
        _m.Filtrar(Select, 0.0);
        _m.Filtrar(Select | R2, 0.1);
        _m.TomarAcoes().ToList();

        _m.PainelAbriu(); // o laço já desligou o acelerar
        _m.Filtrar(0, 0.5);

        Assert.Empty(_m.TomarAcoes());
    }

    [Fact]
    public void Teclas_e_paddles_nunca_chegam_ao_nucleo()
    {
        var m = Criar(RegrasControles.Padrao with { Acelerar = [[EntradaPonte.DePaddle(Paddle.M2)]] });

        Assert.True(m.Tecla(Backspace, true, 0.0));
        Assert.True(m.Traseiro(Paddle.M2, true, 0.0));
        Assert.False(m.Tecla(Tab, true, 0.0)); // o Tab saiu dos atalhos: o laço o trata como tecla comum (nunca vai ao RetroPad)
        Assert.Equal(0, m.Filtrar(0, 0.2));
        Assert.Equal([AcaoAtalho.AlternarAceleracao, AcaoAtalho.ComecarRewind], m.TomarAcoes()); // M2 liga no aperto (T-126)
    }

    [Fact]
    public void Paddle_segue_as_regras_da_tecla_e_sem_paddle_nos_controles_nao_cai_no_Tab()
    {
        var m = Criar(RegrasControles.Padrao with { Rewind = [[EntradaPonte.DePaddle(Paddle.M1)]] });

        m.Traseiro(Paddle.M1, true, 0.0);
        m.Traseiro(Paddle.M1, false, 0.1);
        Assert.Equal([AcaoAtalho.AbrirPainel], m.TomarAcoes());
        Assert.False(_m.Traseiro(Paddle.M1, true, 0.0)); // padrão sem paddle: M1 não faz nada
        Assert.Empty(_m.TomarAcoes());
    }

    [Fact]
    public void Painel_aberto_consome_o_que_esta_segurado()
    {
        _m.Tecla(Backspace, true, 0.0);
        _m.Filtrar(Select, 0.0);
        _m.Passar(0.2);
        _m.TomarAcoes().ToList();

        _m.PainelAbriu(); // o laço já encerrou o rewind
        _m.Tecla(Backspace, false, 0.22);

        Assert.Empty(_m.TomarAcoes()); // nem TerminarRewind, nem o toque curto
        Assert.Equal(0, _m.Filtrar(0, 0.3)); // nem o toque de Select do View segurado
    }

    [Fact]
    public void Latch_da_volta_do_painel_vem_antes_dos_atalhos()
    {
        var fonte = new FonteFixa { Mascara = Select | Start };
        var entrada = new EntradaComLatch([fonte]) { Atalhos = _m };
        entrada.Atualizar();
        Assert.Equal([AcaoAtalho.AbrirPainel], _m.TomarAcoes());
        _m.PainelAbriu();

        entrada.Armar(); // retomar com o View e o Menu ainda apertados
        entrada.Atualizar();
        Assert.Equal(0, entrada.Botoes(0));
        fonte.Mascara = Select;
        entrada.Atualizar();
        fonte.Mascara = 0;
        entrada.Atualizar();

        Assert.Equal(0, entrada.Botoes(0)); // nada vazou, nem o toque de Select
        Assert.Empty(_m.TomarAcoes());
        fonte.Mascara = Start;
        entrada.Atualizar();
        Assert.Equal(Start, entrada.Botoes(0)); // Menu novo chega
    }

    [Fact]
    public void View_e_RB_salvam_uma_vez_por_aperto_e_o_RB_nunca_chega()
    {
        var chegou = new List<ushort> { _m.Filtrar(Select, 0.0), _m.Filtrar(Select | Rb, 0.1) };
        Assert.Equal([AcaoAtalho.SalvarRapido], _m.TomarAcoes());
        chegou.Add(_m.Filtrar(Select | Rb, 0.5)); // segurado: não salva de novo
        Assert.Empty(_m.TomarAcoes());
        chegou.Add(_m.Filtrar(Select, 0.6));
        chegou.Add(_m.Filtrar(Select | Rb, 0.7)); // novo aperto com o View ainda segurado
        Assert.Equal([AcaoAtalho.SalvarRapido], _m.TomarAcoes());
        chegou.Add(_m.Filtrar(0, 0.8)); // formou combo: sem toque de Select

        Assert.All(chegou, m => Assert.Equal(0, m & (Select | Rb)));
    }

    [Fact]
    public void Funcoes_novas_do_padrao_pelo_controle()
    {
        _m.Filtrar(Select, 0.0);
        _m.Filtrar(Select | Lb, 0.1);
        _m.Filtrar(Select, 0.2);
        _m.Filtrar(Select | (1 << (int)Retro.Esquerda), 0.3);
        _m.Filtrar(Select, 0.4);
        _m.Filtrar(Select | (1 << (int)Retro.Direita), 0.5);
        _m.Filtrar(0, 0.6);

        Assert.Equal([AcaoAtalho.CarregarRapido, AcaoAtalho.SlotAnterior, AcaoAtalho.SlotProximo], _m.TomarAcoes());
    }

    [Fact]
    public void F2_segurado_com_repeticao_salva_uma_vez_e_nao_abre_o_painel()
    {
        Assert.True(_m.Tecla(F2, true, 0.0));
        Assert.True(_m.Tecla(F2, true, 0.3)); // repetição do teclado
        Assert.True(_m.Tecla(F2, true, 0.6));
        Assert.Equal([AcaoAtalho.SalvarRapido], _m.TomarAcoes());

        Assert.True(_m.Tecla(F2, false, 0.7));
        Assert.Empty(_m.TomarAcoes());
        foreach (var (tecla, acao) in new[] { (F4, AcaoAtalho.CarregarRapido), (F6, AcaoAtalho.SlotAnterior), (F7, AcaoAtalho.SlotProximo), (F8, AcaoAtalho.Captura) })
        {
            _m.Tecla(tecla, true, 1.0);
            _m.Tecla(tecla, false, 1.05); // toque curto: o aperto age no aperto e não vira painel
            Assert.Equal([acao], _m.TomarAcoes());
        }
    }

    [Fact]
    public void RB_antes_do_View_nao_salva_e_vai_para_o_jogo()
    {
        Assert.Equal(Rb, _m.Filtrar(Rb, 0.0));
        Assert.Equal(Rb, _m.Filtrar(Rb | Select, 0.1));
        Assert.Empty(_m.TomarAcoes());
        Assert.Equal(0, _m.Filtrar(Select, 0.2));
        Assert.Equal(Select, _m.Filtrar(0, 0.3)); // o View solto sem combo: o toque de Select
    }

    [Fact]
    public void Com_dois_modificadores_segurados_vale_a_ordem_do_catalogo()
    {
        var c = RegrasControles.Padrao
            .Com(FuncaoControle.Painel, [[B(BotaoPad.Back), B(BotaoPad.A)]])
            .Com(FuncaoControle.SalvarRapido, [[B(BotaoPad.Y), B(BotaoPad.A)]]);
        var m = Criar(c);
        var y = MaquinaAtalhos.Bit(BotaoPad.Y);
        var a = MaquinaAtalhos.Bit(BotaoPad.A);

        m.Filtrar(y, 0.0); // o Y foi segurado antes, mas o painel vem antes no catálogo
        m.Filtrar((ushort)(y | Select), 0.1);
        Assert.Equal(0, m.Filtrar((ushort)(y | Select | a), 0.2));

        Assert.Equal([AcaoAtalho.AbrirPainel], m.TomarAcoes());
    }

    [Fact]
    public void LB_e_RT_salvam_nenhum_chega_e_o_LB_solto_sem_RT_vira_toque_de_100_ms()
    {
        var m = Criar(RegrasControles.Padrao.Com(FuncaoControle.SalvarRapido, [[B(BotaoPad.LeftShoulder), B(BotaoPad.RightTrigger)]]));

        var chegou = new List<ushort> { m.Filtrar(Lb, 0.0), m.Filtrar(Lb | R2, 0.1), m.Filtrar(Lb, 0.2), m.Filtrar(0, 0.3) };
        Assert.Equal([AcaoAtalho.SalvarRapido], m.TomarAcoes());
        Assert.All(chegou, b => Assert.Equal(0, b & (Lb | R2)));

        Assert.Equal(0, m.Filtrar(Lb, 1.0));  // retido como modificador
        Assert.Equal(Lb, m.Filtrar(0, 1.2));  // solto sem RT: o toque chega agora
        Assert.Equal(Lb, m.Filtrar(0, 1.29));
        Assert.Equal(0, m.Filtrar(0, 1.31));
        Assert.Empty(m.TomarAcoes());
    }

    [Fact]
    public void R3_sozinho_na_captura_captura_no_aperto_e_nunca_chega()
    {
        var m = Criar(RegrasControles.Padrao.Com(FuncaoControle.Captura, [[B(BotaoPad.RightStick)]]));

        Assert.Equal(R3, m.Reservados);
        Assert.Equal(0, m.Filtrar(R3, 0.0));
        Assert.Equal([AcaoAtalho.Captura], m.TomarAcoes());
        Assert.Equal(0, m.Filtrar(R3, 0.5));
        Assert.Equal(0, m.Filtrar(0, 0.6));
        Assert.Empty(m.TomarAcoes()); // segurado e solto: nem outra captura, nem o painel
        Assert.Equal(BotaoA, m.Filtrar(BotaoA, 0.7));
    }

    [Fact]
    public void View_e_R3_em_outra_funcao_tem_a_vez_sobre_o_R3_sozinho()
    {
        var m = Criar(RegrasControles.Padrao
            .Com(FuncaoControle.Captura, [[B(BotaoPad.RightStick)]])
            .Com(FuncaoControle.Reiniciar, [[B(BotaoPad.Back), B(BotaoPad.RightStick)]]));

        m.Filtrar(Select, 0.0);
        Assert.Equal(0, m.Filtrar(Select | R3, 0.1));
        Assert.Equal([AcaoAtalho.Reiniciar], m.TomarAcoes());
        m.Filtrar(Select, 0.2); // soltou o R3 do combo: a captura não age
        Assert.Equal(0, m.Filtrar(0, 0.3));
        Assert.Empty(m.TomarAcoes());

        m.Filtrar(R3, 1.0);
        m.Filtrar(0, 1.1);
        Assert.Equal([AcaoAtalho.Captura], m.TomarAcoes());
    }

    [Fact]
    public void Shift_e_F2_salvam_sem_disparar_o_F2_sozinho_e_o_Shift_sozinho_nao_faz_nada()
    {
        var m = Criar(RegrasControles.Padrao
            .Com(FuncaoControle.SalvarRapido, [[T("Left Shift"), T("F2")]])
            .Com(FuncaoControle.Captura, [[T("F2")]]));

        Assert.True(m.Tecla(Shift, true, 0.0));
        Assert.True(m.Tecla(F2, true, 0.1));
        Assert.True(m.Tecla(F2, true, 0.2)); // repetição
        Assert.Equal([AcaoAtalho.SalvarRapido], m.TomarAcoes());
        m.Tecla(F2, false, 0.3);
        m.Tecla(Shift, false, 0.4);
        Assert.Empty(m.TomarAcoes());

        m.Tecla(Shift, true, 1.0);
        m.Tecla(Shift, false, 1.1);
        Assert.Empty(m.TomarAcoes());
        m.Tecla(F2, true, 2.0);
        m.Tecla(F2, false, 2.1);
        Assert.Equal([AcaoAtalho.Captura], m.TomarAcoes());
    }

    [Fact]
    public void Combo_de_teclas_de_segurar_volta_no_tempo_ate_soltar_qualquer_uma()
    {
        var m = Criar(RegrasControles.Padrao.Com(FuncaoControle.Rewind, [[T("Left Ctrl"), T("Tab")]]).Com(FuncaoControle.Acelerar, []));

        m.Tecla(Ctrl, true, 0.0);
        m.Tecla(Tab, true, 0.1);
        Assert.Equal([AcaoAtalho.ComecarRewind], m.TomarAcoes());
        m.Tecla(Ctrl, false, 0.5);
        Assert.Equal([AcaoAtalho.TerminarRewind], m.TomarAcoes());
        m.Tecla(Tab, false, 0.6);
        Assert.Empty(m.TomarAcoes());
    }

    [Fact]
    public void Combo_de_teclas_do_acelerar_alterna_a_cada_aperto_da_segunda()
    {
        var m = Criar(RegrasControles.Padrao.Com(FuncaoControle.Acelerar, [[T("Left Ctrl"), T("Tab")]]));

        m.Tecla(Ctrl, true, 0.0);
        m.Tecla(Tab, true, 0.1);
        Assert.Equal([AcaoAtalho.AlternarAceleracao], m.TomarAcoes());
        m.Tecla(Tab, false, 0.3);
        m.Tecla(Tab, true, 0.6); // o Ctrl segue segurado: 2º aperto desliga
        Assert.Equal([AcaoAtalho.AlternarAceleracao], m.TomarAcoes());
        m.Tecla(Ctrl, false, 0.8);
        m.Tecla(Tab, false, 0.9);
        Assert.Empty(m.TomarAcoes());
    }

    [Fact]
    public void Atalhos_que_a_maquina_nao_entende_ficam_de_fora()
    {
        var m = new MaquinaAtalhos(RegrasControles.Padrao with { Painel = [.. RegrasControles.Padrao.Painel, [EntradaPonte.DeTecla("Nada")]] }, Tecla);

        Assert.Single(m.Ignorados);
    }

    [Theory]
    [InlineData(false, 16383, false)]
    [InlineData(false, 16384, true)]  // aperta a partir de 50% do curso
    [InlineData(true, 12000, true)]   // segurado: continua acima de 30%
    [InlineData(true, 9829, false)]   // solta abaixo de 30%
    [InlineData(false, 12000, false)]
    public void Gatilho_conta_como_botao_com_histerese(bool antes, short eixo, bool depois) =>
        Assert.Equal(depois, MapaRetroPad.Gatilho(antes, eixo));

    private static MaquinaAtalhos Criar(Controles c) => new(c, Tecla);

    private static int? Tecla(string nome) => nome switch
    {
        "F1" => F1,
        "Backspace" => Backspace,
        "Tab" => Tab,
        "F2" => F2,
        "F4" => F4,
        "F6" => F6,
        "F7" => F7,
        "F8" => F8,
        "Left Shift" => Shift,
        "Left Ctrl" => Ctrl,
        _ => null,
    };

    private static EntradaPonte B(BotaoPad b) => EntradaPonte.DeBotao(b, b.ToString());

    private static EntradaPonte T(string nome) => EntradaPonte.DeTecla(nome);

    private sealed class FonteFixa : IEntradaRetroPad
    {
        public ushort Mascara { get; set; }

        public void Atualizar()
        {
        }

        public ushort Botoes(uint porta) => Mascara;

        public short Analogico(uint porta, uint indice, uint id) => 0;
    }
}

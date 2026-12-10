// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Saves;

namespace Arkyn.Runner.Hud;

/// <summary>
/// Conferência da T-201 (<c>--vitrine-movimento</c>, só para teste; especificação da cola-hud v1.2 §7): o HUD roda num
/// relógio parado que a vitrine avança de momento em momento, um por quadro, e cada momento vira uma foto no
/// <c>ARKYN_FOTO_HUD</c> (<c>hud-mov-*.png</c>): a entrada aos 0, 60, 120 e 180 ms, a saída aos 70 e 140 ms (do
/// "Salvo no slot 3" com a miniatura do quadro do jogo), uma falha com o pulso no pico (≈ 300 ms), a troca (a velha
/// cortando e a nova entrando 60 ms depois) e a entrada e a saída com animações reduzidas. Roda em ~4 s (--segundos 10).
/// </summary>
internal sealed class VitrineMovimento
{
    private readonly HudJogo _hud;
    private readonly AvisosHud _avisos;
    private readonly FonteEstadoNucleo _fonte;
    private readonly List<(double T, Action? Acao, string? Foto)> _roteiro = [];
    private double _agora;
    private int _passo = -1;
    private string? _miniatura;

    public VitrineMovimento(HudJogo hud, AvisosHud avisos, FonteEstadoNucleo fonte)
    {
        (_hud, _avisos, _fonte) = (hud, avisos, fonte);
        Log.Aviso("TESTE: vitrine do movimento das pílulas (--vitrine-movimento).");
        hud.RelogioDeTeste = () => _agora;
        Montar();
    }

    /// <summary>Um momento por quadro, logo antes do HUD: avança o relógio, faz a ação e pede a foto daquele quadro.</summary>
    public void Passo()
    {
        if (++_passo >= _roteiro.Count)
        {
            if (_passo == _roteiro.Count)
            {
                Log.Info("TESTE: vitrine do movimento concluída.");
            }
            return;
        }
        var (t, acao, foto) = _roteiro[_passo];
        _agora = t;
        acao?.Invoke();
        if (foto is not null)
        {
            _hud.FotoNoQuadro = "hud-mov-" + foto;
        }
    }

    private void Montar()
    {
        // A cola entra no 1º quadro (relógio em 0) e some antes dos 6 s: os momentos começam depois, sem ela. Os
        // primeiros 3 s (180 quadros, relógio parado) deixam o jogo sair da tela preta, para a miniatura ter o que mostrar.
        const double Salvar = 10, Falha = 20, Troca = 30, Reduzidas = 40;
        for (var i = 0; i < 180; i++)
        {
            Em(0, null);
        }
        Em(Salvar - 1, () => _miniatura = GravarMiniatura());
        Em(Salvar, () => _avisos.Mostrar("Salvo no slot 3", IconeAviso.Salvo, miniatura: _miniatura), "salvo-entrada-000");
        Fotos(Salvar, "salvo-entrada", 60, 120, 180);
        Em(Salvar + 1, null, "salvo-parada");
        var fim = Salvar + AvisosHud.DuracaoS;
        Em(fim, null, "salvo-saida-000");
        Fotos(fim, "salvo-saida", 70, 140);
        Em(fim + 1, null);

        Em(Falha, () => _avisos.Mostrar("Não deu para salvar no slot 3", IconeAviso.Falha), "falha-entrada-000");
        Fotos(Falha, "falha", 180, 240, 300, 400, 500);
        Em(Falha + AvisosHud.DuracaoFalhaS + 1, null); // sai sem foto

        Em(Troca, () => _avisos.Mostrar("Slot 3 carregado", IconeAviso.Carregado, miniatura: _miniatura));
        Em(Troca + 1, () => _avisos.Mostrar("Slot 4 · vazio", IconeAviso.Slot), "troca-000");
        Fotos(Troca + 1, "troca", 50, 100, 160, 240);
        Em(Troca + 1 + AvisosHud.DuracaoS + 1, null);

        Em(Reduzidas - 1, () => _hud.AnimacoesReduzidas = true);
        Em(Reduzidas, () => _avisos.Mostrar("Disco cheio: não deu para salvar", IconeAviso.Falha), "reduzidas-entrada-000");
        Fotos(Reduzidas, "reduzidas-entrada", 90, 180, 300);
        var fimReduzidas = Reduzidas + AvisosHud.DuracaoFalhaS;
        Em(fimReduzidas, null, "reduzidas-saida-000");
        Fotos(fimReduzidas, "reduzidas-saida", 70);
        Em(fimReduzidas + 1, () => _hud.AnimacoesReduzidas = false);
    }

    private void Em(double t, Action? acao, string? foto = null) => _roteiro.Add((t, acao, foto));

    private void Fotos(double inicio, string nome, params int[] ms)
    {
        foreach (var m in ms)
        {
            Em(inicio + (m / 1000.0), null, $"{nome}-{m:000}");
        }
    }

    /// <summary>O quadro do jogo agora, em PNG (como o do slot), para a miniatura da pílula.</summary>
    private string? GravarMiniatura()
    {
        var png = _fonte.CapturarPng()();
        if (png.Length == 0)
        {
            return null;
        }
        var arquivo = Path.Combine(Path.GetTempPath(), "Arkyn", $"vitrine-movimento-{Environment.ProcessId}.png");
        Directory.CreateDirectory(Path.GetDirectoryName(arquivo)!);
        File.WriteAllBytes(arquivo, png);
        return arquivo;
    }
}

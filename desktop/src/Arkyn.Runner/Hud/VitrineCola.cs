// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Diagnostico;

namespace Arkyn.Runner.Hud;

/// <summary>
/// Conferência visual da T-104 (<c>--vitrine-cola</c>, só para teste): a cola entra com os glifos do controle, troca
/// para o teclado com ela na tela e, por fim, uma captura (F8) e um save no slot atual com ela visível, cuja pílula de
/// aviso a esconde. Com <c>ARKYN_FOTO_HUD</c>, saem <c>hud-cola-controle.png</c>, <c>hud-cola-teclado.png</c> e a
/// foto da pílula; a captura e a miniatura do slot vêm do quadro do núcleo, sem a cola.
/// </summary>
internal sealed class VitrineCola(OrigemCola origem)
{
    public const double TecladoS = 1.6;
    public const double CapturaS = 3.2;

    private int _passo;

    /// <summary>Antes do 1º quadro: a cola entra com o controle, mesmo sem um conectado (o offscreen não tem).</summary>
    public void Comecar()
    {
        Log.Aviso("TESTE: vitrine da cola de atalhos (--vitrine-cola).");
        origem.Recebeu(OrigemEntrada.Controle);
    }

    /// <summary>A cada volta, com os segundos desde a entrada da cola; <paramref name="capturarESalvar"/> roda uma vez.</summary>
    public void Passo(double desdeEntrada, Action capturarESalvar)
    {
        if (_passo == 0 && desdeEntrada >= TecladoS)
        {
            origem.Recebeu(OrigemEntrada.Teclado); // como uma tecla apertada com a cola na tela
            _passo = 1;
        }
        else if (_passo == 1 && desdeEntrada >= CapturaS)
        {
            capturarESalvar();
            _passo = 2;
        }
    }
}

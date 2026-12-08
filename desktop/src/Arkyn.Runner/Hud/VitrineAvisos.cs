// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Saves;

namespace Arkyn.Runner.Hud;

/// <summary>
/// Conferência visual da T-102 (<c>--vitrine-avisos</c>, só para teste): mostra, uma depois da outra, todas as pílulas
/// de aviso por cima do jogo de verdade, inclusive as que nenhum roteiro alcança (disco cheio, outra versão, falha da
/// captura). Com <c>ARKYN_FOTO_HUD</c>, cada uma vira um PNG (<see cref="FotoHud"/>).
/// </summary>
internal static class VitrineAvisos
{
    /// <summary>Os textos de produção (§6.4), com o ícone de cada um.</summary>
    public static IReadOnlyList<Aviso> Todos { get; } =
    [
        new("Salvo no slot 3", IconeAviso.Salvo),
        new("Não deu para salvar no slot 3", IconeAviso.Falha),
        new("Disco cheio: não deu para salvar", IconeAviso.Falha),
        new("Slot 3 carregado", IconeAviso.Carregado),
        new("Slot 4 está vazio", IconeAviso.Alerta),
        new("Slot 3 é de outra versão do emulador", IconeAviso.Alerta),
        new("Slot 4 · vazio", IconeAviso.Slot),
        new($"Slot 3 · {SavesRapidos.Tempo(4320)}", IconeAviso.Slot),
        new($"Slot 4 · {SavesRapidos.Quando(new(2026, 12, 5, 22, 31, 0, TimeSpan.Zero), new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero), TimeZoneInfo.Utc)}", IconeAviso.Slot),
        new(Capturas.TextoSalva, IconeAviso.Captura),
        new(Capturas.TextoFalhou, IconeAviso.Falha),
        new("Jogo reiniciado", IconeAviso.Reiniciado),
        new(SavesRapidos.Indisponivel, IconeAviso.Alerta),
    ];

    /// <summary>
    /// Começa aos <paramref name="inicioS"/> (o jogo já desenhou) e troca a cada <paramref name="passoS"/>. (T-134) No
    /// fim, o "Slot 3 carregado · Segure … para desfazer" com os glifos do controle e depois com as teclas (a origem é
    /// trocada em <paramref name="origem"/>, como faria um botão ou uma tecla).
    /// </summary>
    public static Task Rodar(AvisosHud avisos, OrigemCola? origem = null, double inicioS = 2, double passoS = 1) => Task.Run(async () =>
    {
        Log.Aviso("TESTE: vitrine das pílulas de aviso (--vitrine-avisos).");
        await Task.Delay(TimeSpan.FromSeconds(inicioS)).ConfigureAwait(false);
        foreach (var a in Todos)
        {
            avisos.Mostrar(a.Texto, a.Icone);
            await Task.Delay(TimeSpan.FromSeconds(passoS)).ConfigureAwait(false);
        }
        if (origem is null)
        {
            return;
        }
        foreach (var o in new[] { OrigemEntrada.Controle, OrigemEntrada.Teclado })
        {
            origem.Recebeu(o);
            avisos.Mostrar("Slot 3 carregado", IconeAviso.Carregado, desfazer: true);
            await Task.Delay(TimeSpan.FromSeconds(passoS)).ConfigureAwait(false);
        }
        avisos.DispensarDesfazer();
    });
}

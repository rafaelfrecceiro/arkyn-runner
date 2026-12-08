// SPDX-License-Identifier: GPL-2.0-or-later
using System.Globalization;
using Arkyn.Runner.Diagnostico;
using Arkyn.Runner.Hud;

namespace Arkyn.Runner.Saves;

/// <summary>
/// Captura de tela da central (§6.4, §7.2 v7, T-096): o PNG do quadro do núcleo na resolução nativa (sem o HUD), em
/// <c>pastas.capturas</c>, criada na 1ª captura. O quadro é copiado na thread do laço e o PNG vai para o disco na thread
/// de saves (<see cref="GravadorSaves"/>), na ordem; a pílula sai quando o arquivo está gravado.
/// </summary>
/// <remarks>
/// Nome: <c>"&lt;nome&gt; AAAA-MM-DD HH-MM-SS.png"</c>, com os caracteres proibidos no Windows trocados por espaço, o nome
/// cortado em 80 e o sufixo <c>" (2)"</c>, <c>" (3)"</c>… se o arquivo já existe.
/// </remarks>
internal sealed class Capturas(string? pasta, string nomeJogo, GravadorSaves gravador, AvisosHud avisos, Func<DateTime>? agora = null)
{
    public const int TamanhoNome = 80;
    public const string TextoSalva = "Captura salva";
    public const string TextoFalhou = "Não deu para salvar a captura";

    private readonly Func<DateTime> _agora = agora ?? (() => DateTime.Now);

    /// <summary>Copia o quadro agora e grava em segundo plano. A tarefa termina com o caminho gravado, ou nulo; nunca falha.</summary>
    public Task<string?> Capturar(IFonteEstado fonte)
    {
        var quando = _agora();
        var png = fonte.CapturarPng();
        if (pasta is null)
        {
            avisos.Mostrar(TextoFalhou, IconeAviso.Falha);
            Log.Aviso("Captura sem pastas.capturas no pedido.");
            return Task.FromResult<string?>(null);
        }
        string? gravado = null;
        return gravador.Executar(() =>
        {
            var bytes = png();
            if (bytes.Length == 0)
            {
                throw new InvalidOperationException("o núcleo ainda não entregou um quadro");
            }
            Directory.CreateDirectory(pasta);
            var arquivo = Livre(pasta, NomeBase(nomeJogo, quando));
            var tmp = arquivo + ".tmp";
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, arquivo);
            gravado = arquivo;
        }).ContinueWith(t =>
        {
            if (t.IsFaulted)
            {
                Log.Erro($"Captura não gravada: {t.Exception!.InnerException?.Message}");
                avisos.Mostrar(TextoFalhou, IconeAviso.Falha);
                return null;
            }
            Log.Info($"Captura gravada: {gravado}.");
            avisos.Mostrar(TextoSalva, IconeAviso.Captura);
            return gravado;
        }, TaskScheduler.Default);
    }

    /// <summary><c>"&lt;nome&gt; AAAA-MM-DD HH-MM-SS"</c>, com o nome limpo (proibidos → espaço) e cortado em <see cref="TamanhoNome"/>.</summary>
    public static string NomeBase(string nome, DateTime quando)
    {
        var proibidos = Path.GetInvalidFileNameChars();
        var limpo = new string(nome.Select(c => Array.IndexOf(proibidos, c) >= 0 ? ' ' : c).ToArray()).Trim();
        if (limpo.Length > TamanhoNome)
        {
            limpo = limpo[..TamanhoNome].TrimEnd();
        }
        limpo = limpo.TrimEnd('.', ' '); // o Windows não aceita nome terminado em ponto
        if (limpo.Length == 0)
        {
            limpo = "Captura";
        }
        return limpo + " " + quando.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture);
    }

    /// <summary>O primeiro <c>&lt;base&gt;.png</c>, <c>&lt;base&gt; (2).png</c>… que ainda não existe na pasta.</summary>
    public static string Livre(string pasta, string nomeBase)
    {
        var arquivo = Path.Combine(pasta, nomeBase + ".png");
        for (var n = 2; File.Exists(arquivo); n++)
        {
            arquivo = Path.Combine(pasta, $"{nomeBase} ({n}).png");
        }
        return arquivo;
    }
}

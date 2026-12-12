// SPDX-License-Identifier: GPL-2.0-or-later
using Arkyn.Core.Catalogo;
using Arkyn.Runner.Diagnostico;

namespace Arkyn.Runner.Saves;

/// <summary>
/// (v21, §6.3 <c>nucleo.salvos</c>, T-176) Os saves que o próprio núcleo grava no diretório de save, fora do SAVE_RAM (no
/// Sega CD, a RAM de backup do CD em <c>&lt;rom&gt;.brm</c>). O núcleo recebe um diretório da sessão
/// (<c>tmp\sessao-&lt;n&gt;\saves\</c>); antes do <c>retro_load_game</c>, cada <c>&lt;pasta do jogo&gt;\&lt;nome&gt;</c> é
/// copiado para o nome que o núcleo procura (o <c>padrao</c> com o nome da ROM no lugar do <c>*</c>); depois do
/// <c>retro_unload_game</c> (no <see cref="Dispose"/>), o arquivo gravado volta ao nome estável, de forma atômica.
/// </summary>
/// <remarks>
/// O nome estável faz o save independer do nome do arquivo da ROM (que muda entre aparelhos), e é ele que entra no grupo
/// do SRAM no backup e no sync (§4.8). Só regrava se o conteúdo mudou (o sync não vê mudança à toa). Se a devolução falhar,
/// o diretório da sessão fica, com o arquivo, e o log diz onde.
/// </remarks>
internal sealed class SalvosSessao : IDisposable
{
    private readonly IReadOnlyList<SalvoNucleo> _salvos;
    private readonly string _pastaJogo;
    private string? _nomeRom;
    private bool _devolvido;

    private SalvosSessao(IReadOnlyList<SalvoNucleo> salvos, string pastaJogo, string pasta) =>
        (_salvos, _pastaJogo, Pasta) = (salvos, pastaJogo, pasta);

    /// <summary>O diretório de save da sessão, o que o núcleo recebe.</summary>
    public string Pasta { get; }

    /// <summary>Nulo quando o sistema não tem <c>nucleo.salvos</c> (o núcleo recebe a pasta do jogo, como sempre).</summary>
    public static SalvosSessao? Criar(IReadOnlyList<SalvoNucleo>? salvos, string pastaJogo, string? pastaSessao)
    {
        if (salvos is not { Count: > 0 } || pastaSessao is null)
        {
            return null;
        }
        if (Directory.Exists(pastaSessao))
        {
            Directory.Delete(pastaSessao, recursive: true); // sobra de uma sessão com o mesmo número: nunca é de outra
        }
        Directory.CreateDirectory(pastaSessao);
        return new SalvosSessao(salvos, pastaJogo, pastaSessao);
    }

    /// <summary>O nome que o núcleo procura para o <paramref name="salvo"/> (o nome da ROM no lugar do <c>*</c>).</summary>
    public static string NomeNoNucleo(SalvoNucleo salvo, string caminhoRom) =>
        salvo.Padrao.Replace("*", Path.GetFileNameWithoutExtension(caminhoRom), StringComparison.Ordinal);

    /// <summary>Antes do <c>retro_load_game</c>, com o caminho que o núcleo vai receber (o extraído, se veio num zip).</summary>
    public void AntesDoLoad(string caminhoRom)
    {
        _nomeRom = caminhoRom;
        foreach (var salvo in _salvos)
        {
            var estavel = Path.Combine(_pastaJogo, salvo.Nome);
            if (File.Exists(estavel))
            {
                var destino = Path.Combine(Pasta, NomeNoNucleo(salvo, caminhoRom));
                Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
                File.Copy(estavel, destino, overwrite: true);
                Log.Info($"Salvos do núcleo: {salvo.Nome} entregue ao núcleo como {Path.GetFileName(destino)}.");
            }
        }
    }

    /// <summary>
    /// (v12, T-194) A abertura saiu antes do <c>mostrar</c>: nada volta à pasta do jogo (o jogo nem começou); só a sessão
    /// do <c>tmp</c> é apagada.
    /// </summary>
    public void Abandonar()
    {
        if (_devolvido)
        {
            return;
        }
        _devolvido = true;
        Log.Info("Salvos do núcleo: a abertura não chegou ao mostrar; nada devolvido à pasta do jogo.");
        ApagarSessao();
    }

    /// <summary>Depois do <c>retro_unload_game</c>: devolve o que o núcleo gravou ao nome estável e apaga a sessão.</summary>
    public void Dispose()
    {
        if (_devolvido)
        {
            return;
        }
        _devolvido = true;
        var falhou = false;
        foreach (var salvo in _salvos)
        {
            try
            {
                Devolver(salvo);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                falhou = true;
                Log.Erro($"Salvos do núcleo: não deu para devolver {salvo.Nome} ({ex.Message}); o arquivo ficou em {Pasta}.");
            }
        }
        if (!falhou)
        {
            ApagarSessao();
        }
    }

    private void ApagarSessao()
    {
        try
        {
            Directory.Delete(Pasta, recursive: true);
            if (Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Pasta)) is { } sessao && !Directory.EnumerateFileSystemEntries(sessao).Any())
            {
                Directory.Delete(sessao); // tmp\sessao-<n>\, se ficou vazia
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Aviso($"Salvos do núcleo: a pasta da sessão ficou ({ex.Message}).");
        }
    }

    private void Devolver(SalvoNucleo salvo)
    {
        if (Gravado(salvo) is not { } gravado)
        {
            return;
        }
        var dados = File.ReadAllBytes(gravado);
        var estavel = Path.Combine(_pastaJogo, salvo.Nome);
        if (File.Exists(estavel) && File.ReadAllBytes(estavel).AsSpan().SequenceEqual(dados))
        {
            return;
        }
        Directory.CreateDirectory(_pastaJogo);
        var temporario = estavel + ".tmp";
        using (var fluxo = new FileStream(temporario, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fluxo.Write(dados);
            fluxo.Flush(flushToDisk: true);
        }
        File.Move(temporario, estavel, overwrite: true);
        Log.Info($"Salvos do núcleo: {Path.GetFileName(gravado)} guardado como {salvo.Nome} ({dados.Length:N0} bytes).");
    }

    /// <summary>O arquivo do núcleo: o nome que ele procura; senão, o mais novo que casa com o padrão.</summary>
    private string? Gravado(SalvoNucleo salvo)
    {
        if (_nomeRom is not null && Path.Combine(Pasta, NomeNoNucleo(salvo, _nomeRom)) is var exato && File.Exists(exato))
        {
            return exato;
        }
        if (salvo.Padrao.Contains('/'))
        {
            return null;
        }
        return Directory.EnumerateFiles(Pasta, salvo.Padrao).Select(c => new FileInfo(c))
            .OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName;
    }
}

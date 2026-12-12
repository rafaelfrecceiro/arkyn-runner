// SPDX-License-Identifier: GPL-2.0-or-later
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Arkyn.Core.Slots;
using Arkyn.Runner.Diagnostico;

namespace Arkyn.Runner.Conquistas;

internal readonly record struct RespostaConquistas(int Status, byte[] Corpo)
{
    public static readonly RespostaConquistas Permanente = new(-1, "Requisição recusada\0"u8.ToArray());
    public static readonly RespostaConquistas Temporaria = new(-2, "Rede indisponível\0"u8.ToArray());
}

internal sealed class TransporteConquistas(string usuario, string token, string arquivoCache, HttpClient? clienteTeste = null) : IDisposable
{
    private static readonly Uri Api = new("https://retroachievements.org/dorequest.php");

    private static readonly HttpClient Padrao = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All,
    })
    {
        Timeout = TimeSpan.FromSeconds(12),
        MaxResponseContentBufferSize = 16 * 1024 * 1024,
    };

    private static readonly string Versao = typeof(TransporteConquistas).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "1.0";
    private readonly HttpClient _http = clienteTeste ?? Padrao;
    private readonly CancellationTokenSource _cancelar = new();
    private readonly string _fila = Path.Combine(Path.GetDirectoryName(arquivoCache)!,
        "envios", Hash(usuario.ToUpperInvariant()));

    public string Usuario { get; } = usuario;
    public string Token { get; } = token;

    public async Task<RespostaConquistas> EnviarAsync(string? url, string? corpo, string? tipo)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            !uri.IsDefaultPort || uri.UserInfo.Length != 0 || uri.Host != Api.Host || uri.AbsolutePath != Api.AbsolutePath)
            return RespostaConquistas.Permanente;

        string? arquivo = null;
        if (corpo is not null && CamposDoEnvio(corpo) is { } campos)
        {
            var chave = string.Join('&', campos.Split('&').Where(c => c.StartsWith("a=", StringComparison.Ordinal)
                || c.StartsWith("m=", StringComparison.Ordinal)));
            arquivo = Path.Combine(_fila, Hash(chave) + ".form");
            try { GravacaoAtomica.Gravar(arquivo, Encoding.UTF8.GetBytes(campos)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Aviso("RetroAchievements: não foi possível guardar o envio pendente no disco.");
                arquivo = null;
            }
        }
        return await EnviarHttpAsync(uri, corpo, tipo, arquivo).ConfigureAwait(false);
    }

    public void Reenviar() => _ = Task.Run(async () =>
    {
        try
        {
            foreach (var arquivo in Directory.EnumerateFiles(_fila, "*.form"))
            {
                if (_cancelar.IsCancellationRequested) break;
                var corpo = await File.ReadAllTextAsync(arquivo, _cancelar.Token).ConfigureAwait(false);
                if (CamposDoEnvio(corpo) != corpo) continue;
                var resposta = await EnviarHttpAsync(Api, corpo + "&t=" + Uri.EscapeDataString(Token),
                    "application/x-www-form-urlencoded", arquivo).ConfigureAwait(false);
                if (resposta.Status < 0 || resposta.Status is 429 or >= 500) break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or ObjectDisposedException)
        {
            // A fila será relida na próxima sessão.
        }
    });

    private async Task<RespostaConquistas> EnviarHttpAsync(Uri uri, string? corpo, string? tipo, string? arquivo)
    {
        try
        {
            using var requisicao = new HttpRequestMessage(corpo is null ? HttpMethod.Get : HttpMethod.Post, uri);
            requisicao.Headers.UserAgent.ParseAdd($"Arkyn/{Versao} rcheevos/12.5.0");
            if (corpo is not null)
                requisicao.Content = new StringContent(corpo, Encoding.UTF8, tipo ?? "application/x-www-form-urlencoded");

            var ct = _cancelar.Token;
            using var resposta = await _http.SendAsync(requisicao, ct).ConfigureAwait(false);
            var bytes = await resposta.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            if (arquivo is not null && (int)resposta.StatusCode < 500 && (int)resposta.StatusCode != 429 && Resolvido(bytes))
            {
                try { File.Delete(arquivo); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }

            // Alguns parsers C também examinam o byte após a resposta.
            Array.Resize(ref bytes, bytes.Length + 1);
            return new((int)resposta.StatusCode, bytes);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or FormatException or ObjectDisposedException)
        {
            return RespostaConquistas.Temporaria;
        }
    }

    private static bool Resolvido(byte[] corpo)
    {
        try
        {
            using var json = JsonDocument.Parse(corpo);
            return json.RootElement.ValueKind == JsonValueKind.Object &&
                json.RootElement.TryGetProperty("Success", out var status) && status.ValueKind == JsonValueKind.True;
        }
        catch (JsonException) { return false; }
    }

    private static string? CamposDoEnvio(string corpo)
    {
        var campos = corpo.Split('&');
        if (!campos.Contains("r=awardachievement") || !campos.Contains("h=0")) return null;
        return string.Join('&', campos.Where(c => c.StartsWith("r=", StringComparison.Ordinal)
            || c.StartsWith("u=", StringComparison.Ordinal) || c.StartsWith("a=", StringComparison.Ordinal)
            || c.StartsWith("h=", StringComparison.Ordinal) || c.StartsWith("m=", StringComparison.Ordinal)
            || c.StartsWith("o=", StringComparison.Ordinal) || c.StartsWith("v=", StringComparison.Ordinal)));
    }

    private static string Hash(string texto) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(texto)));

    public void Dispose()
    {
        _cancelar.Cancel();
        _cancelar.Dispose();
    }
}
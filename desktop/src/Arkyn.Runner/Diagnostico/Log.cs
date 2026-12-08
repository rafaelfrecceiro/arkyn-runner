// SPDX-License-Identifier: GPL-2.0-or-later
using System.Globalization;
using Serilog;
using Serilog.Events;

namespace Arkyn.Runner.Diagnostico;

/// <summary>
/// Log do Runner (T-019, §4.1): Serilog em <c>%LOCALAPPDATA%\Arkyn\logs\runner-AAAAMMDD.log</c>, um arquivo por dia,
/// guardado por 7 dias, como o do Shell. Com <c>--log arquivo</c> (spikes e scripts de medição), grava só naquele
/// arquivo, do zero, e com o nível Debug (o log do núcleo inteiro).
/// Cada linha também vai para a saída padrão: os testes e os scripts leem dela, e no terminal o Runner se anexa ao
/// console do pai (<see cref="ConsoleDoPai"/>). O Runner nunca vê credenciais, então não há filtro.
/// </summary>
/// <remarks>
/// O texto entra como propriedade (<c>{Texto:l}</c>), nunca como modelo: chaves no texto do núcleo ou de um caminho
/// seriam lidas como propriedades do Serilog.
/// </remarks>
internal static class Log
{
    private const string Modelo = "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Texto:l}{NewLine}{Exception}";
    private static readonly Lock Trava = new();
    private static ILogger _serilog = Serilog.Core.Logger.None;
    private static Serilog.Core.Logger? _dono;

    /// <summary>Arquivo de hoje (no modo diário, o Serilog pode acrescentar <c>_001</c> se o arquivo estiver preso).</summary>
    public static string? Caminho { get; private set; }

    /// <summary><c>%LOCALAPPDATA%\Arkyn\logs</c> (ou <c>&lt;ARKYN_RAIZ_TESTE&gt;\Arkyn\logs</c>, como o Shell, T-058).</summary>
    public static string PastaPadrao =>
        Environment.GetEnvironmentVariable("ARKYN_RAIZ_TESTE")?.Trim() is { Length: > 0 } raiz && Path.IsPathFullyQualified(raiz)
            ? Path.Combine(raiz, "Arkyn", "logs")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Arkyn", "logs");

    /// <param name="arquivoFixo">Caminho de <c>--log</c>; nulo = arquivo diário na <see cref="PastaPadrao"/>.</param>
    public static void Abrir(string? arquivoFixo)
    {
        var config = new LoggerConfiguration();
        if (arquivoFixo is not null)
        {
            var caminho = Path.GetFullPath(arquivoFixo);
            Directory.CreateDirectory(Path.GetDirectoryName(caminho)!);
            File.Delete(caminho); // como antes do Serilog: cada execução começa o arquivo do zero
            config.MinimumLevel.Debug().WriteTo.File(caminho, outputTemplate: Modelo, formatProvider: CultureInfo.InvariantCulture);
            Caminho = caminho;
        }
        else
        {
            var pasta = PastaPadrao;
            Directory.CreateDirectory(pasta);
            config.MinimumLevel.Information().WriteTo.File(
                Path.Combine(pasta, "runner-.log"),
                outputTemplate: Modelo,
                formatProvider: CultureInfo.InvariantCulture,
                rollingInterval: RollingInterval.Day,
                retainedFileTimeLimit: TimeSpan.FromDays(7),
                retainedFileCountLimit: 31,
                fileSizeLimitBytes: 20 * 1024 * 1024,
                rollOnFileSizeLimit: true);
            Caminho = Path.Combine(pasta, $"runner-{DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.log");
        }
        var logger = config.CreateLogger();
        lock (Trava)
        {
            _dono?.Dispose();
            _dono = logger;
            _serilog = logger;
        }
    }

    public static void Info(string mensagem) => Escrever(LogEventLevel.Information, mensagem);

    public static void Aviso(string mensagem) => Escrever(LogEventLevel.Warning, mensagem);

    public static void Erro(string mensagem) => Escrever(LogEventLevel.Error, mensagem);

    /// <summary>Log do núcleo (<c>RETRO_ENVIRONMENT_GET_LOG_INTERFACE</c>), com o nível que ele mandou.</summary>
    public static void Nucleo(string nivel, string mensagem) =>
        Escrever(nivel switch
        {
            "DBG" => LogEventLevel.Debug,
            "AVI" => LogEventLevel.Warning,
            "ERR" => LogEventLevel.Error,
            _ => LogEventLevel.Information,
        }, "[núcleo] " + mensagem.TrimEnd('\r', '\n'));

    private static void Escrever(LogEventLevel nivel, string mensagem)
    {
        lock (Trava)
        {
            _serilog.Write(nivel, "{Texto:l}", mensagem);
            if (nivel >= LogEventLevel.Information)
            {
                Console.WriteLine($"{DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)} {Sigla(nivel)} {mensagem}");
            }
        }
    }

    private static string Sigla(LogEventLevel nivel) => nivel switch
    {
        LogEventLevel.Warning => "AVI",
        LogEventLevel.Error or LogEventLevel.Fatal => "ERR",
        _ => "INF",
    };

    public static void Fechar()
    {
        lock (Trava)
        {
            _dono?.Dispose();
            _dono = null;
            _serilog = Serilog.Core.Logger.None;
        }
    }
}

using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Videos;
using TercerTiempo.Application.Videos.Analysis;
using TercerTiempo.Domain.Videos;

namespace TercerTiempo.Infrastructure.Videos.AnalysisWorker;

// El trabajador de análisis (TercerTiempo.AnalysisWorker): corre en el equipo con la GPU, pide trabajo al servidor por
// HTTPS con su clave, baja el vídeo, lanza el analizador y devuelve el resultado. No usa la base ni nada más de esta capa.
public static class AnalysisWorkerRegistration
{
    public static IServiceCollection AddAnalysisWorker(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AnalysisWorkerOptions>()
            .Bind(configuration.GetSection(AnalysisWorkerOptions.SectionName))
            .Validate(o => ServerAddress(o.Server) is not null,
                "AnalysisWorker:Server tiene que ser la dirección de la app con https:// (http:// solo para 127.0.0.1, localhost o *.localhost).")
            .Validate(o => !string.IsNullOrWhiteSpace(o.Key), "Falta AnalysisWorker:Key, la clave de este trabajador (la crea New-AnalyzerKey.ps1).")
            .Validate(o => !string.IsNullOrWhiteSpace(o.Directory), "Falta AnalysisWorker:Directory, la carpeta del analizador (la de su pyproject.toml).")
            .Validate(o => !string.IsNullOrWhiteSpace(o.WorkDirectory), "Falta AnalysisWorker:WorkDirectory, la carpeta propia del trabajador.")
            .ValidateOnStart();

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<AnalysisWorkerTimings>();
        services.AddSingleton<IVideoAnalyzer, UvVideoAnalyzer>();
        services.AddSingleton<AnalyzerLocalCopies>();
        services.AddSingleton<AnalysisJobRunner>();

        // Un solo cliente para toda la vida del proceso (lo usan servicios de vida larga): las conexiones se renuevan cada
        // pocos minutos para que un cambio de DNS del servidor llegue sin reiniciar.
        services.AddHttpClient<IAnalyzerApi, AnalyzerApiClient>((sp, http) => Configure(http, sp.GetRequiredService<IOptions<AnalysisWorkerOptions>>().Value))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5), AutomaticDecompression = DecompressionMethods.None })
            .SetHandlerLifetime(Timeout.InfiniteTimeSpan);

        services.AddHostedService<AnalysisWorkerService>();
        // Al pararlo (Ctrl+C) hay tiempo para cortar el analizador y devolver el vídeo a la cola.
        services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(30));
        return services;
    }

    internal static void Configure(HttpClient http, AnalysisWorkerOptions options)
    {
        if (ServerAddress(options.Server) is { } server) http.BaseAddress = server;
        http.Timeout = Timeout.InfiniteTimeSpan;
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(AnalyzerProtocol.Scheme, options.Key.Trim());
        http.DefaultRequestHeaders.TryAddWithoutValidation(AnalyzerProtocol.InstanceHeader, AnalyzerInstance.Current);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("TercerTiempo-AnalysisWorker");
    }

    // La dirección de la app, con la barra final (las rutas se piden relativas, por si la app cuelga de una ruta). La clave
    // nunca viaja sin cifrar fuera del propio equipo: http:// solo vale para 127.0.0.1, localhost y *.localhost.
    internal static Uri? ServerAddress(string? server)
    {
        if (string.IsNullOrWhiteSpace(server) || !Uri.TryCreate(server.Trim(), UriKind.Absolute, out var uri)) return null;
        if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) || !string.IsNullOrEmpty(uri.UserInfo)) return null;

        var local = uri.IsLoopback
            || string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase);
        if (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && local)) return null;

        return new Uri(uri.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/");
    }
}

// «equipo:proceso», como lo espera el servidor en X-Analyzer-Instance: con él sabe de quién es cada análisis en marcha y,
// en el primer latido, que lo que tenía otro proceso de este equipo se quedó a medias.
internal static class AnalyzerInstance
{
    public static readonly string Current = $"{Machine(Environment.MachineName)}:{Environment.ProcessId}";

    private static string Machine(string name)
    {
        var clean = new string(name.Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_').ToArray());
        return clean.Length == 0 ? "equipo" : clean.Length > 48 ? clean[..48] : clean;
    }
}

// Los tiempos del trabajador (las pruebas los acortan).
internal sealed class AnalysisWorkerTimings
{
    // El mismo ritmo con el que la app cuenta a un trabajador como conectado.
    public TimeSpan Heartbeat { get; init; } = VideoAnalyzerHeartbeat.Interval;

    // Mientras analiza, cada cuánto pregunta si seguir, pausar o parar (y así renueva el alquiler).
    public TimeSpan Control { get; init; } = TimeSpan.FromSeconds(3);

    // Una línea del registro o un cambio de etapa salen enseguida, pero nunca dos avisos en menos de esto: el servidor
    // bloquea la dirección que pase de 60 llamadas por minuto a una misma ruta (y detrás puede estar también la web).
    public TimeSpan MinReportGap { get; init; } = TimeSpan.FromSeconds(2);

    // El avance y el estado en directo, como mucho cada tanto.
    public TimeSpan Progress { get; init; } = TimeSpan.FromSeconds(5);

    // Tiempo máximo de cada llamada (en la descarga, hasta las cabeceras: el cuerpo se corta si se queda parado).
    public TimeSpan Request { get; init; } = TimeSpan.FromMinutes(5);

    public TimeSpan DownloadStall { get; init; } = TimeSpan.FromMinutes(2);

    // Intentos de descarga del vídeo; cada uno sigue donde se quedó el anterior.
    public int DownloadAttempts { get; init; } = 5;

    // Tras un fallo pasajero hablando con el servidor (la red, un 5xx) se espera esto y se dobla en cada intento.
    public TimeSpan RetryFirst { get; init; } = TimeSpan.FromSeconds(5);

    public TimeSpan RetryMax { get; init; } = TimeSpan.FromMinutes(5);

    // Cuánto insiste en entregar un análisis terminado (el servidor puede estar reiniciándose o sin red un rato).
    public TimeSpan ResultPatience { get; init; } = TimeSpan.FromHours(1);

    // Cuánto insiste en avisar de un fallo o en devolver el vídeo a la cola al apagarse.
    public TimeSpan FailurePatience { get; init; } = TimeSpan.FromMinutes(10);

    public TimeSpan ReleasePatience { get; init; } = TimeSpan.FromSeconds(10);

    // Con la clave rechazada no se insiste cada pocos segundos.
    public TimeSpan KeyRejected { get; init; } = TimeSpan.FromMinutes(5);

    // Cada cuánto pregunta qué vídeos ha borrado el club, para borrar su copia.
    public TimeSpan CleanUp { get; init; } = TimeSpan.FromHours(1);

    public TimeSpan Backoff(int attempt) =>
        TimeSpan.FromMilliseconds(Math.Min(RetryMax.TotalMilliseconds, RetryFirst.TotalMilliseconds * Math.Pow(2, Math.Clamp(attempt, 0, 16))));
}

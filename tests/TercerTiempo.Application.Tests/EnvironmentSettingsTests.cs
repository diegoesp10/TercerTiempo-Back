using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Jobs;
using TercerTiempo.Application.Licensing;
using TercerTiempo.Infrastructure.Email;
using TercerTiempo.Infrastructure.FootballData;
using TercerTiempo.Infrastructure.Jobs;
using TercerTiempo.Infrastructure.OfficialSheets.Asturfutbol;

namespace TercerTiempo.Application.Tests;

// Cada entorno es appsettings.json con su appsettings.{Entorno}.json encima, como lo lee la API.
public class EnvironmentSettingsTests
{
    private static readonly string[] JobsThatReadTheWeb =
        [JobNames.FootballData, JobNames.MatchOfficials, JobNames.LeagueZones, JobNames.OfficialSheets, JobNames.WeeklySheets];

    [Theory]
    [InlineData("Development", false)]
    [InlineData("FakeDatos", false)]
    [InlineData("Pilot", true)]
    [InlineData("Production", true)]
    public void Only_publication_asks_the_administrator_for_the_authenticator_code(string environment, bool mfa) =>
        Assert.Equal(mfa, Load(environment).GetValue<bool>("Admin:RequireMfa"));

    // Probar el login en local no deja la cuenta 15 minutos fuera; en publicación, cinco fallos la bloquean.
    [Theory]
    [InlineData("Development", false)]
    [InlineData("FakeDatos", false)]
    [InlineData("Pilot", true)]
    [InlineData("Production", true)]
    public void Only_publication_locks_accounts_after_failed_logins(string environment, bool lockout) =>
        Assert.Equal(lockout, Load(environment).GetValue<bool>("Lockout:Enabled"));

    // Sea cual sea el entorno que esté en marcha, descarga los datos reales a la base compartida (de uno en uno, por el
    // bloqueo) y los demás los copian al arrancar.
    [Theory]
    [InlineData("Development")]
    [InlineData("FakeDatos")]
    [InlineData("Pilot")]
    [InlineData("Production")]
    public void Every_environment_downloads_the_real_data_on_its_own(string environment)
    {
        var configuration = Load(environment);
        var scheduler = Scheduler(configuration);

        Assert.True(configuration.GetValue<bool>("RealData:Ingest"));
        Assert.All(JobsThatReadTheWeb, job => Assert.True(scheduler.Get(job).Enabled && scheduler.Get(job).Interval is not null, job));
    }

    // El analizador de vídeo necesita GPU: solo va en los entornos del equipo de desarrollo, y la API y el servicio de
    // vídeo tienen que estar de acuerdo (la API deja pedirlo, el servicio lo encola). Fuera de Docker el servicio también
    // lo ejecuta (RunWorker); en Docker no (ver el test de compose.yaml).
    [Theory]
    [InlineData("Development", true)]
    [InlineData("FakeDatos", true)]
    [InlineData("Pilot", false)]
    [InlineData("Production", false)]
    public void The_video_analysis_only_runs_where_there_is_a_gpu(string environment, bool enabled)
    {
        var service = Load(environment, VideoService);

        Assert.Equal(enabled, Load(environment).GetValue<bool>("Analysis:Enabled"));
        Assert.Equal(enabled, service.GetValue<bool>("Analysis:Enabled"));
        Assert.Equal(enabled, service.GetValue<bool>("Analysis:RunWorker"));
        Assert.True(service.GetValue<int>("Analysis:MaxAttempts") >= 2);
        Assert.True(service.GetValue<int>("Analysis:InactivityMinutes") > 0);
        if (!enabled) return;

        var analyzer = Path.GetFullPath(Path.Combine(ProjectFolder(VideoService), service["Analysis:Directory"]!));
        Assert.True(File.Exists(Path.Combine(analyzer, "pyproject.toml")), analyzer);
        Assert.EndsWith("uv.exe", service["Analysis:UvPath"]);
    }

    // En Docker el servicio de vídeo encola (Analysis:Enabled sale de su appsettings.{Entorno}.json) pero no analiza: no
    // tiene GPU ni Python. Lo hace Start-Analyzer.ps1 desde Windows. Si compose apagara Enabled, la compresión dejaría de
    // encolar aunque el acta diga que el análisis empieza solo.
    [Fact]
    public void In_docker_the_video_service_queues_the_analysis_but_does_not_run_it()
    {
        var compose = File.ReadAllText(Path.Combine(Path.GetDirectoryName(ProjectFolder(VideoService))!, "..", "compose.yaml"));

        Assert.Contains("Analysis__RunWorker: \"false\"", compose);
        Assert.DoesNotContain("Analysis__Enabled", compose);
    }

    // Desarrollo y datos falsos no mandan correos: los dejan en una carpeta para probar los enlaces. El piloto y la
    // publicación, por SMTP; hasta tener proveedor no sale ninguno (nunca a la carpeta) y ninguna clave va en el repositorio.
    [Theory]
    [InlineData("Development", "folder")]
    [InlineData("FakeDatos", "folder")]
    [InlineData("Pilot", "smtp")]
    [InlineData("Production", "smtp")]
    public void Only_development_and_fake_data_keep_the_emails_in_a_folder(string environment, string provider)
    {
        var email = Load(environment).GetSection(EmailOptions.SectionName).Get<EmailOptions>()!;

        Assert.Equal(provider, email.Provider);
        Assert.True(string.IsNullOrEmpty(email.Smtp.UserName) && string.IsNullOrEmpty(email.Smtp.Password));
        if (provider == EmailOptions.FolderProvider) Assert.Null(email.Problem());
        else Assert.NotNull(email.Problem());
    }

    // En Docker las claves de Data Protection (firman los enlaces de la contraseña nueva) van a un volumen que solo monta
    // la API, no al de los vídeos, que también ve el analizador; y los enlaces de los correos llevan a la web pública.
    [Fact]
    public void In_docker_only_the_api_sees_its_keys_and_the_emails_link_to_the_public_web()
    {
        var compose = File.ReadAllText(Path.Combine(Path.GetDirectoryName(ProjectFolder(VideoService))!, "..", "compose.yaml"));

        Assert.Contains("DataProtection__KeysDirectory: /app/keys", compose);
        Assert.Equal(1, Regex.Count(compose, "- api-keys:/app/keys"));
        Assert.Contains("Email__WebUrl: \"${TT_PUBLIC_URL", compose);
    }

    [Fact]
    public void Fake_data_uses_its_own_database_and_the_shared_real_data()
    {
        var configuration = Load("FakeDatos");

        Assert.Contains("Database=tercertiempo_DatosFake;", configuration.GetConnectionString("Default"));
        Assert.Contains("Database=tercertiempo_DatosReales;", configuration.GetConnectionString("RealData"));
    }

    [Fact]
    public void The_pilot_trusts_the_tunnel_and_nginx_as_forwarding_proxies() =>
        Assert.Equal(2, Load("Pilot").GetValue<int>("ReverseProxy:ForwardLimit"));

    // El servicio de vídeo valida el JWT que firma la API: misma clave, emisor y audiencia en cada entorno (en Pilot y
    // Production las dos claves llegan por TT_JWT_KEY, así que aquí las dos están vacías).
    [Theory]
    [InlineData("Development")]
    [InlineData("FakeDatos")]
    [InlineData("Pilot")]
    [InlineData("Production")]
    public void The_video_service_validates_the_tokens_the_api_signs(string environment)
    {
        var api = Load(environment);
        var videos = Load(environment, VideoService);

        foreach (var key in new[] { "Jwt:Key", "Jwt:Issuer", "Jwt:Audience" })
            Assert.Equal(api[key], videos[key]);
        if (environment is "Development" or "FakeDatos")
            Assert.True(api["Jwt:Key"]?.Length >= 32);
    }

    // Los dos procesos leen la misma base, y la subida por trozos del frontal cuenta con los mismos límites en los dos.
    [Theory]
    [InlineData("Development")]
    [InlineData("FakeDatos")]
    [InlineData("Pilot")]
    [InlineData("Production")]
    public void The_video_service_shares_the_database_and_the_video_limits_of_the_api(string environment)
    {
        var api = Load(environment);
        var videos = Load(environment, VideoService);

        Assert.Equal(api.GetConnectionString("Default"), videos.GetConnectionString("Default"));
        Assert.Equal(api.GetConnectionString("RealData"), videos.GetConnectionString("RealData"));
        foreach (var key in new[] { "Videos:Directory", "Videos:ChunkSizeMb", "Videos:MaxSizeMb", "Videos:AllowedContentTypes:0", "Videos:AllowedContentTypes:1" })
            Assert.Equal(api[key], videos[key]);
        Assert.True(videos.GetValue<bool>("VideoProcessing:Enabled"));
        Assert.Equal(1080, videos.GetValue<int>("VideoProcessing:MaxHeight"));
    }

    private const string Api = "TercerTiempo.Api";
    private const string VideoService = "TercerTiempo.Videos";

    private static IConfiguration Load(string environment, string project = Api)
    {
        var folder = ProjectFolder(project);
        return new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(folder, "appsettings.json"))
            .AddJsonFile(Path.Combine(folder, $"appsettings.{environment}.json"))
            .Build();
    }

    private static string ProjectFolder(string project)
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var candidate = Path.Combine(folder.FullName, "src", project);
            if (File.Exists(Path.Combine(candidate, "appsettings.json"))) return candidate;
        }
        throw new DirectoryNotFoundException($"No se encuentra src/{project} subiendo desde la carpeta de los tests.");
    }

    private static JobScheduler Scheduler(IConfiguration configuration) => TestJobs.Scheduler(
        new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
        configuration.GetSection(FootballDataOptions.SectionName).Get<FootballDataOptions>()!,
        configuration.GetSection(OfficialSheetOptions.SectionName).Get<OfficialSheetOptions>()!,
        configuration.GetValue<bool>("RealData:Ingest"),
        configuration.GetSection(LicensingOptions.SectionName).Get<LicensingOptions>()!);
}

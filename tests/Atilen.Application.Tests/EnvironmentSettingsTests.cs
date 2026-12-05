using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Atilen.Application.Jobs;
using Atilen.Application.Licensing;
using Atilen.Application.Passes;
using Atilen.Infrastructure.Email;
using Atilen.Infrastructure.FootballData;
using Atilen.Infrastructure.Jobs;
using Atilen.Infrastructure.OfficialSheets.Asturfutbol;
using Atilen.Infrastructure.Videos;

namespace Atilen.Application.Tests;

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

    // El análisis lo hace el trabajador de análisis desde el equipo con la GPU, hablando solo con /media/analyzer. La API
    // (deja pedirlo) y el servicio de vídeo (lo encola y lo reparte) tienen que estar de acuerdo, y solo donde está
    // activado entra un trabajador con su clave. En local, la clave de pruebas va en el repositorio y su huella en el
    // servicio; publicado, la huella llega por .env y la clave se queda cifrada en el equipo del trabajador.
    [Theory]
    [InlineData("Development", true)]
    [InlineData("FakeDatos", true)]
    [InlineData("Pilot", false)]
    [InlineData("Production", false)]
    public void The_video_analysis_is_handed_out_only_where_a_worker_with_its_key_can_connect(string environment, bool enabled)
    {
        var service = Load(environment, VideoService);
        var worker = Load(environment, AnalysisWorker);
        var keys = service.GetSection("Analysis:Workers").GetChildren().Select(w => w["KeyHash"]).ToList();

        Assert.Equal(enabled, Load(environment).GetValue<bool>("Analysis:Enabled"));
        Assert.Equal(enabled, service.GetValue<bool>("Analysis:Enabled"));
        Assert.Null(service["Analysis:RunWorker"]);
        Assert.True(service.GetValue<int>("Analysis:MaxAttempts") >= 2);
        Assert.True(service.GetValue<int>("Analysis:LeaseMinutes") >= 2);
        Assert.True(worker.GetValue<int>("AnalysisWorker:InactivityMinutes") > 0);
        // Cada entorno guarda sus copias aparte: al limpiar, uno nunca borra las de otro.
        Assert.EndsWith(environment, worker["AnalysisWorker:WorkDirectory"]);
        if (!enabled)
        {
            Assert.Empty(keys);
            Assert.True(string.IsNullOrEmpty(worker["AnalysisWorker:Key"]) && string.IsNullOrEmpty(worker["AnalysisWorker:Server"]));
            return;
        }

        Assert.Contains(Sha256(worker["AnalysisWorker:Key"]!), keys);
        Assert.Equal("http://127.0.0.1:8180", worker["AnalysisWorker:Server"]);
        var analyzer = Path.GetFullPath(Path.Combine(ProjectFolder(AnalysisWorker), worker["AnalysisWorker:Directory"]!));
        Assert.True(File.Exists(Path.Combine(analyzer, "pyproject.toml")), analyzer);
        Assert.EndsWith("uv.exe", worker["AnalysisWorker:UvPath"]);
    }

    // En Docker el servicio de vídeo encola y reparte (Analysis:Enabled y las huellas salen de su appsettings.{Entorno}.json)
    // pero no analiza: no tiene GPU ni Python. Si compose apagara Enabled, la compresión dejaría de encolar aunque el acta
    // diga que el análisis empieza solo. Publicado (y en el piloto, que va encima), lo encienden las variables de .env.
    [Fact]
    public void In_docker_the_video_service_hands_out_the_analysis_but_never_runs_it()
    {
        var root = Path.Combine(Path.GetDirectoryName(ProjectFolder(VideoService))!, "..");
        var compose = File.ReadAllText(Path.Combine(root, "compose.yaml"));
        var production = File.ReadAllText(Path.Combine(root, "compose.production.yaml"));

        Assert.DoesNotContain("Analysis__RunWorker", compose);
        Assert.DoesNotContain("Analysis__Enabled", compose);
        Assert.Equal(3, production.Split("Analysis__Enabled: \"${TT_ANALYSIS_ENABLED:-false}\"").Length);
        Assert.Contains("Analysis__Workers__0__KeyHash: \"${TT_ANALYZER_KEY_HASH:-}\"", production);
    }

    // Todos los entornos mandan por el SMTP de Zoho, desde no-responder@ y con las respuestas al soporte; el buzón y su
    // contraseña nunca van en el repositorio. Desarrollo y datos falsos son pruebas: solo salen los correos a @atilen.com
    // (las cuentas inventadas nunca reciben nada) y, sin el buzón puesto, todos se quedan en la carpeta. El piloto y la
    // publicación mandan a todos; sin el buzón no sale ninguno (nunca a la carpeta).
    [Theory]
    [InlineData("Development", true)]
    [InlineData("FakeDatos", true)]
    [InlineData("Pilot", false)]
    [InlineData("Production", false)]
    public void Every_environment_sends_through_zoho_and_only_development_and_fake_data_are_tests(string environment, bool tests)
    {
        var email = Load(environment).GetSection(EmailOptions.SectionName).Get<EmailOptions>()!;
        // La dirección de la web la pone compose en Docker.
        if (string.IsNullOrEmpty(email.WebUrl)) email.WebUrl = "https://atilen.com";
        string[] onlyTo = tests ? ["@atilen.com"] : [];

        Assert.Equal(EmailOptions.SmtpProvider, email.Provider);
        Assert.Equal(("smtppro.zoho.eu", 465, MailKit.Security.SecureSocketOptions.SslOnConnect), (email.Smtp.Host, email.Smtp.Port, email.Smtp.Security));
        Assert.Equal(("no-responder@atilen.com", "soporte@atilen.com"), (email.Sender, email.ReplyTo));
        Assert.True(string.IsNullOrEmpty(email.Smtp.UserName) && string.IsNullOrEmpty(email.Smtp.Password));
        Assert.Equal(onlyTo, email.TestRecipients);

        if (tests)
        {
            Assert.Equal(("folder", null), (email.Mode, email.Problem()));
            Assert.Equal(EmailRoute.Folder, email.RouteFor("soporte@atilen.com").Route);
        }
        else
        {
            Assert.Equal("live", email.Mode);
            Assert.Contains("Email:Smtp:UserName", email.Problem());
        }

        email.Smtp.UserName = "buzon@atilen.com";
        Assert.Equal(tests ? "test" : "live", email.Mode);
        Assert.Null(email.Problem());
        Assert.Equal(EmailRoute.Server, email.RouteFor("soporte@atilen.com").Route);
        Assert.Equal(tests ? EmailRoute.Folder : EmailRoute.Server, email.RouteFor("pelayo@datosfake.test").Route);
    }

    // El buzón y su contraseña de aplicación llegan a la API de cualquier entorno desde su .env; nunca con valor en el
    // repositorio.
    [Fact]
    public void In_docker_every_environment_takes_the_mailbox_from_its_env_file()
    {
        var root = Path.Combine(Path.GetDirectoryName(ProjectFolder(VideoService))!, "..");
        var compose = File.ReadAllText(Path.Combine(root, "compose.yaml"));
        var production = File.ReadAllText(Path.Combine(root, "compose.production.yaml"));

        Assert.Contains("Email__Smtp__UserName: \"${TT_SMTP_USER:-}\"", compose);
        Assert.Contains("Email__Smtp__Password: \"${TT_SMTP_PASSWORD:-}\"", compose);
        Assert.DoesNotContain("Email__Smtp", production);

        // Direcciones de prueba propias, solo en desarrollo y datos falsos: el piloto y la publicación mandan a todos.
        foreach (var file in new[] { "compose.development.yaml", "compose.fakedatos.yaml" })
            Assert.Contains("Email__OnlyTo__1: \"${TT_EMAIL_TEST_TO:-}\"", File.ReadAllText(Path.Combine(root, file)));
        foreach (var file in new[] { "compose.yaml", "compose.production.yaml", "compose.pilot.yaml" })
            Assert.DoesNotContain("OnlyTo", File.ReadAllText(Path.Combine(root, file)));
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

        Assert.Contains("Database=atilen_DatosFake;", configuration.GetConnectionString("Default"));
        Assert.Contains("Database=atilen_DatosReales;", configuration.GetConnectionString("RealData"));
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

    // Los vídeos van siempre a R2. Desarrollo, datos falsos y el piloto comparten el bucket de pruebas, cada uno en su
    // carpeta (ninguno ve ni borra lo de otro); la publicación tiene su propio bucket, entero para ella. La clave nunca va en
    // el repositorio.
    [Theory]
    [InlineData("Development", "development/")]
    [InlineData("FakeDatos", "fakedatos/")]
    [InlineData("Pilot", "pilot/")]
    public void Each_environment_keeps_its_videos_in_its_own_folder_of_the_test_bucket(string environment, string prefix)
    {
        var storage = Load(environment, VideoService).GetSection(VideoStorageOptions.SectionName).Get<VideoStorageOptions>()!;

        Assert.Equal("atilen-videos-pruebas", storage.R2.Bucket);
        Assert.Equal(prefix, storage.R2.KeyPrefix());
        Assert.Matches("^[0-9a-f]{32}$", storage.R2.AccountId);
        Assert.Equal("", storage.R2.AccessKeyId + storage.R2.SecretAccessKey);
    }

    [Fact]
    public void Production_never_uses_the_test_bucket()
    {
        var storage = Load("Production", VideoService).GetSection(VideoStorageOptions.SectionName).Get<VideoStorageOptions>()!;

        Assert.Equal("atilen-videos", storage.R2.Bucket);
        Assert.Equal("", storage.R2.KeyPrefix());
        Assert.Equal("eu", storage.R2.Jurisdiction);
        Assert.Equal("", storage.R2.AccessKeyId + storage.R2.SecretAccessKey);
        // Solo le falta la clave del token de R2, que llega por .env.production.
        Assert.Contains("AccessKeyId", storage.Problem(16));
    }

    // Las licencias se cobran con Stripe solo en publicación; el resto de entornos usa la pasarela simulada. Publicado, la
    // API no arranca sin las claves de Stripe del modo real (llegan por .env.production) ni con la simulada.
    [Theory]
    [InlineData("Development", "mock")]
    [InlineData("FakeDatos", "mock")]
    [InlineData("Pilot", "mock")]
    [InlineData("Production", "stripe")]
    public void Only_production_charges_the_licenses_with_stripe(string environment, string provider)
    {
        var licensing = Load(environment).GetSection(LicensingOptions.SectionName).Get<LicensingOptions>()!;

        Assert.Equal(provider, licensing.Provider);
        Assert.Equal("", licensing.Stripe.SecretKey + licensing.Stripe.WebhookSecret);
        if (provider == LicensingOptions.MockProvider)
        {
            Assert.Null(licensing.Problem(production: false));
            return;
        }

        Assert.Contains("SecretKey", licensing.Problem(production: true));
        licensing.Stripe.SecretKey = "sk_live_123";
        licensing.Stripe.WebhookSecret = "whsec_123";
        Assert.Null(licensing.Problem(production: true));
    }

    // Hasta conectar Stripe Connect, en publicación no se venden pases con la pasarela simulada (ni ventas ni saldos de
    // mentira); en el resto de entornos, sí, para probarlo.
    [Theory]
    [InlineData("Development", true)]
    [InlineData("FakeDatos", true)]
    [InlineData("Pilot", true)]
    [InlineData("Production", false)]
    public void Only_production_turns_off_the_simulated_pass_payments(string environment, bool simulated) =>
        Assert.Equal(simulated, Load(environment).GetSection(PassOptions.SectionName).Get<PassOptions>()!.SimulatedPayments);

    private const string Api = "Atilen.Api";
    private const string VideoService = "Atilen.Videos";
    private const string AnalysisWorker = "Atilen.AnalysisWorker";

    private static string Sha256(string text) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));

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

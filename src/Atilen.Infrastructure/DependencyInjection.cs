using System.Net.Http.Headers;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Atilen.Application.Abstractions.Email;
using Atilen.Application.Abstractions.FootballData;
using Atilen.Application.Abstractions.Identity;
using Atilen.Application.Abstractions.Medical;
using Atilen.Application.Abstractions.OfficialSheets;
using Atilen.Application.Abstractions.Teams;
using Atilen.Domain.Common.Errors;
using Atilen.Application.Abstractions.Videos;
using Atilen.Domain.Clubs;
using Atilen.Domain.Coaches;
using Atilen.Domain.Common;
using Atilen.Domain.Competitions;
using Atilen.Domain.Matches;
using Atilen.Domain.OfficialSheets;
using Atilen.Domain.Performances;
using Atilen.Domain.Players;
using Atilen.Domain.Squads;
using Atilen.Domain.Standings;
using Atilen.Domain.Teams;
using Atilen.Domain.Videos;
using Atilen.Application.Auth;
using Atilen.Application.Licensing;
using Atilen.Domain.Licensing;
using Atilen.Infrastructure.Licensing;
using Atilen.Infrastructure.FootballData;
using Atilen.Infrastructure.FootballData.Fake;
using Atilen.Infrastructure.FootballData.FutbolAsturiano;
using Atilen.Infrastructure.FootballData.JsonFiles;
using Atilen.Infrastructure.Email;
using Atilen.Infrastructure.Identity;
using Atilen.Infrastructure.Jobs;
using Atilen.Infrastructure.Medical;
using Atilen.Application.Jobs;
using Atilen.Infrastructure.OfficialSheets.Asturfutbol;
using Atilen.Infrastructure.Security;
using Atilen.Infrastructure.Teams;
using Atilen.Infrastructure.Persistence;
using Atilen.Infrastructure.Persistence.Stores;
using Atilen.Infrastructure.RealData;
using Atilen.Infrastructure.Videos;

namespace Atilen.Infrastructure;

public static class DependencyInjection
{
    // La API: todo, con los trabajos en segundo plano (descargas, copias, renovaciones, avisos...).
    // Solo en el servicio de vídeo: sin la cuenta, el bucket y la clave de R2 no arranca (mejor eso que descubrirlo al subir
    // el primer vídeo).
    public static IServiceCollection AddVideoStorageCheck(this IServiceCollection services)
    {
        services.AddOptions<VideoStorageOptions>().ValidateOnStart();
        return services;
    }

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddInfrastructureCore(configuration);
        AddBackgroundWork(services);

        // Solo en la API, la única que cobra licencias: con la pasarela mal configurada no arranca (mejor eso que descubrirlo
        // con el primer pago o con los avisos de Stripe rechazados), y en Production solo con Stripe en modo real.
        services.AddSingleton<IValidateOptions<LicensingOptions>, LicensingOptionsValidator>();
        services.AddOptions<LicensingOptions>().ValidateOnStart();

        return services;
    }

    // Lo que necesita cualquier proceso de la solución (la API y el servicio de vídeo): base de datos, identidad,
    // proveedores, almacenamiento y los servicios que usan los handlers; sin los trabajos en segundo plano, que
    // solo lanza la API (el servicio de vídeo tiene el suyo).
    public static IServiceCollection AddInfrastructureCore(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(TimeProvider.System);

        AddPersistence(services, configuration);
        AddIdentity(services, configuration);
        AddEmail(services, configuration);
        AddFootballData(services, configuration);
        AddOfficialSheets(services, configuration);
        AddVideos(services, configuration);
        AddGrounds(services, configuration);

        return services;
    }

    // Campos de fútbol: su ubicación se busca en OpenStreetMap (Nominatim) y la llamada queda apuntada como las demás webs.
    private static void AddGrounds(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<Atilen.Infrastructure.Grounds.GroundOptions>().Bind(configuration.GetSection(Atilen.Infrastructure.Grounds.GroundOptions.SectionName));
        services.AddScoped<Atilen.Domain.Grounds.IGroundStore, Atilen.Infrastructure.Grounds.GroundStore>();
        services.AddHttpClient<Atilen.Application.Grounds.IGroundLocator, Atilen.Infrastructure.Grounds.NominatimGroundLocator>((sp, client) =>
        {
            var settings = sp.GetRequiredService<IOptions<Atilen.Infrastructure.Grounds.GroundOptions>>().Value;
            client.BaseAddress = new Uri(settings.BaseUrl.EndsWith('/') ? settings.BaseUrl : settings.BaseUrl + "/");
            client.Timeout = TimeSpan.FromSeconds(20);
            client.DefaultRequestHeaders.UserAgent.ParseAdd(settings.UserAgent);
            client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("es");
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        }).LogScrapes("openstreetmap");
    }

    private static void AddBackgroundWork(IServiceCollection services)
    {
        // Datos reales: un solo entorno descarga a la vez (RealDataLease) y todos copian la base compartida a la suya.
        services.AddHostedService(sp => sp.GetRequiredService<RealDataLease>());
        services.AddHostedService<RealDataCopyWorker>();

        services.AddHostedService<FootballDataSyncWorker>();

        // Actas oficiales: el proceso que las descarga y guarda, y el que encola las del fin de semana.
        services.AddHostedService<Atilen.Infrastructure.OfficialSheets.OfficialSheetSyncWorker>();
        services.AddHostedService<Atilen.Infrastructure.OfficialSheets.WeeklySheetQueueWorker>();

        services.AddHostedService<LicenseRenewalWorker>();
        services.AddHostedService<Atilen.Infrastructure.Alerts.LicenseAlertsWorker>();
        // Los avisos nuevos de la campanita, como notificaciones push a los dispositivos de su destinatario.
        Push.PushRegistration.AddPushWorker(services);
        services.AddHostedService<Atilen.Infrastructure.Squads.InjuryCarryOverWorker>();
        services.AddHostedService<Atilen.Infrastructure.Referees.MatchOfficialsWorker>();
        services.AddHostedService<Atilen.Infrastructure.Sanctions.CommitteeSanctionsWorker>();
        services.AddHostedService<Atilen.Infrastructure.Sanctions.SuspensionAlertsWorker>();
        services.AddHostedService<Atilen.Infrastructure.MatchReports.MatchReportsWorker>();
        services.AddHostedService<Atilen.Infrastructure.MatchReports.InjuryProposalsWorker>();
        services.AddHostedService<Atilen.Infrastructure.Alerts.CallUpRemindersWorker>();
        services.AddHostedService<Atilen.Infrastructure.Alerts.MatchReschedulesWorker>();
        services.AddHostedService<Atilen.Infrastructure.Passes.PassPayoutsWorker>();
        services.AddHostedService<Atilen.Infrastructure.FootballData.LeagueZonesWorker>();
        services.AddHostedService<Atilen.Infrastructure.Grounds.GroundsWorker>();

        // Cola de avisos de la pasarela (webhooks de Stripe o eventos de la simulada) y el proceso que los aplica.
        services.AddHostedService<PaymentEventWorker>();

        // Los correos encolados (enlace de la contraseña nueva, aviso de que ha cambiado) salen por aquí.
        services.AddHostedService<EmailOutboxWorker>();
    }

    // Correo: la cola la tiene cualquier proceso (los handlers que encolan se registran en todos), pero solo la API la
    // vacía (EmailOutboxWorker). Cada correo sale por el servidor SMTP o se queda en la carpeta según Email
    // (RoutingEmailSender); la prueba del administrador va por el mismo camino, sin la cola (IEmailDelivery).
    private static void AddEmail(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<EmailOptions>().Bind(configuration.GetSection(EmailOptions.SectionName));
        services.AddSingleton<EmailOutbox>();
        services.AddSingleton<IEmailOutbox>(sp => sp.GetRequiredService<EmailOutbox>());
        services.AddSingleton<FolderEmailSender>();
        services.AddSingleton<SmtpEmailSender>();
        services.AddSingleton<RoutingEmailSender>();
        services.AddSingleton<IEmailSender>(sp => sp.GetRequiredService<RoutingEmailSender>());
        services.AddSingleton<IEmailDelivery, EmailDelivery>();
    }

    private static void AddPersistence(IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("Falta la cadena de conexión ConnectionStrings:Default (SQL Server).");
        var realDataConnection = configuration.GetConnectionString("RealData") is { Length: > 0 } realData
            ? realData
            : throw new InvalidOperationException("Falta la cadena de conexión ConnectionStrings:RealData (base de datos reales que comparten los entornos).");

        // SQL Server. Varios agregados cargan dos colecciones a la vez (plantilla: staff y fichas; acta oficial: líneas y
        // sucesos): en consultas separadas se evita el producto cartesiano de una sola JOIN. Reintentos ante errores
        // transitorios (arranque del servidor, cortes breves de red).
        services.AddSingleton<Search.SearchIndexInvalidator>();
        Push.PushRegistration.AddPush(services, configuration);
        // La base del entorno o, en las descargas, la de los datos reales (RealDataAmbient).
        services.AddSingleton(new RealDataConnections(connectionString, realDataConnection));
        services.AddScoped<DatabaseTarget>();
        services.AddDbContext<AppDbContext>((sp, options) => options
            .UseSqlServer(sp.GetRequiredService<DatabaseTarget>().RealData ? realDataConnection : connectionString, sql => sql
                .UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery)
                .EnableRetryOnFailure(maxRetryCount: 5, maxRetryDelay: TimeSpan.FromSeconds(10), errorNumbersToAdd: null)
                .CommandTimeout(60))
            .AddInterceptors(sp.GetRequiredService<Search.SearchIndexInvalidator>(), sp.GetRequiredService<Push.PushAlertInterceptor>()));
        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<AppDbContext>());
        services.Replace(ServiceDescriptor.Scoped<Atilen.Application.Abstractions.Messaging.IReadScope, DbReadScope>());
        services.AddDbContext<RealDataDbContext>(options => options.UseSqlServer(realDataConnection, sql => sql.CommandTimeout(120)));

        // El bloqueo de las descargas de datos reales lo pide la API al arrancar (AddBackgroundWork); aquí solo se sabe
        // si este proceso lo tiene.
        services.AddOptions<RealDataOptions>().Bind(configuration.GetSection(RealDataOptions.SectionName));
        services.AddSingleton<RealDataLease>();
        services.AddSingleton<IRealDataLease>(sp => sp.GetRequiredService<RealDataLease>());
        services.AddSingleton<RealDataCopier>();
        services.AddScoped<Atilen.Application.Abstractions.RealData.IRealData, RealDataGateway>();
        services.AddScoped<Atilen.Application.Abstractions.RealData.IEnvironmentData, EnvironmentDataGateway>();

        services.AddScoped<IPlayerStore, PlayerStore>();
        services.AddScoped<ICoachStore, CoachStore>();
        services.AddScoped<ISquadStore, SquadStore>();
        services.AddScoped<IInjuryStore, InjuryStore>();
        services.AddScoped<IInjuryTypeStore, InjuryTypeStore>();
        services.AddScoped<IBodySiteStore, BodySiteStore>();
        services.AddScoped<IInjuryDocumentStore, InjuryDocumentStore>();
        services.AddScoped<ITeamMatchStatsStore, TeamMatchStatsStore>();
        services.AddScoped<ITeamStore, TeamStore>();
        services.AddScoped<ICompetitionStore, CompetitionStore>();
        services.AddScoped<ITerritoryStore, TerritoryStore>();
        services.AddScoped<IMatchStore, MatchStore>();
        services.AddScoped<IStandingStore, StandingStore>();
        services.AddScoped<IPerformanceStore, PerformanceStore>();
        services.AddScoped<IPerformanceSuggestionStore, SuggestionStore>();
        services.AddScoped<IClubStore, ClubStore>();
        services.AddScoped<IClubInvitationStore, ClubInvitationStore>();
        services.AddScoped<ICoachAppointmentStore, CoachAppointmentStore>();
        services.AddScoped<IOfficialSheetStore, OfficialSheetStore>();
        services.AddScoped<Atilen.Domain.Sanctions.ICommitteeSanctionStore, Atilen.Infrastructure.Sanctions.CommitteeSanctionStore>();
        services.AddScoped<Atilen.Domain.MatchReports.IMatchReportStore, Atilen.Infrastructure.MatchReports.MatchReportStore>();
        services.AddScoped<Atilen.Domain.Squads.IInjuryProposalStore, Atilen.Infrastructure.Squads.InjuryProposalStore>();
        services.AddScoped<IMatchVideoStore, MatchVideoStore>();
        services.AddScoped<IMatchVideoAnalysisStore, MatchVideoAnalysisStore>();
        services.AddScoped<IMatchVideoViewStore, MatchVideoViewStore>();
        services.AddScoped<IVideoAnalyzerHeartbeatStore, VideoAnalyzerHeartbeatStore>();
        services.AddScoped<IVideoUploadStore, VideoUploadStore>();
        services.AddScoped<Atilen.Domain.Trainings.IExerciseStore, ExerciseStore>();
        services.AddScoped<Atilen.Domain.Trainings.ITrainingStore, TrainingStore>();
        services.AddScoped<Atilen.Domain.Trainings.IPlannedSessionStore, PlannedSessionStore>();
        services.AddScoped<Atilen.Domain.Follows.IFollowStore, FollowStore>();
        services.AddScoped<Atilen.Domain.Trainings.ICallUpStore, CallUpStore>();
        services.AddScoped<Atilen.Domain.Trainings.ITrialPlayerStore, TrialPlayerStore>();
        services.AddScoped<Atilen.Domain.Passes.IMatchPassStore, MatchPassStore>();
        services.AddScoped<Atilen.Domain.Passes.IMatchPassRequestStore, MatchPassRequestStore>();
        services.AddScoped<Atilen.Domain.Passes.IMatchPassPriceStore, MatchPassPriceStore>();
        services.AddScoped<Atilen.Domain.Passes.IPassSaleStore, PassSaleStore>();
        services.AddScoped<Atilen.Domain.Passes.IClubPayoutAccountStore, ClubPayoutAccountStore>();
        services.AddScoped<Atilen.Domain.Passes.IClubPayoutStore, ClubPayoutStore>();
        services.AddScoped<Atilen.Domain.Passes.IPassTransactionStore, PassTransactionStore>();
        services.AddScoped<Atilen.Domain.Attendance.IMatchAttendanceStore, MatchAttendanceStore>();
        services.AddScoped<Atilen.Domain.Attendance.IOwnMatchStore, OwnMatchStore>();
        services.AddScoped<Atilen.Domain.Reschedules.IMatchRescheduleStore, MatchRescheduleStore>();
        services.AddScoped<Atilen.Domain.Reschedules.IFederationContactStore, FederationContactStore>();
        services.AddScoped<ILicenseStore, LicenseStore>();
        services.AddScoped<Atilen.Domain.Alerts.IAlertStore, Atilen.Infrastructure.Alerts.AlertStore>();
        services.AddScoped<Atilen.Domain.Referees.IRefereeStore, Atilen.Infrastructure.Referees.RefereeStore>();
        services.AddScoped<Atilen.Domain.Moderation.IForbiddenWordStore, Atilen.Infrastructure.Moderation.ForbiddenWordStore>();
        services.AddScoped<Atilen.Domain.Competitions.ISeasonZoneStore, Persistence.Stores.SeasonZoneStore>();
        services.AddScoped<ILicensingSettingsStore, Atilen.Infrastructure.Licensing.LicensingSettingsStore>();
        services.AddScoped<Atilen.Domain.Competitions.IFootballSyncSettingsStore, FootballData.FootballSyncSettingsStore>();
        services.AddScoped<Atilen.Domain.Competitions.ISeasonYearStore, Persistence.Stores.SeasonYearStore>();
        services.AddScoped<Atilen.Domain.Privacy.ICookieStore, Privacy.CookieStore>();
        services.AddScoped<Atilen.Domain.Privacy.IAnalyticsStore, Privacy.AnalyticsStore>();
        services.AddScoped<Atilen.Application.Privacy.IAnalyticsReports, Privacy.AnalyticsReports>();
    }

    private static void AddIdentity(IServiceCollection services, IConfiguration configuration)
    {
        services
            .AddIdentityCore<ApplicationUser>(IdentitySetup.Configure)
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddPasswordValidator<PasswordRulesValidator>()
            .AddTokenProvider<AuthenticatorTokenProvider<ApplicationUser>>(TokenOptions.DefaultAuthenticatorProvider)
            // El del enlace para poner una contraseña nueva: firmado y cifrado con Data Protection, caduca a la hora y deja
            // de valer en cuanto cambia la contraseña (lleva la SecurityStamp).
            .AddTokenProvider<DataProtectorTokenProvider<ApplicationUser>>(TokenOptions.DefaultProvider)
            // El del enlace para verificar la cuenta: igual, pero dura 7 días.
            .AddTokenProvider<VerificationLinkTokenProvider>(VerificationLinkTokenProvider.ProviderName);

        services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = PasswordPolicy.ResetLinkLifetime);
        services.Configure<PasswordHasherOptions>(IdentitySetup.ConfigureHasher);
        services.AddSingleton<SessionStamps>();

        // Las claves de Data Protection firman los enlaces de la contraseña nueva (1 hora) y el billete del segundo paso
        // del administrador (5 minutos). Con DataProtection:KeysDirectory se guardan ahí (en Docker, un volumen que solo
        // monta la API), y un reinicio no deja sin valor los enlaces ya mandados; en Windows, además, cifradas con DPAPI.
        // Sin él, donde las deja el sistema: en Windows, el perfil del usuario; en un contenedor, solo en memoria.
        var dataProtection = services.AddDataProtection().SetApplicationName("Atilen");
        if (configuration["DataProtection:KeysDirectory"] is { Length: > 0 } keysDirectory)
        {
            dataProtection.PersistKeysToFileSystem(new DirectoryInfo(Path.GetFullPath(keysDirectory)));
            if (OperatingSystem.IsWindows()) dataProtection.ProtectKeysWithDpapi();
        }

        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .Validate(o => !string.IsNullOrWhiteSpace(o.Key) && o.Key.Length >= 32,
                "Jwt:Key debe configurarse con al menos 32 caracteres (user-secrets o variable de entorno).")
            .ValidateOnStart();

        services.AddOptions<AdminOptions>().Bind(configuration.GetSection(AdminOptions.SectionName));
        services.AddOptions<AccountLockoutOptions>().Bind(configuration.GetSection(AccountLockoutOptions.SectionName));
        services.AddOptions<Atilen.Application.Clubs.Invitations.RegistrationOptions>()
            .Bind(configuration.GetSection(Atilen.Application.Clubs.Invitations.RegistrationOptions.SectionName));

        services.AddScoped<IIdentityService, IdentityService>();
        services.AddScoped<IAdminSecondFactor, AdminSecondFactor>();
        services.AddScoped<IAccountEmails, AccountEmails>();
        services.AddSingleton<ITokenService, JwtTokenService>();
        services.AddScoped<IAuthSessions, AuthSessions>();
    }

    private static void AddFootballData(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<FootballDataOptions>()
            .Bind(configuration.GetSection(FootballDataOptions.SectionName));

        var provider = configuration[$"{FootballDataOptions.SectionName}:Provider"] ?? FootballDataOptions.FutbolAsturianoProvider;

        switch (provider.Trim().ToLowerInvariant())
        {
            case FootballDataOptions.FakeProvider:
                services.AddSingleton<IFootballDataProvider, FakeFootballDataProvider>();
                break;

            case FootballDataOptions.JsonFilesProvider:
                services.AddSingleton<IFootballDataProvider, JsonFileFootballDataProvider>();
                break;

            default:
                // Una instancia por ámbito (sincronización): cachea catálogos de temporada, estadios, posiciones y jugadores.
                services.AddHttpClient<FutbolAsturianoFootballDataProvider>((sp, client) =>
                {
                    var settings = sp.GetRequiredService<IOptions<FootballDataOptions>>().Value.FutbolAsturiano;
                    client.BaseAddress = new Uri(settings.BaseUrl.EndsWith('/') ? settings.BaseUrl : settings.BaseUrl + "/");
                    client.Timeout = TimeSpan.FromSeconds(30);
                    client.DefaultRequestHeaders.UserAgent.ParseAdd(settings.UserAgent);
                    client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                }).LogScrapes("futbolasturiano");
                services.AddScoped<IFootballDataProvider>(sp => sp.GetRequiredService<FutbolAsturianoFootballDataProvider>());
                break;
        }

        // Trabajos en segundo plano: cuándo tocan, su historial y el lanzamiento a mano desde /jobs.
        services.AddSingleton<JobScheduler>();
        services.AddScoped<IJobsMonitor, JobsMonitor>();
        services.AddScoped<IJobRunHistory, JobRunHistory>();
        services.AddScoped<Atilen.Application.Search.ISearchCorpusSource, Search.SearchCorpusSource>();

        // Actas oficiales: cola en memoria (el proceso que la consume va en AddBackgroundWork).
        services.AddSingleton<Atilen.Infrastructure.OfficialSheets.OfficialSheetQueue>();
        services.AddSingleton<Atilen.Application.OfficialSheets.IOfficialSheetQueue>(sp => sp.GetRequiredService<Atilen.Infrastructure.OfficialSheets.OfficialSheetQueue>());
        services.AddSingleton<Atilen.Application.OfficialSheets.ISheetDownloadSignal>(sp => sp.GetRequiredService<Atilen.Infrastructure.OfficialSheets.OfficialSheetQueue>());
        services.AddScoped<Atilen.Application.OfficialSheets.ISheetDownloadStore, Atilen.Infrastructure.OfficialSheets.SheetDownloadStore>();
    }

    private static void AddOfficialSheets(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IAsturfutbolRequestStore, SqlAsturfutbolRequestStore>();
        services.AddSingleton<AsturfutbolRequestGate>();
        services.AddSingleton<AsturfutbolSession>();
        services.AddOptions<OfficialSheetOptions>()
            .Bind(configuration.GetSection(OfficialSheetOptions.SectionName));

        // Cookie compartida; los saltos de sesión también pasan por el control persistente de peticiones.
        services.AddHttpClient<AsturfutbolClient>((sp, client) =>
            {
                var settings = sp.GetRequiredService<IOptions<OfficialSheetOptions>>().Value.Asturfutbol;
                client.BaseAddress = new Uri(settings.BaseUrl.EndsWith('/') ? settings.BaseUrl : settings.BaseUrl + "/");
                client.Timeout = TimeSpan.FromSeconds(40);
                client.DefaultRequestHeaders.UserAgent.ParseAdd(settings.UserAgent);
                client.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml");
            })
            .ConfigurePrimaryHttpMessageHandler(sp => new HttpClientHandler
            {
                UseCookies = true,
                CookieContainer = sp.GetRequiredService<AsturfutbolSession>().Cookies,
                AllowAutoRedirect = false,
                AutomaticDecompression = System.Net.DecompressionMethods.All,
            })
            .SetHandlerLifetime(Timeout.InfiniteTimeSpan)
            .LogScrapes(AsturfutbolOfficialSheetProvider.Name);

        services.AddScoped<IOfficialSheetProvider, AsturfutbolOfficialSheetProvider>();
        services.AddScoped<ITeamProfileProvider, AsturfutbolTeamProfileProvider>();

        // Webs del acta pública (OfficialSheets:Sources): hoy solo la federación.
        services.AddOptions<Atilen.Application.OfficialSheets.PublicSheetOptions>()
            .Bind(configuration.GetSection(Atilen.Application.OfficialSheets.PublicSheetOptions.SectionName));

        services.AddOptions<CrestOptions>()
            .Bind(configuration.GetSection(CrestOptions.SectionName));
        // Los escudos que se descargan van a la base de datos reales; los de los clubes y los que se sirven, a ficheros.
        services.AddSingleton<FileSystemCrestStorage>();
        services.AddScoped<ICrestStorage>(sp => sp.GetRequiredService<DatabaseTarget>().RealData
            ? ActivatorUtilities.CreateInstance<RealDataCrestStorage>(sp)
            : sp.GetRequiredService<FileSystemCrestStorage>());
        services.AddSingleton<ICrestThumbnails, CrestThumbnails>();
        services.AddSingleton<IPlayerPhotoStorage, FileSystemPlayerPhotoStorage>();
        services.AddOptions<InjuryDocumentOptions>()
            .Bind(configuration.GetSection(InjuryDocumentOptions.SectionName));
        services.AddSingleton<IInjuryDocumentStorage, FileSystemInjuryDocumentStorage>();
        services.AddScoped<IErrorMessageStore, ErrorMessageStore>();

        // Límite de llamadas por IP y por endpoint con bloqueos crecientes (el middleware vive en Hosting).
        services.AddOptions<ThrottlingOptions>().Bind(configuration.GetSection(ThrottlingOptions.SectionName));
        services.AddSingleton<ClientThrottle>();
        services.AddHttpClient<ICrestDownloader, HttpCrestDownloader>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Atilen/1.0 (+https://github.com/diegoesp10/Atilen-Back)");
            client.DefaultRequestHeaders.Accept.ParseAdd("image/*");
        })
        .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            ConnectCallback = Atilen.Infrastructure.Teams.PublicAddressConnector.ConnectAsync,
            MaxAutomaticRedirections = 3,
        })
        .LogScrapes("escudos");
    }

    private static void AddVideos(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<VideoOptions>()
            .Bind(configuration.GetSection(VideoOptions.SectionName));
        services.AddOptions<VideoProcessingOptions>()
            .Bind(configuration.GetSection(VideoProcessingOptions.SectionName));
        services.AddOptions<VideoAnalysisOptions>()
            .Bind(configuration.GetSection(VideoAnalysisOptions.SectionName));
        services.AddOptions<Atilen.Application.Passes.PassOptions>()
            .Bind(configuration.GetSection(Atilen.Application.Passes.PassOptions.SectionName));

        // Licencias por equipo: planes, precios, prueba y pasarela («mock» = pago simulado, «stripe»).
        services.AddOptions<LicensingOptions>()
            .Bind(configuration.GetSection(LicensingOptions.SectionName));
        if (configuration.GetValue<string>($"{LicensingOptions.SectionName}:Provider") == LicensingOptions.StripeProvider)
        {
            services.AddHttpClient<ILicensePaymentGateway, StripeLicensePaymentGateway>((sp, client) =>
            {
                var stripe = sp.GetRequiredService<IOptions<LicensingOptions>>().Value.Stripe;
                client.BaseAddress = new Uri(stripe.ApiBaseUrl.EndsWith('/') ? stripe.ApiBaseUrl : stripe.ApiBaseUrl + "/");
                client.Timeout = TimeSpan.FromSeconds(30);
            });
            services.AddScoped<IPaymentSimulator, DisabledPaymentSimulator>();
        }
        else
        {
            services.AddScoped<MockPaymentGateway>();
            services.AddScoped<ILicensePaymentGateway>(sp => sp.GetRequiredService<MockPaymentGateway>());
            services.AddScoped<IPaymentSimulator>(sp => sp.GetRequiredService<MockPaymentGateway>());
        }

        // Cola de avisos de la pasarela; el proceso que los aplica va en AddBackgroundWork.
        services.AddScoped<IPaymentEventInbox, PaymentEventInbox>();
        services.AddSingleton<PaymentEventSignal>();
        services.AddSingleton<IPaymentEventSignal>(sp => sp.GetRequiredService<PaymentEventSignal>());

        services.AddMemoryCache();
        // Los archivos de los vídeos, siempre en Cloudflare R2 (Videos:Storage:R2). Solo el servicio de vídeo los toca (sube,
        // sirve, comprime y borra) y solo él comprueba la configuración al arrancar (AddVideoStorageCheck): la API no tiene
        // la clave del bucket ni ninguna ruta que la use, así que nunca crea el almacén.
        services.AddOptions<VideoStorageOptions>().Bind(configuration.GetSection(VideoStorageOptions.SectionName));
        services.AddSingleton<IValidateOptions<VideoStorageOptions>, VideoStorageOptionsValidator>();
        services.AddSingleton<R2VideoStorage>();
        services.AddSingleton<IVideoStorage>(sp => sp.GetRequiredService<R2VideoStorage>());
        services.AddSingleton<IVideoTickets, MemoryVideoTickets>();
        services.AddSingleton<IVideoTranscoder, FfmpegTranscoder>();
        services.AddSingleton<IVideoProcessingSignal, VideoProcessingSignal>();
        // El analizador de vídeo (Atilen.Analisis) lo lanza el trabajador de análisis desde el equipo con la GPU
        // (AddAnalysisWorker); el servicio de vídeo le reparte la cola por /media/analyzer y la API solo lee el resultado.
        services.AddSingleton<IAnalyzerVideoLinks, AnalyzerVideoLinks>();
        services.AddSingleton<IVideoJobLog, VideoJobLog>();
        services.AddSingleton<IPaymentGateway, FakePaymentGateway>();
        services.AddSingleton<Atilen.Application.Passes.IClubPayoutProvider, Atilen.Infrastructure.Passes.SimulatedPayoutProvider>();
    }

    // Primero la base de datos reales (y, si está vacía y este entorno la crea, sus datos desde la base del entorno, antes
    // de que las migraciones del entorno quiten las tablas que ya solo viven en ella); después la del entorno.
    public static async Task MigrateDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        using var scope = services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<RealDataDbContext>().Database.MigrateAsync(cancellationToken);
        if (scope.ServiceProvider.GetRequiredService<IOptions<RealDataOptions>>().Value.SeedFromThisEnvironment)
            await scope.ServiceProvider.GetRequiredService<RealDataCopier>().SeedAsync(cancellationToken);

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
    }
}

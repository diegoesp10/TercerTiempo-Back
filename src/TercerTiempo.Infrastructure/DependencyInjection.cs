using System.Net.Http.Headers;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Email;
using TercerTiempo.Application.Abstractions.FootballData;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Abstractions.Medical;
using TercerTiempo.Application.Abstractions.OfficialSheets;
using TercerTiempo.Application.Abstractions.Teams;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Application.Abstractions.Videos;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Coaches;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Competitions;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.OfficialSheets;
using TercerTiempo.Domain.Performances;
using TercerTiempo.Domain.Players;
using TercerTiempo.Domain.Squads;
using TercerTiempo.Domain.Standings;
using TercerTiempo.Domain.Teams;
using TercerTiempo.Domain.Videos;
using TercerTiempo.Application.Auth;
using TercerTiempo.Application.Licensing;
using TercerTiempo.Domain.Licensing;
using TercerTiempo.Infrastructure.Licensing;
using TercerTiempo.Infrastructure.FootballData;
using TercerTiempo.Infrastructure.FootballData.Fake;
using TercerTiempo.Infrastructure.FootballData.FutbolAsturiano;
using TercerTiempo.Infrastructure.FootballData.JsonFiles;
using TercerTiempo.Infrastructure.Email;
using TercerTiempo.Infrastructure.Identity;
using TercerTiempo.Infrastructure.Jobs;
using TercerTiempo.Infrastructure.Medical;
using TercerTiempo.Application.Jobs;
using TercerTiempo.Infrastructure.OfficialSheets.Asturfutbol;
using TercerTiempo.Infrastructure.Security;
using TercerTiempo.Infrastructure.Teams;
using TercerTiempo.Infrastructure.Persistence;
using TercerTiempo.Infrastructure.Persistence.Stores;
using TercerTiempo.Infrastructure.RealData;
using TercerTiempo.Infrastructure.Videos;

namespace TercerTiempo.Infrastructure;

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
        services.AddOptions<TercerTiempo.Infrastructure.Grounds.GroundOptions>().Bind(configuration.GetSection(TercerTiempo.Infrastructure.Grounds.GroundOptions.SectionName));
        services.AddScoped<TercerTiempo.Domain.Grounds.IGroundStore, TercerTiempo.Infrastructure.Grounds.GroundStore>();
        services.AddHttpClient<TercerTiempo.Application.Grounds.IGroundLocator, TercerTiempo.Infrastructure.Grounds.NominatimGroundLocator>((sp, client) =>
        {
            var settings = sp.GetRequiredService<IOptions<TercerTiempo.Infrastructure.Grounds.GroundOptions>>().Value;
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
        services.AddHostedService<TercerTiempo.Infrastructure.OfficialSheets.OfficialSheetSyncWorker>();
        services.AddHostedService<TercerTiempo.Infrastructure.OfficialSheets.WeeklySheetQueueWorker>();

        services.AddHostedService<LicenseRenewalWorker>();
        services.AddHostedService<TercerTiempo.Infrastructure.Alerts.LicenseAlertsWorker>();
        // Los avisos nuevos de la campanita, como notificaciones push a los dispositivos de su destinatario.
        Push.PushRegistration.AddPushWorker(services);
        services.AddHostedService<TercerTiempo.Infrastructure.Squads.InjuryCarryOverWorker>();
        services.AddHostedService<TercerTiempo.Infrastructure.Referees.MatchOfficialsWorker>();
        services.AddHostedService<TercerTiempo.Infrastructure.Sanctions.CommitteeSanctionsWorker>();
        services.AddHostedService<TercerTiempo.Infrastructure.Sanctions.SuspensionAlertsWorker>();
        services.AddHostedService<TercerTiempo.Infrastructure.MatchReports.MatchReportsWorker>();
        services.AddHostedService<TercerTiempo.Infrastructure.MatchReports.InjuryProposalsWorker>();
        services.AddHostedService<TercerTiempo.Infrastructure.Alerts.CallUpRemindersWorker>();
        services.AddHostedService<TercerTiempo.Infrastructure.Alerts.MatchReschedulesWorker>();
        services.AddHostedService<TercerTiempo.Infrastructure.Passes.PassPayoutsWorker>();
        services.AddHostedService<TercerTiempo.Infrastructure.FootballData.LeagueZonesWorker>();
        services.AddHostedService<TercerTiempo.Infrastructure.Grounds.GroundsWorker>();

        // Cola de avisos de la pasarela (webhooks de Stripe o eventos de la simulada) y el proceso que los aplica.
        services.AddHostedService<PaymentEventWorker>();

        // Los correos encolados (enlace de la contraseña nueva, aviso de que ha cambiado) salen por aquí.
        services.AddHostedService<EmailOutboxWorker>();
    }

    // Correo: la cola la tiene cualquier proceso (los handlers que encolan se registran en todos), pero solo la API la
    // vacía (EmailOutboxWorker). Email:Provider elige la carpeta de pruebas o el servidor SMTP.
    private static void AddEmail(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<EmailOptions>().Bind(configuration.GetSection(EmailOptions.SectionName));
        services.AddSingleton<EmailOutbox>();
        services.AddSingleton<IEmailOutbox>(sp => sp.GetRequiredService<EmailOutbox>());

        var settings = configuration.GetSection(EmailOptions.SectionName).Get<EmailOptions>() ?? new EmailOptions();
        if (settings.IsFolder) services.AddSingleton<IEmailSender, FolderEmailSender>();
        else services.AddSingleton<IEmailSender, SmtpEmailSender>();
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
        services.Replace(ServiceDescriptor.Scoped<TercerTiempo.Application.Abstractions.Messaging.IReadScope, DbReadScope>());
        services.AddDbContext<RealDataDbContext>(options => options.UseSqlServer(realDataConnection, sql => sql.CommandTimeout(120)));

        // El bloqueo de las descargas de datos reales lo pide la API al arrancar (AddBackgroundWork); aquí solo se sabe
        // si este proceso lo tiene.
        services.AddOptions<RealDataOptions>().Bind(configuration.GetSection(RealDataOptions.SectionName));
        services.AddSingleton<RealDataLease>();
        services.AddSingleton<IRealDataLease>(sp => sp.GetRequiredService<RealDataLease>());
        services.AddSingleton<RealDataCopier>();
        services.AddScoped<TercerTiempo.Application.Abstractions.RealData.IRealData, RealDataGateway>();
        services.AddScoped<TercerTiempo.Application.Abstractions.RealData.IEnvironmentData, EnvironmentDataGateway>();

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
        services.AddScoped<TercerTiempo.Domain.Sanctions.ICommitteeSanctionStore, TercerTiempo.Infrastructure.Sanctions.CommitteeSanctionStore>();
        services.AddScoped<TercerTiempo.Domain.MatchReports.IMatchReportStore, TercerTiempo.Infrastructure.MatchReports.MatchReportStore>();
        services.AddScoped<TercerTiempo.Domain.Squads.IInjuryProposalStore, TercerTiempo.Infrastructure.Squads.InjuryProposalStore>();
        services.AddScoped<IMatchVideoStore, MatchVideoStore>();
        services.AddScoped<IMatchVideoAnalysisStore, MatchVideoAnalysisStore>();
        services.AddScoped<IMatchVideoViewStore, MatchVideoViewStore>();
        services.AddScoped<IVideoAnalyzerHeartbeatStore, VideoAnalyzerHeartbeatStore>();
        services.AddScoped<IVideoUploadStore, VideoUploadStore>();
        services.AddScoped<TercerTiempo.Domain.Trainings.IExerciseStore, ExerciseStore>();
        services.AddScoped<TercerTiempo.Domain.Trainings.ITrainingStore, TrainingStore>();
        services.AddScoped<TercerTiempo.Domain.Trainings.IPlannedSessionStore, PlannedSessionStore>();
        services.AddScoped<TercerTiempo.Domain.Follows.IFollowStore, FollowStore>();
        services.AddScoped<TercerTiempo.Domain.Trainings.ICallUpStore, CallUpStore>();
        services.AddScoped<TercerTiempo.Domain.Trainings.ITrialPlayerStore, TrialPlayerStore>();
        services.AddScoped<TercerTiempo.Domain.Passes.IMatchPassStore, MatchPassStore>();
        services.AddScoped<TercerTiempo.Domain.Passes.IMatchPassRequestStore, MatchPassRequestStore>();
        services.AddScoped<TercerTiempo.Domain.Passes.IMatchPassPriceStore, MatchPassPriceStore>();
        services.AddScoped<TercerTiempo.Domain.Passes.IPassSaleStore, PassSaleStore>();
        services.AddScoped<TercerTiempo.Domain.Passes.IClubPayoutAccountStore, ClubPayoutAccountStore>();
        services.AddScoped<TercerTiempo.Domain.Passes.IClubPayoutStore, ClubPayoutStore>();
        services.AddScoped<TercerTiempo.Domain.Passes.IPassTransactionStore, PassTransactionStore>();
        services.AddScoped<TercerTiempo.Domain.Attendance.IMatchAttendanceStore, MatchAttendanceStore>();
        services.AddScoped<TercerTiempo.Domain.Attendance.IOwnMatchStore, OwnMatchStore>();
        services.AddScoped<TercerTiempo.Domain.Reschedules.IMatchRescheduleStore, MatchRescheduleStore>();
        services.AddScoped<TercerTiempo.Domain.Reschedules.IFederationContactStore, FederationContactStore>();
        services.AddScoped<ILicenseStore, LicenseStore>();
        services.AddScoped<TercerTiempo.Domain.Alerts.IAlertStore, TercerTiempo.Infrastructure.Alerts.AlertStore>();
        services.AddScoped<TercerTiempo.Domain.Referees.IRefereeStore, TercerTiempo.Infrastructure.Referees.RefereeStore>();
        services.AddScoped<TercerTiempo.Domain.Moderation.IForbiddenWordStore, TercerTiempo.Infrastructure.Moderation.ForbiddenWordStore>();
        services.AddScoped<TercerTiempo.Domain.Competitions.ISeasonZoneStore, Persistence.Stores.SeasonZoneStore>();
        services.AddScoped<ILicensingSettingsStore, TercerTiempo.Infrastructure.Licensing.LicensingSettingsStore>();
        services.AddScoped<TercerTiempo.Domain.Competitions.IFootballSyncSettingsStore, FootballData.FootballSyncSettingsStore>();
        services.AddScoped<TercerTiempo.Domain.Competitions.ISeasonYearStore, Persistence.Stores.SeasonYearStore>();
        services.AddScoped<TercerTiempo.Domain.Privacy.ICookieStore, Privacy.CookieStore>();
        services.AddScoped<TercerTiempo.Domain.Privacy.IAnalyticsStore, Privacy.AnalyticsStore>();
        services.AddScoped<TercerTiempo.Application.Privacy.IAnalyticsReports, Privacy.AnalyticsReports>();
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
        var dataProtection = services.AddDataProtection().SetApplicationName("TercerTiempo");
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
        services.AddOptions<TercerTiempo.Application.Clubs.Invitations.RegistrationOptions>()
            .Bind(configuration.GetSection(TercerTiempo.Application.Clubs.Invitations.RegistrationOptions.SectionName));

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
        services.AddScoped<TercerTiempo.Application.Search.ISearchCorpusSource, Search.SearchCorpusSource>();

        // Actas oficiales: cola en memoria (el proceso que la consume va en AddBackgroundWork).
        services.AddSingleton<TercerTiempo.Infrastructure.OfficialSheets.OfficialSheetQueue>();
        services.AddSingleton<TercerTiempo.Application.OfficialSheets.IOfficialSheetQueue>(sp => sp.GetRequiredService<TercerTiempo.Infrastructure.OfficialSheets.OfficialSheetQueue>());
        services.AddSingleton<TercerTiempo.Application.OfficialSheets.ISheetDownloadSignal>(sp => sp.GetRequiredService<TercerTiempo.Infrastructure.OfficialSheets.OfficialSheetQueue>());
        services.AddScoped<TercerTiempo.Application.OfficialSheets.ISheetDownloadStore, TercerTiempo.Infrastructure.OfficialSheets.SheetDownloadStore>();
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
        services.AddOptions<TercerTiempo.Application.OfficialSheets.PublicSheetOptions>()
            .Bind(configuration.GetSection(TercerTiempo.Application.OfficialSheets.PublicSheetOptions.SectionName));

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
            client.DefaultRequestHeaders.UserAgent.ParseAdd("TercerTiempo/1.0 (+https://github.com/diegoesp10/TercerTiempo-Back)");
            client.DefaultRequestHeaders.Accept.ParseAdd("image/*");
        })
        .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            ConnectCallback = TercerTiempo.Infrastructure.Teams.PublicAddressConnector.ConnectAsync,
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
        services.AddOptions<TercerTiempo.Application.Passes.PassOptions>()
            .Bind(configuration.GetSection(TercerTiempo.Application.Passes.PassOptions.SectionName));

        // Licencias por equipo: planes, precios, prueba y pasarela («mock» = pago simulado, «stripe»).
        services.AddOptions<LicensingOptions>()
            .Bind(configuration.GetSection(LicensingOptions.SectionName));
        if (configuration.GetValue<string>($"{LicensingOptions.SectionName}:Provider") == "stripe")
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
        // El analizador de vídeo (TercerTiempo.Analisis) lo lanza el trabajador de análisis desde el equipo con la GPU
        // (AddAnalysisWorker); el servicio de vídeo le reparte la cola por /media/analyzer y la API solo lee el resultado.
        services.AddSingleton<IAnalyzerVideoLinks, AnalyzerVideoLinks>();
        services.AddSingleton<IVideoJobLog, VideoJobLog>();
        services.AddSingleton<IPaymentGateway, FakePaymentGateway>();
        services.AddSingleton<TercerTiempo.Application.Passes.IClubPayoutProvider, TercerTiempo.Infrastructure.Passes.SimulatedPayoutProvider>();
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

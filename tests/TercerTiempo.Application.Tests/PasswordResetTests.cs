using System.Net.Sockets;
using System.Reflection;
using System.Security.Claims;
using FluentValidation;
using MailKit.Net.Smtp;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.JsonWebTokens;
using MimeKit;
using TercerTiempo.Application.Abstractions.Email;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Auth;
using TercerTiempo.Application.Auth.PasswordReset;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Presence;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Infrastructure.Email;
using TercerTiempo.Infrastructure.Identity;
using TercerTiempo.Infrastructure.Persistence;
using Options = Microsoft.Extensions.Options.Options;

namespace TercerTiempo.Application.Tests;

public class PasswordResetTests
{
    private const string Strong = "Lince-Verde-47";
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Asking_for_the_link_answers_the_same_whether_the_account_exists_or_not()
    {
        var known = Guid.NewGuid();
        var identity = Stub<IIdentityService>((name, args) => name switch
        {
            nameof(IIdentityService.CreatePasswordResetAsync) => Task.FromResult((string)args![0]! == "pelayo@example.com"
                ? new PasswordResetTicket(known, "pelayo@example.com", "token-del-enlace")
                : null),
            _ => throw new NotSupportedException(name),
        });
        var outbox = new FakeOutbox();
        var handler = new RequestPasswordResetHandler(identity, outbox, new PasswordResetLimiter(new ManualClock(Now)), NullLogger<RequestPasswordResetHandler>.Instance);

        Assert.True(await handler.Handle(new RequestPasswordResetCommand("nadie@example.com"), default));
        Assert.Empty(outbox.Sent);

        Assert.True(await handler.Handle(new RequestPasswordResetCommand("  pelayo@example.com "), default));
        var email = Assert.Single(outbox.Sent);
        Assert.Equal("pelayo@example.com", email.To);
        Assert.Contains("https://tercertiempo.test/contrasena-nueva#token-del-enlace", email.Text);
        Assert.Contains("href=\"https://tercertiempo.test/contrasena-nueva#token-del-enlace\"", email.Html);
        Assert.Contains("1 hora", email.Text);
    }

    [Fact]
    public async Task Without_email_configured_nobody_is_told_the_link_is_on_its_way()
    {
        var identity = Stub<IIdentityService>((name, _) => throw new InvalidOperationException("No debería buscar la cuenta"));
        var handler = new RequestPasswordResetHandler(identity, new FakeOutbox(available: false), new PasswordResetLimiter(new ManualClock(Now)), NullLogger<RequestPasswordResetHandler>.Instance);

        var unavailable = await Assert.ThrowsAsync<ServiceUnavailableException>(() => handler.Handle(new RequestPasswordResetCommand("pelayo@example.com"), default));
        Assert.Equal(ErrorCode.EmailUnavailable, unavailable.Code);
    }

    [Fact]
    public void One_account_gets_at_most_one_link_every_two_minutes_and_five_a_day()
    {
        var clock = new ManualClock(Now);
        var limiter = new PasswordResetLimiter(clock);
        var account = Guid.NewGuid();

        Assert.True(limiter.TryAcquire(account));
        Assert.False(limiter.TryAcquire(account));
        Assert.True(limiter.TryAcquire(Guid.NewGuid()));

        for (var i = 1; i < PasswordResetLimiter.MaxPerWindow; i++)
        {
            clock.Advance(PasswordResetLimiter.MinInterval);
            Assert.True(limiter.TryAcquire(account));
        }
        clock.Advance(TimeSpan.FromHours(1));
        Assert.False(limiter.TryAcquire(account));

        clock.Advance(PasswordResetLimiter.Window);
        Assert.True(limiter.TryAcquire(account));
    }

    [Fact]
    public async Task The_new_password_closes_every_session_and_the_owner_is_told_by_email()
    {
        var userId = Guid.NewGuid();
        var identity = Stub<IIdentityService>((name, args) => name switch
        {
            nameof(IIdentityService.ResetPasswordAsync) => Task.FromResult(new PasswordResetDone(userId, "pelayo@example.com")),
            _ => throw new NotSupportedException(name),
        });
        var sessions = new TestAuthSessions();
        var open = await sessions.OpenAsync(userId, persistent: true, default);
        var clock = new ManualClock(Now);
        var presence = new PresenceBoard(clock);
        presence.Touch("sesion-1", userId, AccountType.Player, "pelayo@example.com", "/", "Chrome", null);
        var outbox = new FakeOutbox();
        var handler = new ResetPasswordHandler(identity, sessions, presence, outbox, clock, NullLogger<ResetPasswordHandler>.Instance);

        Assert.True(await handler.Handle(new ResetPasswordCommand("token", "Nube#Cobre83Ri", "Nube#Cobre83Ri"), default));

        Assert.Equal([userId], sessions.ClosedAll);
        Assert.Equal([SessionsClosedBy.PasswordReset], sessions.ClosedAllReasons);
        Assert.False(sessions.All[open.SessionId].Open);
        Assert.Equal(0, presence.Overview(null).Online);
        var notice = Assert.Single(outbox.Sent);
        Assert.Equal("Tu contraseña de Tercer Tiempo ha cambiado", notice.Subject);
        Assert.Contains("2 de diciembre a las 11:00", notice.Text);
        Assert.Contains("https://tercertiempo.test/recuperar-contrasena", notice.Text);
    }

    [Fact]
    public void The_new_password_follows_the_registration_rules_and_is_typed_twice()
    {
        var validator = new ResetPasswordValidator();
        var mismatch = validator.Validate(new ResetPasswordCommand("token", "Nube#Cobre83Ri", "Nube#Cobre83Rl"));
        Assert.Equal((nameof(ResetPasswordCommand.ConfirmNewPassword), ErrorCode.AuthPasswordMismatch), (Assert.Single(mismatch.Errors).PropertyName, mismatch.Errors[0].ErrorCode));
        Assert.Contains(validator.Validate(new ResetPasswordCommand("token", "Ab1!x", "Ab1!x")).Errors, e => e.ErrorCode == ErrorCode.AuthPasswordTooShort);
        Assert.Contains(validator.Validate(new ResetPasswordCommand("", "Nube#Cobre83Ri", "Nube#Cobre83Ri")).Errors, e => e.PropertyName == nameof(ResetPasswordCommand.Token));
        Assert.True(validator.Validate(new ResetPasswordCommand("token", "Nube#Cobre83Ri", "Nube#Cobre83Ri")).IsValid);
    }

    [Fact]
    public void The_link_carries_the_account_and_the_identity_token_and_nothing_else_passes()
    {
        var userId = Guid.NewGuid();
        var identityToken = Convert.ToBase64String(Enumerable.Range(0, 180).Select(i => (byte)i).ToArray());

        var link = PasswordResetTokens.Encode(userId, identityToken);
        Assert.DoesNotContain('+', link);
        Assert.DoesNotContain('/', link);
        Assert.DoesNotContain('=', link);
        Assert.True(PasswordResetTokens.TryDecode(link, out var decodedUser, out var decodedToken));
        Assert.Equal((userId, identityToken), (decodedUser, decodedToken));

        Assert.False(PasswordResetTokens.TryDecode(null, out _, out _));
        Assert.False(PasswordResetTokens.TryDecode("", out _, out _));
        Assert.False(PasswordResetTokens.TryDecode("esto no es un enlace", out _, out _));
        Assert.False(PasswordResetTokens.TryDecode("AAAA", out _, out _));
        Assert.False(PasswordResetTokens.TryDecode(new string('A', PasswordResetToken.MaxLength + 4), out _, out _));
    }

    [Fact]
    public void The_html_of_the_emails_is_escaped_and_keeps_the_spanish_text()
    {
        var link = PasswordResetEmails.Link("pelayo@example.com", "https://tercertiempo.test/contrasena-nueva#a<b>&c", TimeSpan.FromHours(1));
        Assert.Contains("https://tercertiempo.test/contrasena-nueva#a&lt;b&gt;&amp;c", link.Html);
        Assert.DoesNotContain("#a<b>", link.Html);
        Assert.Contains("contraseña", link.Html);
        Assert.Contains("«", PasswordResetEmails.Changed("pelayo@example.com", Now, "https://tercertiempo.test/recuperar-contrasena", withLink: false).Html);
    }

    [Fact]
    public void Email_settings_say_why_no_email_can_be_sent()
    {
        Assert.Contains("Email:WebUrl", new EmailOptions { Provider = "folder" }.Problem());
        Assert.Null(new EmailOptions { Provider = "folder", WebUrl = "http://localhost:5173" }.Problem());
        Assert.Equal(EmailOptions.FolderDefaultFrom, new EmailOptions { Provider = "folder" }.Sender);

        var smtp = new EmailOptions { WebUrl = "https://tercertiempo.es" };
        Assert.Contains("Email:Smtp:Host", smtp.Problem());
        smtp.Smtp.Host = "smtp.ejemplo.com";
        Assert.Contains("Email:From", smtp.Problem());
        smtp.From = "no-responder@tercertiempo.es";
        Assert.Null(smtp.Problem());
        smtp.Smtp.Security = MailKit.Security.SecureSocketOptions.None;
        Assert.Contains("nunca sin cifrar", smtp.Problem());
        Assert.Contains("Email:Provider", new EmailOptions { Provider = "otro", WebUrl = "https://tercertiempo.es" }.Problem());
    }

    [Fact]
    public async Task The_folder_keeps_each_email_as_an_eml_file_that_any_mail_program_opens()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"tt-mail-{Guid.NewGuid():N}");
        try
        {
            var options = Options.Create(new EmailOptions { Provider = "folder", WebUrl = "http://localhost:5173", Folder = folder });
            var sender = new FolderEmailSender(options, new ManualClock(Now), NullLogger<FolderEmailSender>.Instance);
            var email = PasswordResetEmails.Link("pelayo@example.com", "http://localhost:5173/contrasena-nueva#abc", TimeSpan.FromHours(1));

            await sender.SendAsync(EmailComposer.Compose(email, options.Value, Now), default);

            var file = Assert.Single(Directory.GetFiles(folder, "*.eml"));
            var saved = await MimeMessage.LoadAsync(file);
            Assert.Equal(email.Subject, saved.Subject);
            Assert.Equal("pelayo@example.com", saved.To.Mailboxes.Single().Address);
            Assert.Equal(EmailOptions.FolderDefaultFrom, saved.From.Mailboxes.Single().Address);
            Assert.Equal("auto-generated", saved.Headers["Auto-Submitted"]);
            Assert.Contains("http://localhost:5173/contrasena-nueva#abc", saved.TextBody);
            Assert.Contains("Poner una contraseña nueva", saved.HtmlBody);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task A_passing_failure_is_retried_and_a_rejected_address_is_not()
    {
        var options = Options.Create(new EmailOptions { From = "no-responder@tercertiempo.es", WebUrl = "https://tercertiempo.es", Smtp = { Host = "smtp.ejemplo.com" } });
        var email = new EmailMessage("pelayo@example.com", "Asunto", "Texto", "<p>Texto</p>");

        var flaky = new FlakySender(new SocketException(), new IOException("cortado"));
        await Worker(options, flaky).DeliverAsync(email, default);
        Assert.Equal(3, flaky.Attempts);
        Assert.True(flaky.Delivered);

        var rejected = new FlakySender(new SmtpCommandException(SmtpErrorCode.RecipientNotAccepted, SmtpStatusCode.MailboxUnavailable, "550 no existe"));
        await Worker(options, rejected).DeliverAsync(email, default);
        Assert.Equal(1, rejected.Attempts);
        Assert.False(rejected.Delivered);

        var unusable = new FlakySender();
        await Worker(options, unusable).DeliverAsync(email with { To = "esto no es un correo" }, default);
        Assert.Equal(0, unusable.Attempts);

        Assert.Equal("p***@example.com", EmailMask.Mask("pelayo@example.com"));
    }

    [LocalSqlFact]
    public async Task The_link_works_once_within_the_hour_unlocks_the_account_and_ends_the_old_sessions()
    {
        await using var fixture = await ResetFixture.CreateAsync(TimeSpan.FromHours(1));
        var identity = fixture.Identity;
        var userId = await fixture.RegisterAsync("pelayo.ruiz@example.com", Strong);
        var oldStamp = await identity.GetSessionStampAsync(userId, default);

        Assert.Null(await identity.CreatePasswordResetAsync("nadie@example.com", default));
        var ticket = await identity.CreatePasswordResetAsync("pelayo.ruiz@example.com", default);
        Assert.NotNull(ticket);
        Assert.Equal((userId, "pelayo.ruiz@example.com"), (ticket.UserId, ticket.Email));
        Assert.True(ticket.Token.Length < PasswordResetToken.MaxLength);
        Assert.Equal("pelayo.ruiz@example.com", await identity.CheckPasswordResetAsync(ticket.Token, default));
        Assert.Null(await identity.CheckPasswordResetAsync(ticket.Token[..^4] + "AAAA", default));
        Assert.Null(await identity.CheckPasswordResetAsync("esto no es un enlace", default));

        // Cinco fallos dejan la cuenta bloqueada; la contraseña nueva la desbloquea.
        for (var i = 0; i < PasswordPolicy.MaxFailedAttempts - 1; i++)
            await identity.ValidateCredentialsAsync("pelayo.ruiz@example.com", "Mala-Clave-" + i, default);
        await Assert.ThrowsAsync<InvalidCredentialsException>(() => identity.ValidateCredentialsAsync("pelayo.ruiz@example.com", "Mala-Clave-9", default));

        // Una contraseña que no cumple las reglas no gasta el enlace.
        var weak = await Assert.ThrowsAsync<ValidationException>(() => identity.ResetPasswordAsync(ticket.Token, "futbol2026", default));
        Assert.Contains(weak.Errors, e => e.PropertyName == "newPassword" && e.ErrorCode == ErrorCode.IdentityPasswordRequiresUpper);
        fixture.EndRequest();
        Assert.Equal("pelayo.ruiz@example.com", await identity.CheckPasswordResetAsync(ticket.Token, default));

        var done = await identity.ResetPasswordAsync(ticket.Token, "Nube#Cobre83Ri", default);
        Assert.Equal((userId, "pelayo.ruiz@example.com"), (done.UserId, done.Email));
        Assert.Equal(userId, await identity.ValidateCredentialsAsync("pelayo.ruiz@example.com", "Nube#Cobre83Ri", default));
        Assert.Null(await identity.ValidateCredentialsAsync("pelayo.ruiz@example.com", Strong, default));
        Assert.Equal(fixture.Clock.GetUtcNow(), (await identity.GetPasswordStateAsync(userId, default)).ChangedAt);
        Assert.False(await fixture.Sessions.IsCurrentAsync(Principal(userId, oldStamp), default));

        // Gastado: ni se comprueba ni vuelve a servir.
        Assert.Null(await identity.CheckPasswordResetAsync(ticket.Token, default));
        var used = await Assert.ThrowsAsync<ConflictException>(() => identity.ResetPasswordAsync(ticket.Token, "tRen.de.Vigo_2031", default));
        Assert.Equal(ErrorCode.AuthResetLinkInvalid, used.Code);

        // Dos enlaces pedidos seguidos: el primero que se usa deja sin valor al otro.
        var first = await identity.CreatePasswordResetAsync("pelayo.ruiz@example.com", default);
        var second = await identity.CreatePasswordResetAsync("pelayo.ruiz@example.com", default);
        await identity.ResetPasswordAsync(second!.Token, "tRen.de.Vigo_2031", default);
        Assert.Null(await identity.CheckPasswordResetAsync(first!.Token, default));
    }

    [LocalSqlFact]
    public async Task Unfinished_registrations_and_the_administrator_cannot_recover_the_password_by_email()
    {
        await using var fixture = await ResetFixture.CreateAsync(TimeSpan.FromHours(1));
        await fixture.Identity.CreateUserAsync("alta.cortada@example.com", Strong, default);
        Assert.Null(await fixture.Identity.CreatePasswordResetAsync("alta.cortada@example.com", default));

        var adminId = await fixture.RegisterAsync("admin@example.com", Strong);
        await fixture.MakeAdminAsync(adminId);
        Assert.Null(await fixture.Identity.CreatePasswordResetAsync("admin@example.com", default));
    }

    [LocalSqlFact]
    public async Task The_verification_link_confirms_its_account_and_the_password_link_does_not()
    {
        await using var fixture = await ResetFixture.CreateAsync(TimeSpan.FromHours(1));
        var userId = await fixture.RegisterAsync("pelayo.ruiz@example.com", Strong);
        var adminId = await fixture.RegisterAsync("admin@example.com", Strong);
        await fixture.MakeAdminAsync(adminId);
        Assert.Null(await fixture.Identity.CreateVerificationLinkAsync(adminId, default));

        var ticket = await fixture.Identity.CreateVerificationLinkAsync(userId, default);
        Assert.NotNull(ticket);
        Assert.Equal((userId, "pelayo.ruiz@example.com"), (ticket.UserId, ticket.Email));
        Assert.True(ticket.Token.Length < PasswordResetToken.MaxLength);

        Assert.Null(await fixture.Identity.ConfirmVerificationLinkAsync(ticket.Token[..^4] + "AAAA", default));
        Assert.Null(await fixture.Identity.ConfirmVerificationLinkAsync("esto no es un enlace", default));
        var reset = await fixture.Identity.CreatePasswordResetAsync("pelayo.ruiz@example.com", default);
        Assert.Null(await fixture.Identity.ConfirmVerificationLinkAsync(reset!.Token, default));
        Assert.Null(await fixture.Identity.CheckPasswordResetAsync(ticket.Token, default));

        Assert.Equal(userId, await fixture.Identity.ConfirmVerificationLinkAsync(ticket.Token, default));
        Assert.True((await fixture.Users.FindByIdAsync(userId.ToString()))!.EmailConfirmed);
        // Se puede volver a abrir mientras no caduque (la cuenta ya está verificada y conserva su fecha).
        Assert.Equal(userId, await fixture.Identity.ConfirmVerificationLinkAsync(ticket.Token, default));
    }

    [LocalSqlFact]
    public async Task An_expired_link_no_longer_works()
    {
        await using var fixture = await ResetFixture.CreateAsync(TimeSpan.FromSeconds(-1));
        await fixture.RegisterAsync("caducado@example.com", Strong);
        var ticket = await fixture.Identity.CreatePasswordResetAsync("caducado@example.com", default);

        Assert.Null(await fixture.Identity.CheckPasswordResetAsync(ticket!.Token, default));
        var expired = await Assert.ThrowsAsync<ConflictException>(() => fixture.Identity.ResetPasswordAsync(ticket.Token, "Nube#Cobre83Ri", default));
        Assert.Equal(ErrorCode.AuthResetLinkInvalid, expired.Code);
    }

    private static EmailOutboxWorker Worker(Microsoft.Extensions.Options.IOptions<EmailOptions> options, IEmailSender sender) =>
        new(new EmailOutbox(options), sender, options, new InstantTimers(), NullLogger<EmailOutboxWorker>.Instance);

    private static ClaimsPrincipal Principal(Guid userId, string stamp) => new(new ClaimsIdentity(
    [
        new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
        new Claim(AuthClaims.SessionStamp, stamp),
    ], "test"));

    private static T Stub<T>(Func<string, object?[]?, object?> call) where T : class
    {
        var stub = DispatchProxy.Create<T, PlayerInvitationTests.StoreProxy>();
        ((PlayerInvitationTests.StoreProxy)(object)stub).Call = call;
        return stub;
    }

    private sealed class FakeOutbox(bool available = true) : IEmailOutbox
    {
        public List<EmailMessage> Sent { get; } = [];
        public bool Available => available;

        public bool Enqueue(EmailMessage message)
        {
            if (!available) return false;
            Sent.Add(message);
            return true;
        }

        public string WebLink(string pathAndFragment) => "https://tercertiempo.test" + pathAndFragment;
    }

    // Falla con cada error de la lista, por orden, y después entrega.
    private sealed class FlakySender(params Exception[] failures) : IEmailSender
    {
        public int Attempts { get; private set; }
        public bool Delivered { get; private set; }

        public Task SendAsync(MimeMessage message, CancellationToken cancellationToken)
        {
            if (Attempts++ < failures.Length) throw failures[Attempts - 1];
            Delivered = true;
            return Task.CompletedTask;
        }
    }

    // Los reintentos esperan con TimeProvider: aquí, sin esperar.
    private sealed class InstantTimers : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            base.CreateTimer(callback, state, TimeSpan.Zero, Timeout.InfiniteTimeSpan);
    }

    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    // Identity de verdad, con el token del enlace como en la API, sobre una base temporal que se borra al terminar.
    private sealed class ResetFixture : IAsyncDisposable
    {
        private readonly ServiceProvider _provider;
        private readonly AsyncServiceScope _scope;

        private ResetFixture(ServiceProvider provider)
        {
            _provider = provider;
            _scope = provider.CreateAsyncScope();
            Clock = (ManualClock)provider.GetRequiredService<TimeProvider>();
            Sessions = provider.GetRequiredService<SessionStamps>();
            Users = _scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            Identity = new IdentityService(Users, Sessions, Options.Create(new AccountLockoutOptions()), Clock, provider.GetRequiredService<ILogger<IdentityService>>());
        }

        public ManualClock Clock { get; }
        public SessionStamps Sessions { get; }
        public UserManager<ApplicationUser> Users { get; }
        public IdentityService Identity { get; }

        public async Task<Guid> RegisterAsync(string email, string password)
        {
            var userId = await Identity.CreateUserAsync(email, password, default);
            await Identity.ConfirmUserAsync(userId, default);
            await _scope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();
            return userId;
        }

        public async Task MakeAdminAsync(Guid userId)
        {
            var roles = _scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
            if (!await roles.RoleExistsAsync(AuthClaims.AdminRole)) await roles.CreateAsync(new IdentityRole<Guid>(AuthClaims.AdminRole));
            await Users.AddToRoleAsync((await Users.FindByIdAsync(userId.ToString()))!, AuthClaims.AdminRole);
        }

        public void EndRequest() => _scope.ServiceProvider.GetRequiredService<AppDbContext>().ChangeTracker.Clear();

        public static async Task<ResetFixture> CreateAsync(TimeSpan linkLifetime)
        {
            var database = $"TercerTiempo_PasswordReset_{Guid.NewGuid():N}";
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddMemoryCache();
            services.AddSingleton<TimeProvider>(new ManualClock(Now));
            services.AddDbContext<AppDbContext>(o => o.UseSqlServer(
                $"Server=localhost;Database={database};Integrated Security=True;TrustServerCertificate=True;Connect Timeout=10"));
            services.AddDataProtection();
            services.AddIdentityCore<ApplicationUser>(IdentitySetup.Configure)
                .AddRoles<IdentityRole<Guid>>()
                .AddEntityFrameworkStores<AppDbContext>()
                .AddPasswordValidator<PasswordRulesValidator>()
                .AddTokenProvider<DataProtectorTokenProvider<ApplicationUser>>(TokenOptions.DefaultProvider)
                .AddTokenProvider<VerificationLinkTokenProvider>(VerificationLinkTokenProvider.ProviderName);
            services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = linkLifetime);
            services.Configure<PasswordHasherOptions>(IdentitySetup.ConfigureHasher);
            services.AddSingleton<SessionStamps>();

            var provider = services.BuildServiceProvider();
            await using (var scope = provider.CreateAsyncScope())
                await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
            return new ResetFixture(provider);
        }

        public async ValueTask DisposeAsync()
        {
            await _scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureDeletedAsync();
            await _scope.DisposeAsync();
            await _provider.DisposeAsync();
        }
    }
}

using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using TercerTiempo.Application.Abstractions.Email;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Auth;
using TercerTiempo.Application.Auth.Verification;
using TercerTiempo.Application.Common;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Coaches;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Players;

namespace TercerTiempo.Application.Tests;

// Darse de alta no verifica la cuenta: llega un correo con el enlace y solo aceptarlo la verifica, desde ese momento.
public sealed class AccountVerificationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task The_link_arrives_by_email_and_only_accepting_it_verifies_the_account()
    {
        var userId = Guid.NewGuid();
        var player = Player.Register(userId, "Pelayo Ruiz", Position.Forward, null, Now);
        var outbox = new FakeOutbox();
        var clock = new ManualClock(Now);
        var scene = new Scene(userId, player: player);
        var sender = scene.Sender(outbox, clock);

        var (result, email) = await sender.SendAsync(userId, default);
        Assert.Equal((VerificationEmailResult.Sent, "pelayo@example.com"), (result, email));
        var message = Assert.Single(outbox.Sent);
        Assert.Equal("pelayo@example.com", message.To);
        Assert.Contains("https://tercertiempo.test/verificar-cuenta#enlace-bueno", message.Text);
        Assert.Contains("7 días", message.Text);
        Assert.Contains("Verificar mi cuenta", message.Html);
        Assert.False(player.IsVerified);

        // Pedirlo otra vez enseguida no manda otro correo, y quien lo pide lo sabe.
        var tooSoon = await Assert.ThrowsAsync<ConflictException>(() =>
            new ResendVerificationHandler(scene.User, sender).Handle(new ResendVerificationCommand(), default));
        Assert.Equal(ErrorCode.AuthVerificationTooSoon, tooSoon.Code);
        Assert.Single(outbox.Sent);

        var verify = scene.Verify(clock);
        var invalid = await Assert.ThrowsAsync<ConflictException>(() => verify.Handle(new VerifyAccountCommand("otro-enlace"), default));
        Assert.Equal(ErrorCode.AuthVerificationLinkInvalid, invalid.Code);
        Assert.False(player.IsVerified);

        var verified = await verify.Handle(new VerifyAccountCommand("enlace-bueno"), default);
        Assert.Equal((AccountType.Player, "Pelayo Ruiz", Now), (verified.Type, verified.Name, verified.VerifiedAt));
        Assert.Equal(Now, player.VerifiedAt);
        Assert.Equal(1, scene.Saves);

        // Abrir el enlace otra vez no cambia desde cuándo; y a una cuenta verificada ya no se le manda.
        clock.Advance(TimeSpan.FromDays(3));
        Assert.Equal(Now, (await verify.Handle(new VerifyAccountCommand("enlace-bueno"), default)).VerifiedAt);
        Assert.Equal(VerificationEmailResult.AlreadyVerified, (await sender.SendAsync(userId, default)).Result);
        var already = await Assert.ThrowsAsync<ConflictException>(() =>
            new ResendVerificationHandler(scene.User, sender).Handle(new ResendVerificationCommand(), default));
        Assert.Equal(ErrorCode.AuthAlreadyVerified, already.Code);
    }

    [Fact]
    public async Task Clubs_and_coaches_are_verified_the_same_way()
    {
        var clubUser = Guid.NewGuid();
        var club = Club.Register(clubUser, "CD Vallobín", Now);
        var clubVerified = await new Scene(clubUser, club: club).Verify(new ManualClock(Now)).Handle(new VerifyAccountCommand("enlace-bueno"), default);
        Assert.Equal((AccountType.Club, "CD Vallobín", Now), (clubVerified.Type, clubVerified.Name, clubVerified.VerifiedAt));
        Assert.True(club.IsVerified);

        var coachUser = Guid.NewGuid();
        var coach = Coach.Register(coachUser, "Marta Iglesias", Now);
        var coachVerified = await new Scene(coachUser, coach: coach).Verify(new ManualClock(Now.AddDays(1))).Handle(new VerifyAccountCommand("enlace-bueno"), default);
        Assert.Equal((AccountType.Coach, "Marta Iglesias", Now.AddDays(1)), (coachVerified.Type, coachVerified.Name, coachVerified.VerifiedAt));

        // Volver a verificar no cambia la fecha.
        coach.Verify(Now.AddDays(30));
        club.Verify(Now.AddDays(30));
        Assert.Equal((Now.AddDays(1), Now), (coach.VerifiedAt!.Value, club.VerifiedAt!.Value));
    }

    [Fact]
    public async Task Without_email_configured_the_signup_goes_on_and_the_account_is_told_later()
    {
        var userId = Guid.NewGuid();
        var scene = new Scene(userId, player: Player.Register(userId, "Pelayo Ruiz", Position.Forward, null, Now));
        var sender = scene.Sender(new FakeOutbox(available: false), new ManualClock(Now));

        Assert.Equal(VerificationEmailResult.Unavailable, (await sender.SendAsync(userId, default)).Result);
        await Assert.ThrowsAsync<ServiceUnavailableException>(() =>
            new ResendVerificationHandler(scene.User, sender).Handle(new ResendVerificationCommand(), default));
    }

    [Fact]
    public void The_link_lasts_a_week_and_is_checked_before_reaching_the_account()
    {
        Assert.Equal(TimeSpan.FromDays(7), AccountVerificationPolicy.LinkLifetime);
        Assert.Equal(TimeSpan.FromDays(7), new TercerTiempo.Infrastructure.Identity.VerificationLinkTokenOptions().TokenLifespan);
        Assert.False(new VerifyAccountValidator().Validate(new VerifyAccountCommand("")).IsValid);
        Assert.False(new VerifyAccountValidator().Validate(new VerifyAccountCommand(new string('a', 2000))).IsValid);
    }

    private sealed class Scene(Guid userId, Player? player = null, Coach? coach = null, Club? club = null)
    {
        public int Saves { get; private set; }

        public ICurrentUser User { get; } = Stub<ICurrentUser>((method, _) => method switch
        {
            "get_UserId" => userId,
            "get_IsAuthenticated" => true,
            _ => null,
        });

        private IIdentityService Identity => Stub<IIdentityService>((method, args) => method switch
        {
            nameof(IIdentityService.CreateVerificationLinkAsync) =>
                Task.FromResult<VerificationLinkTicket?>(new VerificationLinkTicket(userId, "pelayo@example.com", "enlace-bueno")),
            nameof(IIdentityService.ConfirmVerificationLinkAsync) => Task.FromResult<Guid?>((string)args![0]! == "enlace-bueno" ? userId : null),
            _ => throw new NotSupportedException(method),
        });

        private IPlayerStore Players => Stub<IPlayerStore>((method, args) => method == nameof(IPlayerStore.GetByUserIdAsync)
            ? Task.FromResult((Guid)args![0]! == userId ? player : null)
            : throw new NotSupportedException(method));

        private ICoachStore Coaches => Stub<ICoachStore>((method, args) => method == nameof(ICoachStore.GetByUserIdAsync)
            ? Task.FromResult((Guid)args![0]! == userId ? coach : null)
            : throw new NotSupportedException(method));

        private IClubStore Clubs => Stub<IClubStore>((method, args) => method == nameof(IClubStore.GetByUserIdAsync)
            ? Task.FromResult((Guid)args![0]! == userId ? club : null)
            : throw new NotSupportedException(method));

        public AccountVerificationSender Sender(IEmailOutbox outbox, TimeProvider clock) =>
            new(Identity, Players, Coaches, Clubs, outbox, new VerificationLinkLimiter(clock), NullLogger<AccountVerificationSender>.Instance);

        public VerifyAccountHandler Verify(TimeProvider clock) => new(
            Identity, Players, Coaches, Clubs,
            Stub<IUnitOfWork>((_, _) => Task.FromResult(++Saves)),
            clock, NullLogger<VerifyAccountHandler>.Instance);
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

    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    private static T Stub<T>(Func<string, object?[]?, object?> call) where T : class
    {
        var stub = DispatchProxy.Create<T, PlayerInvitationTests.StoreProxy>();
        ((PlayerInvitationTests.StoreProxy)(object)stub).Call = call;
        return stub;
    }
}

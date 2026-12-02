using System.Buffers.Text;
using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Abstractions.Push;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Push;
using TercerTiempo.Domain.Alerts;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Push;

namespace TercerTiempo.Application.Tests;

// Notificaciones push de los avisos: suscripciones de cada navegador, lo que se enseña en la pantalla de bloqueo, los
// servicios admitidos y el reparto de cada aviso nuevo a los dispositivos de su destinatario.
public class PushNotificationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
    private const string Endpoint = "https://fcm.googleapis.com/fcm/send/abcDEF123:APA91b";

    private static string PublicKey()
    {
        using var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var q = ecdh.ExportParameters(false).Q;
        return Base64Url.EncodeToString([0x04, .. q.X!, .. q.Y!]);
    }

    private static string Secret() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16));

    // Por defecto, activado hace días: los recién activados tienen su propia regla (IsNew).
    private static PushDevice Device(Guid userId, string endpoint = Endpoint, string? auth = null, DateTimeOffset? since = null) =>
        PushDevice.Subscribe(userId, endpoint, PublicKey(), auth ?? Secret(), "Chrome en Windows", since ?? Now.AddDays(-3));

    [Fact]
    public void A_subscription_needs_an_https_address_and_the_browser_keys()
    {
        var user = Guid.NewGuid();
        Assert.Equal(ErrorCode.PushSubscriptionInvalid,
            Assert.Throws<DomainException>(() => PushDevice.Subscribe(user, "http://fcm.googleapis.com/x", PublicKey(), Secret(), null, Now)).Code);
        Assert.Equal(ErrorCode.PushSubscriptionInvalid,
            Assert.Throws<DomainException>(() => PushDevice.Subscribe(user, Endpoint, Secret(), Secret(), null, Now)).Code);
        Assert.Equal(ErrorCode.PushSubscriptionInvalid,
            Assert.Throws<DomainException>(() => PushDevice.Subscribe(user, Endpoint, PublicKey(), PublicKey(), null, Now)).Code);

        var device = PushDevice.Subscribe(user, Endpoint, PublicKey() + "=", Secret(), "  Safari\u0007 en iPhone ", Now);
        Assert.Equal("Safari en iPhone", device.Label);
        Assert.DoesNotContain("=", device.P256dh);
        Assert.Equal("Navegador", PushDevice.Subscribe(user, Endpoint, PublicKey(), Secret(), null, Now).Label);
    }

    [Fact]
    public void Only_the_browser_knows_the_secret_of_its_subscription()
    {
        var secret = Secret();
        var device = Device(Guid.NewGuid(), auth: secret);

        Assert.True(device.HasSecret(secret));
        Assert.True(device.HasSecret(secret + "=="));
        Assert.False(device.HasSecret(Secret()));
        Assert.False(device.HasSecret(null));
    }

    [Fact]
    public void Another_account_taking_the_browser_counts_as_a_new_device()
    {
        var first = Guid.NewGuid();
        var device = Device(first, since: Now);
        device.Delivered(Now);
        var later = Now.AddDays(3);

        device.Relink(first, PublicKey(), Secret(), null, later);
        Assert.Equal(Now, device.CreatedAt);
        Assert.Equal("Chrome en Windows", device.Label);

        var second = Guid.NewGuid();
        device.Relink(second, PublicKey(), Secret(), "Chrome en Android", later);
        Assert.Equal(second, device.UserId);
        Assert.Equal(later, device.CreatedAt);
        Assert.Null(device.LastPushAt);
    }

    [Fact]
    public void Five_rejections_in_a_row_give_the_device_up()
    {
        var device = Device(Guid.NewGuid());
        for (var i = 1; i < PushDevice.MaxFailures; i++) Assert.False(device.Rejected());
        device.Delivered(Now);
        for (var i = 1; i < PushDevice.MaxFailures; i++) Assert.False(device.Rejected());
        Assert.True(device.Rejected());
    }

    [Fact]
    public void Muted_kinds_still_reach_the_bell_but_not_the_phone()
    {
        var settings = PushSettings.For(Guid.NewGuid());
        Assert.True(settings.Wants(AlertKind.MatchCallUp));

        settings.Set(AlertKind.MatchNotCalledUp, false);
        settings.Set(AlertKind.TrainingCall, false);
        settings.Set(AlertKind.TrainingCall, false);
        Assert.Equal("MatchNotCalledUp,TrainingCall", settings.MutedKinds);
        Assert.False(settings.Wants(AlertKind.TrainingCall));
        Assert.True(settings.Wants(AlertKind.MatchCallUp));

        settings.Set(AlertKind.TrainingCall, true);
        Assert.Equal("MatchNotCalledUp", settings.MutedKinds);
        Assert.Equal(ErrorCode.PushKindInvalid, Assert.Throws<DomainException>(() => settings.Set((AlertKind)99, false)).Code);
    }

    [Fact]
    public void The_lock_screen_shows_neither_health_nor_what_the_player_tells_about_himself()
    {
        var squad = Guid.NewGuid();
        var injury = Alert.ForCoach(Guid.NewGuid(), AlertKind.InjuryProposal, "injury-proposal:1", "Pelayo Suárez: posible lesión",
            "La crónica del partido Vallobín - Covadonga (29/11) cuenta que se lesionó: «se retiró con molestias en el tobillo».",
            $"/plantillas/{squad}#lesiones", null, Now);
        var absence = Alert.ForClub(Guid.NewGuid(), AlertKind.TrainingAbsence, "training-absence:1:639000000000000000", "Pelayo Suárez falta al entrenamiento",
            "Pelayo Suárez avisa de que no va al entrenamiento del 03/12 19:00 (Táctica) de Vallobín. Motivo: tengo gripe.", "/plantillas/x/agenda", null, Now);
        var callUp = Alert.ForPlayer(Guid.NewGuid(), AlertKind.MatchCallUp, "callup:m:p:639000000000000001", "Convocado: Vallobín - Covadonga",
            "Te han convocado. Firma la convocatoria.", null, null, Now);

        var injuryPush = PushContent.For(injury);
        Assert.DoesNotContain("Pelayo", injuryPush.Title + injuryPush.Body);
        Assert.DoesNotContain("tobillo", injuryPush.Body);
        Assert.Equal($"/plantillas/{squad}#lesiones", injuryPush.Url);
        Assert.Equal(injury.Id, injuryPush.AlertId);

        var absencePush = PushContent.For(absence);
        Assert.DoesNotContain("gripe", absencePush.Body);
        Assert.Equal("training-absence:1", absencePush.Tag);

        var callUpPush = PushContent.For(callUp);
        Assert.Equal(callUp.Message, callUpPush.Body);
        Assert.Equal("/", callUpPush.Url);
        Assert.Equal("callup:m:p", callUpPush.Tag);
    }

    [Theory]
    [InlineData("https://fcm.googleapis.com/fcm/send/x", true)]
    [InlineData("https://updates.push.services.mozilla.com/wpush/v2/x", true)]
    [InlineData("https://web.push.apple.com/QK1", true)]
    [InlineData("https://wns2-par02p.notify.windows.com/w/?token=x", true)]
    [InlineData("https://notfcm.googleapis.com/x", false)]
    [InlineData("https://fcm.googleapis.com.example.org/x", false)]
    [InlineData("https://192.168.1.10/push", false)]
    [InlineData("https://localhost/push", false)]
    public void Only_the_push_services_of_the_browsers_are_allowed(string endpoint, bool allowed) =>
        Assert.Equal(allowed, new PushOptions().IsAllowedHost(endpoint));

    // Las claves VAPID nunca están en el repositorio: ningún appsettings las trae y en Docker salen del .env del entorno.
    [Theory]
    [InlineData("Development")]
    [InlineData("FakeDatos")]
    [InlineData("Pilot")]
    [InlineData("Production")]
    public void The_vapid_keys_never_live_in_the_repository(string environment)
    {
        var api = ApiFolder();
        var push = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(api, "appsettings.json"))
            .AddJsonFile(Path.Combine(api, $"appsettings.{environment}.json"))
            .Build().GetSection(PushOptions.SectionName).Get<PushOptions>()!;

        Assert.Equal("", push.PublicKey);
        Assert.Equal("", push.PrivateKey);
        var compose = File.ReadAllText(Path.Combine(api, "..", "..", "compose.yaml"));
        Assert.Contains("WebPush__PublicKey: \"${TT_VAPID_PUBLIC_KEY:-}\"", compose);
        Assert.Contains("WebPush__PrivateKey: \"${TT_VAPID_PRIVATE_KEY:-}\"", compose);
    }

    private static string ApiFolder()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var candidate = Path.Combine(folder.FullName, "src", "TercerTiempo.Api");
            if (File.Exists(Path.Combine(candidate, "appsettings.json"))) return candidate;
        }
        throw new DirectoryNotFoundException("No se encuentra src/TercerTiempo.Api subiendo desde la carpeta de los tests.");
    }

    [Fact]
    public void Each_account_type_chooses_among_the_alerts_it_can_get()
    {
        Assert.Contains(PushKinds.For(AccountType.Player), k => k.Kind == AlertKind.MatchCallUp);
        Assert.DoesNotContain(PushKinds.For(AccountType.Player), k => k.Kind == AlertKind.TrainingAbsence);
        Assert.Contains(PushKinds.For(AccountType.Coach), k => k.Kind == AlertKind.InjuryProposal);
        Assert.DoesNotContain(PushKinds.For(AccountType.Coach), k => k.Kind == AlertKind.PassRequest);
        Assert.Contains(PushKinds.For(AccountType.Club), k => k.Kind == AlertKind.PassRequest);
        Assert.Empty(PushKinds.For(null));
        // Todos los tipos de aviso llegan a alguna cuenta.
        var all = new[] { AccountType.Player, AccountType.Coach, AccountType.Club }.SelectMany(t => PushKinds.For(t)).Select(k => k.Kind).ToHashSet();
        Assert.All(Enum.GetValues<AlertKind>(), kind => Assert.Contains(kind, all));
    }

    [Fact]
    public async Task Each_new_alert_goes_once_to_the_devices_of_its_recipient()
    {
        var world = new World();
        var player = Guid.NewGuid();
        var user = world.Account(player);
        var phone = world.AddDevice(user, "https://fcm.googleapis.com/fcm/send/phone");
        var laptop = world.AddDevice(user, "https://updates.push.services.mozilla.com/wpush/v2/laptop");
        var alert = world.Raise(Alert.ForPlayer(player, AlertKind.MatchCallUp, "callup:m:p:1", "Convocado", "Firma la convocatoria.", "/mis-convocatorias", null, Now));

        var result = await world.Dispatch();
        var again = await world.Dispatch();

        Assert.Equal(1, result.Alerts);
        Assert.Equal(2, result.Delivered);
        Assert.Equal(0, again.Alerts);
        Assert.Equal(2, world.Sender.Sent.Count);
        Assert.All(world.Sender.Sent, s => Assert.Equal(alert.Id, s.Message.AlertId));
        Assert.Equal(Now, phone.LastPushAt);
        Assert.Equal(Now, laptop.LastPushAt);
    }

    [Fact]
    public async Task Muted_seen_and_old_alerts_do_not_go_out()
    {
        var world = new World();
        var player = Guid.NewGuid();
        var user = world.Account(player);
        world.AddDevice(user, Endpoint);
        var settings = PushSettings.For(user);
        settings.Set(AlertKind.MatchNotCalledUp, false);
        world.Settings.Add(settings);

        world.Raise(Alert.ForPlayer(player, AlertKind.MatchNotCalledUp, "no:1", "No convocado", "Esta vez no.", null, null, Now));
        var seen = world.Raise(Alert.ForPlayer(player, AlertKind.TrainingCall, "training:1", "Entrenamiento", "Martes.", null, null, Now));
        seen.MarkSeen(Now);
        world.Raise(Alert.ForPlayer(player, AlertKind.TrainingCall, "training:2", "Entrenamiento", "Jueves.", null, null, Now.AddHours(-13)));

        var result = await world.Dispatch();

        Assert.Empty(world.Sender.Sent);
        Assert.Equal(1, result.Alerts);
        Assert.Equal(2, result.Skipped);
        Assert.All(world.Queue.Alerts, a => Assert.NotNull(a.PushedAt));
    }

    [Fact]
    public async Task A_subscription_that_no_longer_exists_is_removed_and_a_passing_failure_is_retried()
    {
        var world = new World();
        var player = Guid.NewGuid();
        var user = world.Account(player);
        var gone = world.AddDevice(user, "https://fcm.googleapis.com/fcm/send/gone");
        var flaky = world.AddDevice(user, "https://fcm.googleapis.com/fcm/send/flaky");
        world.Sender.Answers[gone.Endpoint] = new Queue<PushDelivery>([PushDelivery.Gone]);
        world.Sender.Answers[flaky.Endpoint] = new Queue<PushDelivery>([PushDelivery.Retry, PushDelivery.Delivered]);
        world.Raise(Alert.ForPlayer(player, AlertKind.TrainingCall, "training:1", "Entrenamiento", "Martes.", null, null, Now));

        var result = await world.Dispatch();

        Assert.Equal(1, result.Removed);
        Assert.Equal(1, result.Delivered);
        Assert.DoesNotContain(gone, world.Devices.All);
        Assert.Contains(flaky, world.Devices.All);
        Assert.Equal(3, world.Sender.Sent.Count);
    }

    [Fact]
    public async Task A_device_just_activated_is_kept_while_its_service_does_not_know_it_yet()
    {
        var world = new World();
        var player = Guid.NewGuid();
        var user = world.Account(player);
        var late = world.AddDevice(user, "https://fcm.googleapis.com/fcm/send/late", since: Now.AddSeconds(-2));
        var unknown = world.AddDevice(user, "https://fcm.googleapis.com/fcm/send/unknown", since: Now.AddSeconds(-30));
        world.Sender.Answers[late.Endpoint] = new Queue<PushDelivery>([PushDelivery.Gone, PushDelivery.Delivered]);
        world.Sender.Answers[unknown.Endpoint] = new Queue<PushDelivery>([PushDelivery.Gone, PushDelivery.Gone, PushDelivery.Gone]);
        world.Raise(Alert.ForPlayer(player, AlertKind.TrainingCall, "training:1", "Entrenamiento", "Martes.", null, null, Now));

        var result = await world.Dispatch();

        Assert.Equal(1, result.Delivered);
        Assert.Equal(0, result.Removed);
        Assert.Contains(late, world.Devices.All);
        Assert.Contains(unknown, world.Devices.All);
        Assert.Equal(5, world.Sender.Sent.Count);
        Assert.True(late.IsNew(Now));
        Assert.False(late.IsNew(Now.AddMinutes(3)));
    }

    [Fact]
    public async Task The_test_notification_retries_a_device_just_activated_and_removes_one_that_no_longer_exists()
    {
        var world = new World();
        var user = new User(Guid.NewGuid(), AccountType.Player);
        var fresh = world.AddDevice(user.Id, "https://fcm.googleapis.com/fcm/send/fresh", since: Now.AddSeconds(-1));
        var old = world.AddDevice(user.Id, "https://fcm.googleapis.com/fcm/send/old");
        world.Sender.Answers[fresh.Endpoint] = new Queue<PushDelivery>([PushDelivery.Gone, PushDelivery.Delivered]);
        world.Sender.Answers[old.Endpoint] = new Queue<PushDelivery>([PushDelivery.Gone]);

        Assert.Equal(new PushTestDto(true, false), await world.Test(user, fresh.Endpoint));
        Assert.Equal(new PushTestDto(false, true), await world.Test(user, old.Endpoint));
        Assert.Contains(fresh, world.Devices.All);
        Assert.DoesNotContain(old, world.Devices.All);
        Assert.Equal(Now, fresh.LastPushAt);
    }

    [Fact]
    public async Task Without_vapid_keys_nothing_goes_out_and_nothing_piles_up()
    {
        var world = new World();
        world.Sender.Configured = false;
        var player = Guid.NewGuid();
        world.AddDevice(world.Account(player), Endpoint);
        world.Raise(Alert.ForPlayer(player, AlertKind.TrainingCall, "training:1", "Entrenamiento", "Martes.", null, null, Now));

        var result = await world.Dispatch();

        Assert.Empty(world.Sender.Sent);
        Assert.Equal(1, result.Skipped);
        Assert.All(world.Queue.Alerts, a => Assert.NotNull(a.PushedAt));
    }

    [Fact]
    public async Task Subscribing_only_to_allowed_services_and_never_taking_a_subscription_without_its_secret()
    {
        var world = new World();
        var user = Guid.NewGuid();
        var current = new User(user, AccountType.Player);

        await Assert.ThrowsAsync<DomainException>(() => world.Subscribe(current, "https://push.example.org/x", Secret()));

        var secret = Secret();
        var settings = await world.Subscribe(current, Endpoint, secret);
        Assert.Single(settings.Devices);
        Assert.Equal(PushKinds.For(AccountType.Player).Count, settings.Kinds.Count);

        var thief = new User(Guid.NewGuid(), AccountType.Player);
        var error = await Assert.ThrowsAsync<DomainException>(() => world.Subscribe(thief, Endpoint, Secret()));
        Assert.Equal(ErrorCode.PushSubscriptionInvalid, error.Code);

        // El mismo navegador, con su secreto, pasa a la otra cuenta.
        await world.Subscribe(thief, Endpoint, secret);
        Assert.Equal(thief.UserId, Assert.Single(world.Devices.All).UserId);
    }

    [Fact]
    public async Task Entering_with_another_account_releases_the_browser_of_the_previous_one()
    {
        var world = new World();
        var previous = Guid.NewGuid();
        var secret = Secret();
        var device = world.AddDevice(previous, Endpoint, secret);
        var check = new CheckPushDeviceHandler(new User(Guid.NewGuid(), AccountType.Coach), world.Devices, world.UnitOfWork);

        Assert.Equal(PushDeviceState.Unknown, (await check.Handle(new CheckPushDeviceCommand(Endpoint, Secret()), default)).State);
        Assert.Contains(device, world.Devices.All);
        Assert.Equal(PushDeviceState.Released, (await check.Handle(new CheckPushDeviceCommand(Endpoint, secret), default)).State);
        Assert.Empty(world.Devices.All);

        var mine = world.AddDevice(previous, Endpoint, secret);
        var own = new CheckPushDeviceHandler(new User(previous, AccountType.Player), world.Devices, world.UnitOfWork);
        var result = await own.Handle(new CheckPushDeviceCommand(Endpoint, secret), default);
        Assert.Equal(PushDeviceState.Mine, result.State);
        Assert.Equal(mine.Id, result.DeviceId);
    }

    [Fact]
    public async Task Leaving_unsubscribes_with_the_secret_and_the_administrator_has_no_notifications()
    {
        var world = new World();
        var secret = Secret();
        world.AddDevice(Guid.NewGuid(), Endpoint, secret);
        var unsubscribe = new UnsubscribePushHandler(world.Devices, world.UnitOfWork);

        Assert.False(await unsubscribe.Handle(new UnsubscribePushCommand(Endpoint, Secret()), default));
        Assert.True(await unsubscribe.Handle(new UnsubscribePushCommand(Endpoint, secret), default));
        Assert.Empty(world.Devices.All);

        var admin = new User(Guid.NewGuid(), null, Admin: true);
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            new GetPushSettingsHandler(admin, world.Devices, world.Settings, world.Sender, Options.Create(new PushOptions())).Handle(new GetPushSettingsQuery(), default));
    }

    private sealed record User(Guid Id, AccountType? Type, bool Admin = false) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public Guid? UserId => Id;
        public AccountType? AccountType => Type;
        public Guid? PlayerId => null;
        public Guid? CoachId => null;
        public Guid? ClubId => null;
        public bool IsAdmin => Admin;
    }

    private sealed class World
    {
        public FakeDevices Devices { get; } = new();
        public FakeSettings Settings { get; } = new();
        public FakeQueue Queue { get; } = new();
        public FakeSender Sender { get; } = new();
        public FakeUnitOfWork UnitOfWork { get; } = new();
        public FixedClock Clock { get; } = new(Now);

        public Guid Account(Guid profileId)
        {
            var user = Guid.NewGuid();
            Devices.Owners[profileId] = user;
            return user;
        }

        public PushDevice AddDevice(Guid userId, string endpoint, string? auth = null, DateTimeOffset? since = null)
        {
            var device = Device(userId, endpoint, auth, since);
            Devices.Add(device);
            return device;
        }

        public Task<PushTestDto> Test(ICurrentUser user, string endpoint) =>
            new SendTestPushHandler(user, Devices, Sender, UnitOfWork, Clock, NullLogger<SendTestPushHandler>.Instance)
                .Handle(new SendTestPushCommand(endpoint), default);

        public Alert Raise(Alert alert)
        {
            Queue.Alerts.Add(alert);
            return alert;
        }

        public Task<PushDispatchResult> Dispatch() =>
            new DispatchPushesHandler(Queue, Devices, Settings, Sender, UnitOfWork, Options.Create(new PushOptions()), Clock, NullLogger<DispatchPushesHandler>.Instance)
                .Handle(new DispatchPushesCommand(), default);

        public Task<PushSettingsDto> Subscribe(ICurrentUser user, string endpoint, string auth) =>
            new SubscribePushHandler(user, Devices, Settings, Sender, Options.Create(new PushOptions()), UnitOfWork, Clock)
                .Handle(new SubscribePushCommand(endpoint, PublicKey(), auth, "Chrome en Windows"), default);
    }

    private sealed class FakeDevices : IPushDeviceStore
    {
        public List<PushDevice> All { get; } = [];
        // Perfil (club, jugador o técnico) → su cuenta.
        public Dictionary<Guid, Guid> Owners { get; } = [];

        public Task<PushDevice?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(All.FirstOrDefault(d => d.Id == id));

        public Task<PushDevice?> GetByEndpointAsync(string endpoint, CancellationToken cancellationToken = default) =>
            Task.FromResult(All.FirstOrDefault(d => d.Endpoint == endpoint));

        public Task<IReadOnlyList<PushDevice>> GetByUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<PushDevice>>(All.Where(d => d.UserId == userId).ToList());

        public Task<IReadOnlyList<PushDevice>> GetForRecipientAsync(Guid? clubId, Guid? playerId, Guid? coachId, CancellationToken cancellationToken = default)
        {
            var profile = clubId ?? playerId ?? coachId;
            return Task.FromResult<IReadOnlyList<PushDevice>>(
                profile is { } id && Owners.TryGetValue(id, out var user) ? All.Where(d => d.UserId == user).ToList() : []);
        }

        public void Add(PushDevice device) => All.Add(device);

        public void Remove(PushDevice device) => All.Remove(device);
    }

    private sealed class FakeSettings : IPushSettingsStore
    {
        private readonly List<PushSettings> _all = [];

        public Task<PushSettings?> GetByUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_all.FirstOrDefault(s => s.UserId == userId));

        public void Add(PushSettings settings) => _all.Add(settings);
    }

    // Los avisos en memoria; marcar como mandado cambia el aviso como lo haría la base.
    private sealed class FakeQueue : IPushQueue
    {
        private static readonly System.Reflection.PropertyInfo Pushed = typeof(Alert).GetProperty(nameof(Alert.PushedAt))!;

        public List<Alert> Alerts { get; } = [];

        public Task<IReadOnlyList<Alert>> GetPendingAsync(DateTimeOffset since, int take, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Alert>>(Alerts
                .Where(a => a.PushedAt == null && a.SeenAt == null && a.ResolvedAt == null && a.CreatedAt >= since)
                .OrderBy(a => a.CreatedAt).Take(take).ToList());

        public Task<bool> ClaimAsync(Guid alertId, DateTimeOffset now, CancellationToken cancellationToken = default)
        {
            var alert = Alerts.FirstOrDefault(a => a.Id == alertId && a.PushedAt == null);
            if (alert is null) return Task.FromResult(false);
            Pushed.SetValue(alert, now);
            return Task.FromResult(true);
        }

        public Task<int> SkipStaleAsync(DateTimeOffset before, DateTimeOffset now, CancellationToken cancellationToken = default)
        {
            var stale = Alerts.Where(a => a.PushedAt == null && (a.CreatedAt < before || a.SeenAt != null || a.ResolvedAt != null)).ToList();
            foreach (var alert in stale) Pushed.SetValue(alert, now);
            return Task.FromResult(stale.Count);
        }
    }

    private sealed class FakeSender : IPushSender
    {
        public bool Configured { get; set; } = true;
        public bool IsConfigured => Configured;
        public List<(PushDevice Device, PushMessage Message)> Sent { get; } = [];
        public Dictionary<string, Queue<PushDelivery>> Answers { get; } = [];

        public Task<PushDelivery> SendAsync(PushDevice device, PushMessage message, CancellationToken cancellationToken = default)
        {
            Sent.Add((device, message));
            return Task.FromResult(Answers.TryGetValue(device.Endpoint, out var answers) && answers.Count > 0 ? answers.Dequeue() : PushDelivery.Delivered);
        }
    }

    private sealed class FakeUnitOfWork : IUnitOfWork
    {
        public int Saves { get; private set; }

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(++Saves);
    }

    // El reloj de la prueba: la espera entre reintentos no espera de verdad.
    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            base.CreateTimer(callback, state, TimeSpan.Zero, Timeout.InfiniteTimeSpan);
    }
}

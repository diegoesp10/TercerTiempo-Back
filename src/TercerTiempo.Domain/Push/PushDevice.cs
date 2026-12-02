using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;

namespace TercerTiempo.Domain.Push;

// Un navegador (del móvil o del ordenador) que recibe como notificaciones push los avisos de una cuenta. La dirección la da
// el servicio push del propio navegador (Google, Mozilla, Apple o Microsoft) y las dos claves cifran cada mensaje para que
// solo ese navegador pueda leerlo. Cada navegador recibe los de una sola cuenta: la última que los activó en él.
public sealed class PushDevice : AggregateRoot
{
    public const int MaxEndpointLength = 1000;
    public const int MaxLabelLength = 80;
    // Envíos seguidos que su servicio rechaza sin decir que la suscripción haya caducado: a la quinta se da por perdida.
    public const int MaxFailures = 5;

    private const int PublicKeyBytes = 65;
    private const int SecretBytes = 16;
    private static readonly TimeSpan NewDeviceGrace = TimeSpan.FromMinutes(2);

    public Guid UserId { get; private set; }
    public string Endpoint { get; private set; } = string.Empty;
    // Clave pública del navegador (P-256 sin comprimir) y secreto de la suscripción, en base64url sin relleno.
    public string P256dh { get; private set; } = string.Empty;
    public string Auth { get; private set; } = string.Empty;
    // Para reconocerlo en la lista de la cuenta: «Chrome en Windows», «Safari en iPhone»...
    public string Label { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; private set; }
    // Última notificación que aceptó su servicio push.
    public DateTimeOffset? LastPushAt { get; private set; }
    public int Failures { get; private set; }

    private PushDevice() { }

    public static PushDevice Subscribe(Guid userId, string endpoint, string p256dh, string auth, string? label, DateTimeOffset now) =>
        new()
        {
            Id = NewId(),
            UserId = Guard.NotEmpty(userId, nameof(userId)),
            Endpoint = ValidEndpoint(endpoint),
            P256dh = ValidKey(p256dh, PublicKeyBytes),
            Auth = ValidKey(auth, SecretBytes),
            Label = CleanLabel(label),
            CreatedAt = now,
        };

    // La misma suscripción se activa otra vez, quizá con otra cuenta (el navegador es de quien las activó la última vez):
    // para una cuenta nueva cuenta como un dispositivo nuevo.
    public void Relink(Guid userId, string p256dh, string auth, string? label, DateTimeOffset now)
    {
        if (userId != UserId)
        {
            UserId = Guard.NotEmpty(userId, nameof(userId));
            CreatedAt = now;
            LastPushAt = null;
        }

        P256dh = ValidKey(p256dh, PublicKeyBytes);
        Auth = ValidKey(auth, SecretBytes);
        Label = CleanLabel(label ?? Label);
        Failures = 0;
    }

    // El navegador cambió la suscripción por su cuenta: otra dirección y otras claves para la misma cuenta.
    public void Renew(string endpoint, string p256dh, string auth)
    {
        Endpoint = ValidEndpoint(endpoint);
        P256dh = ValidKey(p256dh, PublicKeyBytes);
        Auth = ValidKey(auth, SecretBytes);
        Failures = 0;
    }

    // Prueba de que una petición sin sesión viene de este navegador: el secreto solo lo conocen él y el servidor.
    public bool HasSecret(string? auth) =>
        auth is not null && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Auth), Encoding.ASCII.GetBytes(auth.Trim().TrimEnd('=')));

    public void Delivered(DateTimeOffset now)
    {
        LastPushAt = now;
        Failures = 0;
    }

    // Un rechazo más; true si ya son demasiados y hay que quitarlo.
    public bool Rejected() => ++Failures >= MaxFailures;

    // Recién activado. La primera suscripción de un navegador tarda unos segundos en existir para su servicio push (Google
    // contesta 404 a lo que se le manda nada más crearla): mientras, que no exista no es motivo para quitarlo.
    public bool IsNew(DateTimeOffset now) => now - CreatedAt < NewDeviceGrace;

    public static string ValidEndpoint(string? endpoint)
    {
        var text = endpoint?.Trim() ?? "";
        if (text.Length is 0 or > MaxEndpointLength
            || !Uri.TryCreate(text, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(uri.UserInfo))
            throw new DomainException(ErrorCode.PushSubscriptionInvalid);
        return text;
    }

    private static string ValidKey(string? value, int bytes)
    {
        var text = value?.Trim().TrimEnd('=') ?? "";
        if (text.Length is 0 or > 200 || !Base64Url.IsValid(text, out var length) || length != bytes)
            throw new DomainException(ErrorCode.PushSubscriptionInvalid);
        // La clave del navegador es un punto de la curva sin comprimir: empieza por 0x04.
        if (bytes == PublicKeyBytes && Base64Url.DecodeFromChars(text)[0] != 0x04)
            throw new DomainException(ErrorCode.PushSubscriptionInvalid);
        return text;
    }

    private static string CleanLabel(string? label)
    {
        var text = new string((label ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (text.Length == 0) return "Navegador";
        return text.Length > MaxLabelLength ? text[..MaxLabelLength].TrimEnd() : text;
    }
}

// Lo que una cuenta quiere recibir como notificación push: todos sus avisos menos los tipos que silencie. Lo silenciado
// sigue llegando a la campanita; solo deja de sonar en el móvil y en el ordenador.
public sealed class PushSettings : AggregateRoot
{
    public const int MaxMutedLength = 600;

    public Guid UserId { get; private set; }
    // Tipos de aviso silenciados por su nombre (no por su número), separados por comas.
    public string MutedKinds { get; private set; } = string.Empty;

    private PushSettings() { }

    public static PushSettings For(Guid userId) => new() { Id = NewId(), UserId = Guard.NotEmpty(userId, nameof(userId)) };

    public IReadOnlySet<Alerts.AlertKind> Muted =>
        MutedKinds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(name => Enum.TryParse<Alerts.AlertKind>(name, out var kind) && Enum.IsDefined(kind) ? kind : (Alerts.AlertKind?)null)
            .OfType<Alerts.AlertKind>()
            .ToHashSet();

    public bool Wants(Alerts.AlertKind kind) => !Muted.Contains(kind);

    public void Set(Alerts.AlertKind kind, bool enabled)
    {
        if (!Enum.IsDefined(kind)) throw new DomainException(ErrorCode.PushKindInvalid);
        var muted = Muted.ToHashSet();
        if (enabled) muted.Remove(kind);
        else muted.Add(kind);
        MutedKinds = string.Join(',', muted.OrderBy(k => (int)k).Select(k => k.ToString()));
    }
}

public interface IPushDeviceStore
{
    Task<PushDevice?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<PushDevice?> GetByEndpointAsync(string endpoint, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PushDevice>> GetByUserAsync(Guid userId, CancellationToken cancellationToken = default);

    // Los del destinatario de un aviso: la cuenta del club, del jugador o del técnico (solo uno de los tres), con seguimiento.
    Task<IReadOnlyList<PushDevice>> GetForRecipientAsync(Guid? clubId, Guid? playerId, Guid? coachId, CancellationToken cancellationToken = default);
    void Add(PushDevice device);
    void Remove(PushDevice device);
}

public interface IPushSettingsStore
{
    Task<PushSettings?> GetByUserAsync(Guid userId, CancellationToken cancellationToken = default);
    void Add(PushSettings settings);
}

// Los avisos de la campanita que quedan por mandar como notificación push.
public interface IPushQueue
{
    // Sin mandar, sin ver ni resolver y creados desde esa hora, del más antiguo al más reciente (solo para leer).
    Task<IReadOnlyList<Alerts.Alert>> GetPendingAsync(DateTimeOffset since, int take, CancellationToken cancellationToken = default);

    // Se queda con el envío del aviso: true si nadie lo había mandado aún; false si ya lo hizo otro proceso.
    Task<bool> ClaimAsync(Guid alertId, DateTimeOffset now, CancellationToken cancellationToken = default);

    // Da por mandados, sin mandarlos, los que siguen sin mandar desde antes de esa hora (o ya vistos o resueltos).
    Task<int> SkipStaleAsync(DateTimeOffset before, DateTimeOffset now, CancellationToken cancellationToken = default);
}

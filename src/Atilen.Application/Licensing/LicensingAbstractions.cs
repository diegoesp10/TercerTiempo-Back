using Atilen.Application.Abstractions.Identity;
using Atilen.Domain.Clubs;
using Atilen.Domain.Licensing;
using Atilen.Domain.Squads;

namespace Atilen.Application.Licensing;

// Configuración del entorno: qué pasarela se usa y cómo se conecta con Stripe (secretos y URLs de vuelta). Los precios,
// la prueba y el tope de técnicos están en la base de datos (LicensingSettings) y se editan en la administración.
public sealed class LicensingOptions
{
    public const string SectionName = "Licensing";

    public const string MockProvider = "mock";
    public const string StripeProvider = "stripe";

    // «mock» (pago simulado, sin cobro real) o «stripe».
    public string Provider { get; set; } = MockProvider;

    public StripeOptions Stripe { get; set; } = new();

    // Por qué la API no puede arrancar con esta configuración; null si puede. En publicación (`production`) la pasarela
    // tiene que ser Stripe en modo real: con la simulada o con una clave de pruebas, cualquiera contrataría una licencia
    // sin pagar (la página de pago simulada, o las tarjetas de prueba de Stripe).
    public string? Problem(bool production)
    {
        if (Provider is not (MockProvider or StripeProvider))
            return $"Licensing:Provider tiene que ser {MockProvider} o {StripeProvider}, en minúsculas (ahora: «{Provider}»)";
        if (Provider == MockProvider)
            return production ? $"en Production Licensing:Provider tiene que ser {StripeProvider}: con {MockProvider} las licencias se pagan en la página simulada, sin cobro real" : null;

        var key = Stripe.SecretKey?.Trim() ?? "";
        if (key.Length == 0)
            return "falta Licensing:Stripe:SecretKey, la clave secreta de Stripe (TT_STRIPE_SECRET_KEY en .env.production)";
        if (!key.StartsWith("sk_", StringComparison.Ordinal) && !key.StartsWith("rk_", StringComparison.Ordinal))
            return "Licensing:Stripe:SecretKey no es una clave secreta de Stripe (sk_... o, restringida, rk_...)";
        if (production && (key.StartsWith("sk_test_", StringComparison.Ordinal) || key.StartsWith("rk_test_", StringComparison.Ordinal)))
            return "en Production Licensing:Stripe:SecretKey tiene que ser la del modo real (sk_live_... o rk_live_...), no la de pruebas";
        if (!(Stripe.WebhookSecret?.Trim() ?? "").StartsWith("whsec_", StringComparison.Ordinal))
            return "falta Licensing:Stripe:WebhookSecret, el secreto de firma del webhook (whsec_...; TT_STRIPE_WEBHOOK_SECRET en .env.production): sin él se rechazan todos los avisos de Stripe";
        if (!Stripe.SuccessUrl.Contains("{CHECKOUT_SESSION_ID}", StringComparison.Ordinal) || !IsWebUrl(Stripe.SuccessUrl.Replace("{CHECKOUT_SESSION_ID}", "cs", StringComparison.Ordinal)))
            return "Licensing:Stripe:SuccessUrl tiene que ser una dirección http(s) con {CHECKOUT_SESSION_ID} (la vuelta tras pagar)";
        if (!IsWebUrl(Stripe.CancelUrl))
            return "Licensing:Stripe:CancelUrl tiene que ser una dirección http(s)";
        return null;
    }

    private static bool IsWebUrl(string? value) =>
        Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
}

public sealed class StripeOptions
{
    public string SecretKey { get; set; } = string.Empty;

    // Secreto de firma del endpoint de webhooks (whsec_...).
    public string WebhookSecret { get; set; } = string.Empty;

    public string ApiBaseUrl { get; set; } = "https://api.stripe.com/";

    // Versión fija de la API (vacío = la de la cuenta).
    public string ApiVersion { get; set; } = string.Empty;

    // Vuelta al frontal tras pagar; Stripe sustituye {CHECKOUT_SESSION_ID}.
    public string SuccessUrl { get; set; } = "http://localhost:5173/pago/{CHECKOUT_SESSION_ID}";

    public string CancelUrl { get; set; } = "http://localhost:5173/licencias";

    // Segundos de tolerancia del sello de tiempo de la firma del webhook.
    public int WebhookToleranceSeconds { get; set; } = 300;
}

// Alta de una suscripción: la licencia (Item: la de club o la individual) y, solo en la de club, sus técnicos y las
// ampliaciones de espacio que ya tenía pagadas.
public sealed record CheckoutRequest(
    Guid LicenseId,
    LicenseHolder Holder,
    Guid HolderId,
    string HolderName,
    LicenseItem Item,
    BillingInterval Interval,
    int StaffSeats,
    int LicensePriceCents,
    int StaffSeatPriceCents,
    string Currency,
    // Último día ya cubierto (prueba o periodo pagado): el primer cobro es al día siguiente. null = se cobra ya.
    DateOnly? DeferUntil,
    string? CustomerRef,
    int StoragePacks = 0,
    int StoragePackPriceCents = 0)
{
    public int PeriodPriceCents => LicensePriceCents + StaffSeats * StaffSeatPriceCents + StoragePacks * StoragePackPriceCents;
}

// Técnicos de una suscripción en marcha. ChargeNowCents > 0: se añaden y se cobra ya su parte proporcional hasta
// PeriodEnd; 0: el cambio sale en la próxima factura.
public sealed record StaffSeatsChange(Guid LicenseId, string SubscriptionRef, int StaffSeats, int ChargeNowCents, DateOnly PeriodEnd);

// Ampliaciones de espacio de una suscripción en marcha, igual que los técnicos.
public sealed record StoragePacksChange(Guid LicenseId, string SubscriptionRef, int StoragePacks, int ChargeNowCents, DateOnly PeriodEnd);

// Último cambio a mitad de periodo de una suscripción (metadata «last_change»): dice si una factura «subscription_update»
// es de técnicos o de espacio. Sin él (suscripciones de antes), técnicos.
public static class SubscriptionChanges
{
    public const string StaffSeats = "staff_seats";
    public const string StoragePacks = "storage_packs";
}

public sealed record CheckoutSession(string SessionId, string Url);

// Estado de una sesión de pago en la pasarela. PeriodEnd: último día pagado si ya se ha cobrado algo.
public sealed record CheckoutResult(bool Completed, string? SubscriptionRef, string? CustomerRef, DateOnly? PeriodEnd);

// Avisos de la pasarela (webhooks) que cambian una licencia.
public abstract record LicenseWebhookEvent;

public sealed record CheckoutCompletedEvent(string SessionId) : LicenseWebhookEvent;

// Factura cobrada de una suscripción: alta (BillingReason «subscription_create»), técnicos o espacio añadidos a mitad de
// periodo («subscription_update», con Change) o renovación.
public sealed record InvoicePaidEvent(
    string InvoiceId,
    string SubscriptionRef,
    Guid? LicenseId,
    string BillingReason,
    int AmountCents,
    string Currency,
    DateOnly PeriodEnd,
    string? Change = null) : LicenseWebhookEvent;

// Cobro rechazado de una factura de la suscripción; la pasarela lo reintentará hasta NextAttemptAt (null = ya no).
public sealed record InvoicePaymentFailedEvent(
    string InvoiceId,
    string SubscriptionRef,
    Guid? LicenseId,
    int AmountCents,
    string Currency,
    int AttemptCount,
    DateTimeOffset? NextAttemptAt,
    string Reason,
    string BillingReason = "subscription_cycle",
    string? Change = null) : LicenseWebhookEvent;

public sealed record SubscriptionEndedEvent(string SubscriptionRef) : LicenseWebhookEvent;

// Aviso recibido y con la firma comprobada: se guarda en la cola de eventos y se aplica después.
public sealed record ReceivedWebhook(string ExternalId, string Type);

// Pasarela de pago de las licencias: suscripciones mensuales o anuales con la licencia (la de club, con las licencias de
// técnico aparte por cantidad, o la individual de un jugador o un entrenador). La simulada confirma todo con un clic y cobra las renovaciones con un trabajo en
// segundo plano; la de Stripe usa Checkout en modo suscripción y sus webhooks.
public interface ILicensePaymentGateway
{
    string Provider { get; }

    // true si la pasarela cobra sola las renovaciones y avisa por webhook; false si las cobra el trabajo de renovaciones.
    bool RenewsByWebhook { get; }

    Task<CheckoutSession> BeginCheckoutAsync(CheckoutRequest request, CancellationToken cancellationToken);

    Task<CheckoutResult> GetCheckoutAsync(string sessionId, CancellationToken cancellationToken);

    Task CancelRenewalAsync(string subscriptionRef, CancellationToken cancellationToken);

    Task ResumeRenewalAsync(string subscriptionRef, CancellationToken cancellationToken);

    // Cambia la facturación, los técnicos y las ampliaciones de espacio de la suscripción a partir de la próxima
    // renovación (sin prorratear).
    Task ChangeRenewalAsync(
        string subscriptionRef, LicenseItem item, BillingInterval interval, int staffSeats, int storagePacks, CancellationToken cancellationToken);

    // Cambia los técnicos de la suscripción; si se añaden con un periodo ya pagado, cobra ya su parte proporcional.
    Task ChangeStaffSeatsAsync(StaffSeatsChange change, CancellationToken cancellationToken);

    // Lo mismo con las ampliaciones del espacio de vídeo.
    Task ChangeStoragePacksAsync(StoragePacksChange change, CancellationToken cancellationToken);

    // Comprueba la firma del aviso y lee su id y su tipo. Lanza si la firma no es válida (la simulada nunca recibe
    // avisos de fuera: sus eventos los genera ella misma en la cola).
    ReceivedWebhook ReadWebhook(string payload, string? signature);
}

// Puerta de licencias: decide si una plantilla, un vídeo o el panel de un jugador están accesibles según la licencia
// del club del equipo (y la del espectador cuando mira datos de otro equipo), y si una cuenta puede usar sus
// herramientas propias. No sustituye a los permisos de cada acción.
public interface ILicenseGate
{
    Task<AccountLicense> EnsureForClubAsync(Club club, CancellationToken cancellationToken);

    // La licencia individual de un jugador o un entrenador; la primera vez se crea con su prueba, que empieza ese día.
    Task<AccountLicense> EnsureIndividualAsync(LicenseHolder holder, Guid holderId, CancellationToken cancellationToken);

    // La prueba de la licencia individual, desde hoy. Solo la añade: la guarda quien la pide, con lo suyo (el alta de una
    // cuenta sin club va en un solo guardado).
    Task<AccountLicense> StartIndividualTrialAsync(LicenseHolder holder, Guid holderId, CancellationToken cancellationToken);

    // true si la cuenta puede usar sus herramientas propias (biblioteca, planificación, seguimiento y, el entrenador, la
    // previa): con la licencia de su club o con la individual. La individual nunca abre los datos de ningún equipo.
    Task<bool> HasAccountLicenseAsync(ICurrentUser user, CancellationToken cancellationToken);

    // true si a ese jugador o entrenador le cubre ahora la licencia de un club (la de su equipo o la de alguno de los
    // suyos): mientras tanto, su licencia individual no le hace falta.
    Task<bool> IsCoveredByClubAsync(LicenseHolder holder, Guid holderId, CancellationToken cancellationToken);
    Task EnsureAccountLicenseAsync(ICurrentUser user, CancellationToken cancellationToken);

    Task<LicenseStatus> StatusForTeamAsync(Guid teamId, CancellationToken cancellationToken);
    Task<bool> IsViewerLicensedAsync(ICurrentUser user, CancellationToken cancellationToken);
    Task<bool> CanAccessSquadAsync(Squad squad, ICurrentUser user, CancellationToken cancellationToken);
    Task EnsureSquadAccessAsync(Guid squadId, ICurrentUser user, CancellationToken cancellationToken);
    Task EnsureVideoAccessAsync(Guid videoId, ICurrentUser user, CancellationToken cancellationToken);
    Task EnsurePlayerAccessAsync(ICurrentUser user, CancellationToken cancellationToken);

    // Sin licencia vigente nadie del club (club, cuerpo técnico ni jugadores) puede trabajar con los datos de ese equipo.
    Task EnsureTeamLicensedAsync(Guid teamId, CancellationToken cancellationToken);
}

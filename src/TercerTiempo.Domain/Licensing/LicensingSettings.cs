using TercerTiempo.Domain.Common;

namespace TercerTiempo.Domain.Licensing;

// Condiciones comerciales de las licencias, editables por el administrador: moneda, prueba (días, los mismos para clubes y
// para la licencia individual, y técnicos incluidos), tope de técnicos por club, espacio de vídeo (lo que incluye la
// licencia de club, el tamaño de cada ampliación y cuántas como mucho), días de antelación de los avisos de caducidad y los
// precios de la licencia de club, de cada licencia de técnico, de cada ampliación de espacio y de las individuales de
// jugador y de entrenador, con sus precios de Stripe. Una sola fila; sus cambios valen para las altas, pruebas y renovaciones nuevas
// (lo ya contratado en Stripe sigue con su precio hasta que se cambie su renovación).
public sealed class LicensingSettings : AggregateRoot
{
    public static readonly Guid SingletonId = new("01a16f00-0000-7000-8000-000000000001");
    public const string DefaultCurrency = "EUR";

    private readonly List<LicensePriceSettings> _prices = [];

    public string Currency { get; private set; } = DefaultCurrency;
    public int TrialDays { get; private set; }

    // Técnicos que admite la prueba, antes de contratar.
    public int TrialStaffSeats { get; private set; }

    // Licencias de técnico que puede tener un club como mucho.
    public int MaxStaffSeats { get; private set; }

    // GB de vídeo que incluye la licencia de club, también durante la prueba.
    public int IncludedStorageGb { get; private set; }

    // GB de cada ampliación del espacio y ampliaciones que puede tener un club como mucho.
    public int StoragePackGb { get; private set; }
    public int MaxStoragePacks { get; private set; }

    // Días antes del fin de una licencia que no se renueva en los que se avisa al club, de más a menos (vacío = sin avisos).
    public int[] ExpiryAlertDays { get; private set; } = [];

    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyCollection<LicensePriceSettings> Prices => _prices.AsReadOnly();

    private LicensingSettings() { }

    // Valores de partida (y los de una base sin la fila sembrada).
    public static LicensingSettings CreateDefault(DateTimeOffset now)
    {
        var settings = new LicensingSettings
        {
            Id = SingletonId, Currency = DefaultCurrency, TrialDays = 30, TrialStaffSeats = 2, MaxStaffSeats = 30, ExpiryAlertDays = [15, 5],
            IncludedStorageGb = DefaultIncludedStorageGb, StoragePackGb = DefaultStoragePackGb, MaxStoragePacks = DefaultMaxStoragePacks,
            UpdatedAt = now,
        };
        settings._prices.Add(LicensePriceSettings.Create(SingletonId, LicenseItem.Club, 990, 9900, null, null));
        settings._prices.Add(LicensePriceSettings.Create(SingletonId, LicenseItem.StaffSeat, 250, 2500, null, null));
        settings._prices.Add(LicensePriceSettings.Create(SingletonId, LicenseItem.IndividualPlayer, 490, 4900, null, null));
        settings._prices.Add(LicensePriceSettings.Create(SingletonId, LicenseItem.IndividualCoach, 990, 9900, null, null));
        settings._prices.Add(LicensePriceSettings.Create(SingletonId, LicenseItem.StoragePack, DefaultStoragePackMonthlyCents, DefaultStoragePackYearlyCents, null, null));
        return settings;
    }

    // Espacio de vídeo de partida (02-12-2026): 50 GB incluidos y ampliaciones de 50 GB. El precio es provisional.
    public const int DefaultIncludedStorageGb = 50;
    public const int DefaultStoragePackGb = 50;
    public const int DefaultMaxStoragePacks = 40;
    public const int DefaultStoragePackMonthlyCents = 150;
    public const int DefaultStoragePackYearlyCents = 1500;

    public LicensePriceSettings For(LicenseItem item) =>
        _prices.FirstOrDefault(p => p.Item == item) ?? throw new DomainException(Common.Errors.ErrorCode.LicensePlanInvalid);

    public int PriceCents(LicenseItem item, BillingInterval interval) => For(item).PriceCents(interval);

    // Lo que cuesta cada periodo de una suscripción: la licencia (la de club o la individual) más los técnicos y las
    // ampliaciones de espacio, que solo lleva la de club.
    public int SubscriptionPriceCents(LicenseItem item, BillingInterval interval, int staffSeats, int storagePacks = 0) =>
        PriceCents(item, interval) + staffSeats * PriceCents(LicenseItem.StaffSeat, interval)
        + storagePacks * PriceCents(LicenseItem.StoragePack, interval);

    public void EnsureStaffSeatsAllowed(int staffSeats)
    {
        if (staffSeats < 0 || staffSeats > MaxStaffSeats)
            throw new DomainException(Common.Errors.ErrorCode.LicenseStaffSeatsRange, MaxStaffSeats);
    }

    public void EnsureStoragePacksAllowed(int storagePacks)
    {
        if (storagePacks < 0 || storagePacks > MaxStoragePacks)
            throw new DomainException(Common.Errors.ErrorCode.LicenseStoragePacksRange, MaxStoragePacks);
    }

    public void Update(
        string currency, int trialDays, int trialStaffSeats, int maxStaffSeats, IReadOnlyCollection<int> expiryAlertDays,
        IReadOnlyCollection<LicensePriceTerms> prices, DateTimeOffset now,
        int includedStorageGb = DefaultIncludedStorageGb, int storagePackGb = DefaultStoragePackGb, int maxStoragePacks = DefaultMaxStoragePacks)
    {
        var code = Guard.NotEmpty(currency, "moneda", 3).ToUpperInvariant();
        if (code.Length != 3 || !code.All(char.IsAsciiLetterUpper))
            throw new DomainException(Common.Errors.ErrorCode.LicensingCurrencyInvalid, currency);

        Guard.InRange(trialDays, 0, 365, "días de prueba");
        Guard.InRange(maxStaffSeats, 1, 200, "técnicos por club");
        Guard.InRange(trialStaffSeats, 0, maxStaffSeats, "técnicos de la prueba");
        Guard.InRange(includedStorageGb, 0, 100_000, "GB de vídeo incluidos");
        Guard.InRange(storagePackGb, 1, 100_000, "GB de cada ampliación");
        Guard.InRange(maxStoragePacks, 0, 1_000, "ampliaciones de espacio por club");
        var alertDays = expiryAlertDays.Distinct().OrderByDescending(d => d).ToArray();
        Guard.InRange(alertDays.Length, 0, 5, "avisos de caducidad");
        foreach (var days in alertDays)
            Guard.InRange(days, 1, 90, "días de aviso");
        if (prices.Select(p => p.Item).Distinct().Count() != prices.Count || Enum.GetValues<LicenseItem>().Any(i => prices.All(t => t.Item != i)))
            throw new DomainException(Common.Errors.ErrorCode.LicensePlanInvalid);

        // Se validan todos los precios antes de tocar ninguno: un error en uno no deja los demás a medio cambiar.
        var validated = prices.Select(LicensePriceSettings.Validate).ToList();
        foreach (var terms in validated)
            For(terms.Item).Apply(terms);

        Currency = code;
        TrialDays = trialDays;
        TrialStaffSeats = trialStaffSeats;
        MaxStaffSeats = maxStaffSeats;
        IncludedStorageGb = includedStorageGb;
        StoragePackGb = storagePackGb;
        MaxStoragePacks = maxStoragePacks;
        ExpiryAlertDays = alertDays;
        UpdatedAt = now;
    }
}

public sealed record LicensePriceTerms(
    LicenseItem Item,
    int MonthlyPriceCents,
    int YearlyPriceCents,
    string? StripeMonthlyPriceId,
    string? StripeYearlyPriceId);

public sealed class LicensePriceSettings : Entity
{
    public Guid SettingsId { get; private set; }
    public LicenseItem Item { get; private set; }
    public int MonthlyPriceCents { get; private set; }
    public int YearlyPriceCents { get; private set; }

    // Precios recurrentes de Stripe (price_...) de cada periodo; sin ellos el pago va con el importe de aquí.
    public string? StripeMonthlyPriceId { get; private set; }
    public string? StripeYearlyPriceId { get; private set; }

    private LicensePriceSettings() { }

    internal static LicensePriceSettings Create(
        Guid settingsId, LicenseItem item, int monthly, int yearly, string? stripeMonthly, string? stripeYearly)
    {
        var settings = new LicensePriceSettings { Id = NewId(), SettingsId = settingsId, Item = item };
        settings.Apply(Validate(new LicensePriceTerms(item, monthly, yearly, stripeMonthly, stripeYearly)));
        return settings;
    }

    public int PriceCents(BillingInterval interval) => interval == BillingInterval.Yearly ? YearlyPriceCents : MonthlyPriceCents;

    public string? StripePriceId(BillingInterval interval) => interval == BillingInterval.Yearly ? StripeYearlyPriceId : StripeMonthlyPriceId;

    internal static LicensePriceTerms Validate(LicensePriceTerms terms) => terms with
    {
        MonthlyPriceCents = Guard.InRange(terms.MonthlyPriceCents, 50, 1_000_000, "precio mensual"),
        YearlyPriceCents = Guard.InRange(terms.YearlyPriceCents, 50, 10_000_000, "precio anual"),
        StripeMonthlyPriceId = StripeId(terms.StripeMonthlyPriceId),
        StripeYearlyPriceId = StripeId(terms.StripeYearlyPriceId),
    };

    internal void Apply(LicensePriceTerms terms)
    {
        MonthlyPriceCents = terms.MonthlyPriceCents;
        YearlyPriceCents = terms.YearlyPriceCents;
        StripeMonthlyPriceId = terms.StripeMonthlyPriceId;
        StripeYearlyPriceId = terms.StripeYearlyPriceId;
    }

    private static string? StripeId(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var id = Guard.NotEmpty(value, "precio de Stripe", 100);
        if (!id.StartsWith("price_", StringComparison.Ordinal))
            throw new DomainException(Common.Errors.ErrorCode.LicensingStripePriceInvalid, id);
        return id;
    }
}

public interface ILicensingSettingsStore
{
    // Para leer (sin seguimiento de cambios); null si la fila aún no existe.
    Task<LicensingSettings?> GetAsync(CancellationToken cancellationToken = default);
    Task<LicensingSettings?> GetForUpdateAsync(CancellationToken cancellationToken = default);
    void Add(LicensingSettings settings);
}

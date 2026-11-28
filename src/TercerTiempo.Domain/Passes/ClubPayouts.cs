using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;

namespace TercerTiempo.Domain.Passes;

public enum PayoutAccountStatus
{
    Pending = 1,
    Active = 2,
    Restricted = 3,
}

// Cuenta de cobro del club en la pasarela de pagos. La cuenta bancaria, el CIF y la verificación del club los guarda la
// pasarela, nunca la app: aquí solo quedan su referencia, su estado y los últimos dígitos de la cuenta para enseñarlos.
public sealed class ClubPayoutAccount : AggregateRoot
{
    public const int BankLast4Length = 4;

    public Guid ClubId { get; private set; }
    public string Provider { get; private set; } = string.Empty;
    public string ProviderAccountId { get; private set; } = string.Empty;
    public PayoutAccountStatus Status { get; private set; }
    public string? BankLast4 { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? ActivatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    // Cada cobro la toca: con la versión de la fila, dos cobros a la vez del mismo club no pueden salir los dos.
    public DateTimeOffset? LastPayoutAt { get; private set; }

    public bool CanReceivePayouts => Status == PayoutAccountStatus.Active;

    private ClubPayoutAccount() { }

    public static ClubPayoutAccount Open(Guid clubId, string provider, string providerAccountId, DateTimeOffset now) => new()
    {
        Id = NewId(),
        ClubId = Guard.NotEmpty(clubId, nameof(clubId)),
        Provider = Guard.NotEmpty(provider, "proveedor", 30),
        ProviderAccountId = Guard.NotEmpty(providerAccountId, "cuenta de la pasarela", 100),
        Status = PayoutAccountStatus.Pending,
        CreatedAt = now,
        UpdatedAt = now,
    };

    // Lo que dice la pasarela de la cuenta. Devuelve si ha cambiado algo, para no escribir la fila en balde.
    public bool Update(PayoutAccountStatus status, string? bankLast4, DateTimeOffset now)
    {
        var last4 = bankLast4 is null ? BankLast4 : Guard.NotEmpty(bankLast4, "últimos dígitos de la cuenta", BankLast4Length);
        if (status == Status && last4 == BankLast4) return false;

        Status = status;
        BankLast4 = last4;
        if (status == PayoutAccountStatus.Active) ActivatedAt ??= now;
        UpdatedAt = now;
        return true;
    }

    public void RegisterPayout(DateTimeOffset now)
    {
        if (!CanReceivePayouts)
            throw new DomainException(Status == PayoutAccountStatus.Pending ? ErrorCode.PayoutAccountPending : ErrorCode.PayoutAccountRestricted);

        LastPayoutAt = now;
        UpdatedAt = now;
    }
}

public enum ClubPayoutStatus
{
    Requested = 1,
    InTransit = 2,
    Paid = 3,
    Failed = 4,
}

// Cobro del club: lo acumulado con los pases, de su saldo a su cuenta bancaria. Se apunta (con su movimiento en el libro)
// antes de pedírselo a la pasarela, así un corte a mitad no deja dinero enviado sin registrar; si la pasarela lo rechaza o
// el banco lo devuelve, el importe vuelve al saldo con otro movimiento.
public sealed class ClubPayout : AggregateRoot
{
    public Guid ClubId { get; private set; }
    public int AmountCents { get; private set; }
    public string Currency { get; private set; } = "EUR";
    public ClubPayoutStatus Status { get; private set; }

    // Lo mandó la app sola porque el saldo llevaba demasiado tiempo sin cobrarse.
    public bool Automatic { get; private set; }

    public string Provider { get; private set; } = string.Empty;
    public string? ProviderReference { get; private set; }
    public string? BankLast4 { get; private set; }
    public Guid? RequestedByUserId { get; private set; }
    public string RequestedByName { get; private set; } = string.Empty;
    public DateTimeOffset RequestedAt { get; private set; }
    public DateTimeOffset? SentAt { get; private set; }
    public DateTimeOffset? ExpectedArrivalAt { get; private set; }
    public DateTimeOffset? PaidAt { get; private set; }
    public DateTimeOffset? FailedAt { get; private set; }
    public string? FailureReason { get; private set; }

    public bool IsOpen => Status is ClubPayoutStatus.Requested or ClubPayoutStatus.InTransit;

    private ClubPayout() { }

    public static ClubPayout Request(
        ClubPayoutAccount account, int amountCents, string currency, Guid? requestedByUserId, string requestedByName, bool automatic,
        DateTimeOffset now)
    {
        if (amountCents <= 0)
            throw new DomainException(ErrorCode.CommonOutOfRange, "importe del cobro", 1, int.MaxValue);

        account.RegisterPayout(now);

        return new ClubPayout
        {
            Id = NewId(),
            ClubId = account.ClubId,
            AmountCents = amountCents,
            Currency = Guard.NotEmpty(currency, "moneda", 3),
            Status = ClubPayoutStatus.Requested,
            Automatic = automatic,
            Provider = account.Provider,
            BankLast4 = account.BankLast4,
            RequestedByUserId = requestedByUserId,
            RequestedByName = Guard.NotEmpty(requestedByName, "quién lo pide", 150),
            RequestedAt = now,
        };
    }

    // La pasarela lo ha aceptado y va de camino al banco. Repetirlo con la misma referencia no cambia nada.
    public void MarkSent(string reference, DateTimeOffset? expectedArrivalAt, DateTimeOffset now)
    {
        if (Status == ClubPayoutStatus.InTransit && ProviderReference == reference) return;
        if (Status != ClubPayoutStatus.Requested)
            throw new InvalidOperationException($"Un cobro {Status} no puede pasar a enviado.");

        Status = ClubPayoutStatus.InTransit;
        ProviderReference = Guard.NotEmpty(reference, "referencia del cobro", 100);
        SentAt = now;
        ExpectedArrivalAt = expectedArrivalAt;
    }

    public void MarkPaid(DateTimeOffset now)
    {
        if (Status == ClubPayoutStatus.Paid) return;
        if (Status != ClubPayoutStatus.InTransit)
            throw new InvalidOperationException($"Un cobro {Status} no puede darse por recibido.");

        Status = ClubPayoutStatus.Paid;
        PaidAt = now;
    }

    // Devuelve si ha cambiado (solo entonces hay que devolver el importe al saldo).
    public bool MarkFailed(string reason, DateTimeOffset now)
    {
        if (Status == ClubPayoutStatus.Failed) return false;
        if (!IsOpen)
            throw new InvalidOperationException($"Un cobro {Status} no puede fallar.");

        Status = ClubPayoutStatus.Failed;
        FailedAt = now;
        FailureReason = Guard.NotEmpty(reason, "motivo", 300);
        return true;
    }
}

public enum PassTransactionKind
{
    Sale = 1,
    Payout = 2,
    PayoutReturned = 3,
}

// Libro de movimientos del dinero de los pases, el histórico interno de transacciones de la app: cada venta, cada cobro del
// club y cada cobro devuelto, con lo que suma o resta al saldo del club y a la plataforma. Solo se añaden filas, nunca se
// cambian ni se borran, y cada una guarda los nombres de entonces: el histórico no depende de que el pase, el club o el
// partido sigan igual. El saldo de un club es la suma de su columna ClubCents.
public sealed class PassTransaction : AggregateRoot
{
    public DateTimeOffset OccurredAt { get; private set; }
    public PassTransactionKind Kind { get; private set; }
    public Guid ClubId { get; private set; }
    public string ClubName { get; private set; } = string.Empty;
    public string Description { get; private set; } = string.Empty;
    public Guid? PassId { get; private set; }
    public string? PassCode { get; private set; }
    public Guid? PassSaleId { get; private set; }
    public Guid? PayoutId { get; private set; }

    // Lo que pagó el comprador (solo en las ventas).
    public int GrossCents { get; private set; }

    // Lo que suma (venta, cobro devuelto) o resta (cobro) al saldo del club.
    public int ClubCents { get; private set; }

    // Lo que se queda la plataforma.
    public int PlatformCents { get; private set; }

    public string Currency { get; private set; } = "EUR";
    public string Provider { get; private set; } = string.Empty;
    public string? Reference { get; private set; }

    // Quién lo hizo: el comprador en una venta, quien pidió el cobro (null si lo mandó la app sola).
    public Guid? ActorUserId { get; private set; }
    public string? ActorName { get; private set; }

    private PassTransaction() { }

    public static PassTransaction ForSale(PassSale sale, MatchPass pass, string clubName, string description, string? buyerName) => new()
    {
        Id = NewId(),
        OccurredAt = sale.PaidAt,
        Kind = PassTransactionKind.Sale,
        ClubId = sale.ClubId,
        ClubName = Guard.NotEmpty(clubName, "club", 150),
        Description = Guard.NotEmpty(description, "concepto", 300),
        PassId = pass.Id,
        PassCode = pass.Code,
        PassSaleId = sale.Id,
        GrossCents = sale.AmountCents,
        ClubCents = sale.ClubShareCents,
        PlatformCents = sale.PlatformShareCents,
        Currency = sale.Currency,
        Provider = sale.Provider,
        Reference = sale.PaymentReference,
        ActorUserId = sale.BuyerUserId,
        ActorName = string.IsNullOrWhiteSpace(buyerName) ? null : Guard.NotEmpty(buyerName, "comprador", 150),
    };

    public static PassTransaction ForPayout(ClubPayout payout, string clubName, string description) => new()
    {
        Id = NewId(),
        OccurredAt = payout.RequestedAt,
        Kind = PassTransactionKind.Payout,
        ClubId = payout.ClubId,
        ClubName = Guard.NotEmpty(clubName, "club", 150),
        Description = Guard.NotEmpty(description, "concepto", 300),
        PayoutId = payout.Id,
        ClubCents = -payout.AmountCents,
        Currency = payout.Currency,
        Provider = payout.Provider,
        ActorUserId = payout.RequestedByUserId,
        ActorName = payout.RequestedByName,
    };

    public static PassTransaction ForReturnedPayout(ClubPayout payout, string clubName, string description, DateTimeOffset now)
    {
        if (payout.Status != ClubPayoutStatus.Failed)
            throw new InvalidOperationException("Solo vuelve al saldo un cobro que ha fallado.");

        return new PassTransaction
        {
            Id = NewId(),
            OccurredAt = now,
            Kind = PassTransactionKind.PayoutReturned,
            ClubId = payout.ClubId,
            ClubName = Guard.NotEmpty(clubName, "club", 150),
            Description = Guard.NotEmpty(description, "concepto", 300),
            PayoutId = payout.Id,
            ClubCents = payout.AmountCents,
            Currency = payout.Currency,
            Provider = payout.Provider,
            Reference = payout.ProviderReference,
        };
    }
}

// Una línea del libro, lo justo para calcular el saldo tras cada movimiento.
public sealed record PassLedgerLine(Guid Id, Guid ClubId, DateTimeOffset OccurredAt, PassTransactionKind Kind, int ClubCents);

// Filtro del histórico del administrador: un club y un intervalo [From, Until) de fechas.
public sealed record PassHistoryFilter(Guid? ClubId, DateTimeOffset? From, DateTimeOffset? Until);

public interface IClubPayoutAccountStore
{
    Task<ClubPayoutAccount?> GetByClubAsync(Guid clubId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ClubPayoutAccount>> GetAllAsync(CancellationToken cancellationToken = default);
    void Add(ClubPayoutAccount account);
}

public interface IClubPayoutStore
{
    Task<IReadOnlyList<ClubPayout>> GetByClubAsync(Guid clubId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ClubPayout>> GetOpenAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ClubPayout>> GetByIdsAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ClubPayout>> GetAllAsync(CancellationToken cancellationToken = default);
    void Add(ClubPayout payout);
}

public interface IPassTransactionStore
{
    Task<IReadOnlyList<PassTransaction>> GetByClubAsync(Guid clubId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PassTransaction>> GetInRangeAsync(PassHistoryFilter filter, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PassLedgerLine>> GetLinesAsync(IEnumerable<Guid> clubIds, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<Guid, int>> GetBalancesAsync(CancellationToken cancellationToken = default);
    void Add(PassTransaction transaction);
}

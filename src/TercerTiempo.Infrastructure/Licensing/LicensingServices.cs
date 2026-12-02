using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TercerTiempo.Application.Licensing;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Coaches;
using TercerTiempo.Domain.Licensing;
using TercerTiempo.Domain.Players;
using TercerTiempo.Infrastructure.Persistence;
using TercerTiempo.Infrastructure.Persistence.Configurations;

namespace TercerTiempo.Infrastructure.Licensing;

internal sealed class LicenseStore(AppDbContext db) : ILicenseStore
{
    public Task<AccountLicense?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.AccountLicenses.FirstOrDefaultAsync(l => l.Id == id, cancellationToken);

    public Task<AccountLicense?> GetByClubAsync(Guid clubId, CancellationToken cancellationToken = default) =>
        db.AccountLicenses.FirstOrDefaultAsync(l => l.ClubId == clubId, cancellationToken);

    public Task<AccountLicense?> GetByPlayerAsync(Guid playerId, CancellationToken cancellationToken = default) =>
        db.AccountLicenses.FirstOrDefaultAsync(l => l.PlayerId == playerId, cancellationToken);

    public Task<AccountLicense?> GetByCoachAsync(Guid coachId, CancellationToken cancellationToken = default) =>
        db.AccountLicenses.FirstOrDefaultAsync(l => l.CoachId == coachId, cancellationToken);

    public Task<AccountLicense?> GetBySubscriptionAsync(string subscriptionRef, CancellationToken cancellationToken = default) =>
        db.AccountLicenses.FirstOrDefaultAsync(l => l.SubscriptionRef == subscriptionRef, cancellationToken);

    public async Task<IReadOnlyList<AccountLicense>> GetRenewingAsync(string provider, CancellationToken cancellationToken = default) =>
        await db.AccountLicenses.Where(l => l.AutoRenew && l.Interval != null && l.Provider == provider).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<AccountLicense>> GetAllAsync(CancellationToken cancellationToken = default) =>
        await db.AccountLicenses.AsNoTracking().ToListAsync(cancellationToken);

    public void Add(AccountLicense license) => db.AccountLicenses.Add(license);

    public Task<LicensePayment?> GetPaymentBySessionAsync(string sessionId, CancellationToken cancellationToken = default) =>
        db.LicensePayments.FirstOrDefaultAsync(p => p.SessionId == sessionId, cancellationToken);

    public async Task<IReadOnlyList<LicensePayment>> GetAllPaymentsAsync(CancellationToken cancellationToken = default) =>
        await db.LicensePayments.AsNoTracking().ToListAsync(cancellationToken);

    public void AddPayment(LicensePayment payment) => db.LicensePayments.Add(payment);
}

// Licencias de clubes y personas en la misma tabla: el dueño en una de las tres columnas (la que dice Holder), nunca en
// dos, y como mucho una licencia por dueño (la prueba no se repite).
internal sealed class AccountLicenseConfiguration : IEntityTypeConfiguration<AccountLicense>
{
    public void Configure(EntityTypeBuilder<AccountLicense> builder)
    {
        builder.ToTable("AccountLicenses", t => t.HasCheckConstraint(
            "CK_AccountLicenses_Holder",
            "([Holder] = 'Club' AND [ClubId] IS NOT NULL AND [PlayerId] IS NULL AND [CoachId] IS NULL)"
            + " OR ([Holder] = 'Player' AND [PlayerId] IS NOT NULL AND [ClubId] IS NULL AND [CoachId] IS NULL)"
            + " OR ([Holder] = 'Coach' AND [CoachId] IS NOT NULL AND [ClubId] IS NULL AND [PlayerId] IS NULL)"));
        builder.ConfigureAggregate();
        builder.Ignore(l => l.HolderId);
        builder.Ignore(l => l.IsIndividual);
        builder.Ignore(l => l.Item);
        builder.Ignore(l => l.ValidUntil);
        builder.Ignore(l => l.IsRenewing);
        builder.Ignore(l => l.RenewsOn);
        builder.Ignore(l => l.IsContracted);
        builder.Ignore(l => l.RenewalStaffSeats);
        builder.Ignore(l => l.RenewalStoragePacks);
        builder.Ignore(l => l.StoragePacksInEffect);

        builder.Property(l => l.Holder).HasConversion<string>().HasMaxLength(20);
        builder.Property(l => l.Interval).HasConversion<string>().HasMaxLength(20);
        builder.Property(l => l.NextInterval).HasConversion<string>().HasMaxLength(20);
        builder.Property(l => l.Provider).HasMaxLength(40);
        builder.Property(l => l.CustomerRef).HasMaxLength(120);
        builder.Property(l => l.SubscriptionRef).HasMaxLength(120);

        builder.HasOne<Club>().WithMany().HasForeignKey(l => l.ClubId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Player>().WithMany().HasForeignKey(l => l.PlayerId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Coach>().WithMany().HasForeignKey(l => l.CoachId).OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(l => l.ClubId).IsUnique().HasFilter("[ClubId] IS NOT NULL");
        builder.HasIndex(l => l.PlayerId).IsUnique().HasFilter("[PlayerId] IS NOT NULL");
        builder.HasIndex(l => l.CoachId).IsUnique().HasFilter("[CoachId] IS NOT NULL");
        builder.HasIndex(l => l.SubscriptionRef);
    }
}

internal sealed class LicensePaymentConfiguration : IEntityTypeConfiguration<LicensePayment>
{
    public void Configure(EntityTypeBuilder<LicensePayment> builder)
    {
        builder.ToTable("LicensePayments");
        builder.ConfigureAggregate();
        builder.Ignore(p => p.IsPaid);

        builder.Property(p => p.Currency).HasMaxLength(3).IsRequired();
        builder.Property(p => p.Provider).HasMaxLength(40).IsRequired();
        builder.Property(p => p.SessionId).HasMaxLength(120).IsRequired();
        builder.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.Interval).HasConversion<string>().HasMaxLength(20);

        builder.HasOne<AccountLicense>().WithMany().HasForeignKey(p => p.LicenseId).OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(p => p.SessionId).IsUnique();
    }
}

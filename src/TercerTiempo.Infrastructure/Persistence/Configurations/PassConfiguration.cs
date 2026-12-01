using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Coaches;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Passes;
using TercerTiempo.Domain.Squads;
using TercerTiempo.Domain.Teams;

namespace TercerTiempo.Infrastructure.Persistence.Configurations;

internal sealed class MatchPassConfiguration : IEntityTypeConfiguration<MatchPass>
{
    public void Configure(EntityTypeBuilder<MatchPass> builder)
    {
        builder.ToTable("MatchPasses");
        builder.ConfigureAggregate();
        builder.Ignore(p => p.IsRedeemed);
        builder.Ignore(p => p.IsRevoked);
        builder.Ignore(p => p.IsFree);

        builder.Property(p => p.Code).HasMaxLength(MatchPass.CodeLength).IsRequired();
        builder.Property(p => p.Currency).HasMaxLength(3).IsRequired();
        builder.Property(p => p.Recipient).HasMaxLength(100);
        builder.Property(p => p.RedeemedByName).HasMaxLength(150);
        builder.Property(p => p.ForUserName).HasMaxLength(150);

        // Dos personas canjeando el mismo código a la vez: la segunda escritura falla en lugar de pisar a la primera.
        builder.Property<byte[]>("Version").IsRowVersion();

        builder.HasOne<Squad>().WithMany().HasForeignKey(p => p.SquadId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Team>().WithMany().HasForeignKey(p => p.TeamId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Match>().WithMany().HasForeignKey(p => p.MatchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Club>().WithMany().HasForeignKey(p => p.ClubId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Coach>().WithMany().HasForeignKey(p => p.CreatedByCoachId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Club>().WithMany().HasForeignKey(p => p.CreatedByClubId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(p => p.Code).IsUnique();
        builder.HasIndex(p => new { p.SquadId, p.MatchId });
        builder.HasIndex(p => p.RedeemedByUserId);
        builder.HasIndex(p => p.ForUserId);

        // Una solicitud aprobada crea un único pase: dos aprobaciones a la vez no pueden generar dos.
        builder.HasIndex(p => p.RequestId).IsUnique().HasFilter("[RequestId] IS NOT NULL");
    }
}

internal sealed class MatchPassRequestConfiguration : IEntityTypeConfiguration<MatchPassRequest>
{
    public void Configure(EntityTypeBuilder<MatchPassRequest> builder)
    {
        builder.ToTable("MatchPassRequests");
        builder.ConfigureAggregate();

        // Aprobar y rechazar la misma solicitud a la vez: solo gana una de las dos.
        builder.Property<byte[]>("Version").IsRowVersion();
        builder.Ignore(r => r.IsPending);

        builder.Property(r => r.RequesterName).HasMaxLength(150).IsRequired();
        builder.Property(r => r.Message).HasMaxLength(300);
        builder.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);

        builder.HasOne<Squad>().WithMany().HasForeignKey(r => r.SquadId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Team>().WithMany().HasForeignKey(r => r.TeamId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Match>().WithMany().HasForeignKey(r => r.MatchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Club>().WithMany().HasForeignKey(r => r.ClubId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(r => r.ClubId);
        builder.HasIndex(r => r.RequesterUserId);
    }
}

internal sealed class MatchPassPriceConfiguration : IEntityTypeConfiguration<MatchPassPrice>
{
    public void Configure(EntityTypeBuilder<MatchPassPrice> builder)
    {
        builder.ToTable("MatchPassPrices");
        builder.ConfigureAggregate();
        builder.Ignore(p => p.IsEmpty);

        builder.HasOne<Squad>().WithMany().HasForeignKey(p => p.SquadId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Match>().WithMany().HasForeignKey(p => p.MatchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Club>().WithMany().HasForeignKey(p => p.ClubId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(p => new { p.SquadId, p.MatchId }).IsUnique();
        builder.HasIndex(p => p.ClubId);
    }
}

// Las ventas son un registro contable: no dependen de que el pase, la plantilla o el club sigan existiendo.
internal sealed class PassSaleConfiguration : IEntityTypeConfiguration<PassSale>
{
    public void Configure(EntityTypeBuilder<PassSale> builder)
    {
        builder.ToTable("PassSales");
        builder.ConfigureAggregate();

        builder.Property(s => s.Currency).HasMaxLength(3).IsRequired();
        builder.Property(s => s.Provider).HasMaxLength(30).IsRequired();
        builder.Property(s => s.PaymentReference).HasMaxLength(200).IsRequired();

        builder.HasIndex(s => s.PassId).IsUnique();
        builder.HasIndex(s => s.ClubId);
    }
}

internal sealed class ClubPayoutAccountConfiguration : IEntityTypeConfiguration<ClubPayoutAccount>
{
    public void Configure(EntityTypeBuilder<ClubPayoutAccount> builder)
    {
        builder.ToTable("ClubPayoutAccounts");
        builder.ConfigureAggregate();
        builder.Ignore(a => a.CanReceivePayouts);

        builder.Property(a => a.Provider).HasMaxLength(30).IsRequired();
        builder.Property(a => a.ProviderAccountId).HasMaxLength(100).IsRequired();
        builder.Property(a => a.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(a => a.BankLast4).HasMaxLength(ClubPayoutAccount.BankLast4Length);

        // Dos cobros a la vez del mismo club: el segundo choca con la versión y no sale.
        builder.Property<byte[]>("Version").IsRowVersion();

        builder.HasOne<Club>().WithMany().HasForeignKey(a => a.ClubId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(a => a.ClubId).IsUnique();
    }
}

// Los cobros y el libro de movimientos son registros contables: como las ventas, no dependen de que el club siga existiendo.
internal sealed class ClubPayoutConfiguration : IEntityTypeConfiguration<ClubPayout>
{
    public void Configure(EntityTypeBuilder<ClubPayout> builder)
    {
        builder.ToTable("ClubPayouts");
        builder.ConfigureAggregate();
        builder.Ignore(p => p.IsOpen);

        builder.Property(p => p.Currency).HasMaxLength(3).IsRequired();
        builder.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.Provider).HasMaxLength(30).IsRequired();
        builder.Property(p => p.ProviderReference).HasMaxLength(100);
        builder.Property(p => p.BankLast4).HasMaxLength(ClubPayoutAccount.BankLast4Length);
        builder.Property(p => p.RequestedByName).HasMaxLength(150).IsRequired();
        builder.Property(p => p.FailureReason).HasMaxLength(300);

        builder.HasIndex(p => p.ClubId);
        builder.HasIndex(p => p.Status);
    }
}

internal sealed class PassTransactionConfiguration : IEntityTypeConfiguration<PassTransaction>
{
    public void Configure(EntityTypeBuilder<PassTransaction> builder)
    {
        builder.ToTable("PassTransactions");
        builder.ConfigureAggregate();

        builder.Property(t => t.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(t => t.ClubName).HasMaxLength(150).IsRequired();
        builder.Property(t => t.Description).HasMaxLength(300).IsRequired();
        builder.Property(t => t.PassCode).HasMaxLength(MatchPass.CodeLength);
        builder.Property(t => t.Currency).HasMaxLength(3).IsRequired();
        builder.Property(t => t.Provider).HasMaxLength(30).IsRequired();
        builder.Property(t => t.Reference).HasMaxLength(200);
        builder.Property(t => t.ActorName).HasMaxLength(150);

        builder.HasIndex(t => new { t.ClubId, t.OccurredAt });
        builder.HasIndex(t => t.OccurredAt);
        builder.HasIndex(t => t.PassSaleId).IsUnique().HasFilter("[PassSaleId] IS NOT NULL");
    }
}

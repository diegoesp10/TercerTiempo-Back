using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TercerTiempo.Domain.Competitions;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Reschedules;
using TercerTiempo.Domain.Teams;

namespace TercerTiempo.Infrastructure.Persistence.Configurations;

// Las solicitudes de cambio de horario cuelgan del partido; los dos equipos van sin cascada (SQL Server no admite varios
// caminos de borrado hasta aquí). Una sola abierta por partido: índice único filtrado por estado.
internal sealed class MatchRescheduleConfiguration : IEntityTypeConfiguration<MatchReschedule>
{
    public void Configure(EntityTypeBuilder<MatchReschedule> builder)
    {
        builder.ToTable("MatchReschedules");
        builder.ConfigureAggregate();
        builder.Ignore(r => r.IsOpen);
        builder.Ignore(r => r.CurrentProposal);
        builder.Ignore(r => r.AwaitingTeamId);

        builder.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(r => r.FederationSentTo).HasMaxLength(MatchReschedule.MaxEmailLength);
        // Dos personas del mismo equipo (o de los dos) contestando a la vez: la segunda recibe un 409 y vuelve a cargar.
        builder.Property<byte[]>("Version").IsRowVersion();

        builder.HasOne<Match>().WithMany().HasForeignKey(r => r.MatchId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Team>().WithMany().HasForeignKey(r => r.RequestedByTeamId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Team>().WithMany().HasForeignKey(r => r.RespondingTeamId).OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(r => r.Entries).WithOne().HasForeignKey(e => e.RescheduleId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(r => r.Entries).UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();

        builder.HasIndex(r => r.MatchId).IsUnique().HasFilter("[Status] IN ('Negotiating', 'Agreed')").HasDatabaseName("IX_MatchReschedules_MatchId_Open");
        builder.HasIndex(r => new { r.MatchId, r.CreatedAt });
        builder.HasIndex(r => new { r.RequestedByTeamId, r.Status });
        builder.HasIndex(r => new { r.RespondingTeamId, r.Status });
        builder.HasIndex(r => r.Status);
    }
}

internal sealed class RescheduleEntryConfiguration : IEntityTypeConfiguration<RescheduleEntry>
{
    public void Configure(EntityTypeBuilder<RescheduleEntry> builder)
    {
        builder.ToTable("MatchRescheduleEntries");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.AuthorStaffRole).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.AuthorName).HasMaxLength(MatchReschedule.MaxAuthorNameLength);
        builder.Property(e => e.Text).HasMaxLength(MatchReschedule.MaxTextLength);

        builder.HasIndex(e => new { e.RescheduleId, e.Sequence }).IsUnique();
    }
}

internal sealed class FederationContactConfiguration : IEntityTypeConfiguration<FederationContact>
{
    public void Configure(EntityTypeBuilder<FederationContact> builder)
    {
        builder.ToTable("FederationContacts");
        builder.ConfigureAggregate();
        builder.Property(c => c.Email).HasMaxLength(FederationContact.MaxEmailLength).IsRequired();
        builder.Property(c => c.Name).HasMaxLength(FederationContact.MaxNameLength);

        builder.HasOne<Territory>().WithMany().HasForeignKey(c => c.TerritoryId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(c => c.TerritoryId).IsUnique();
    }
}

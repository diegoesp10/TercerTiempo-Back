using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TercerTiempo.Domain.Attendance;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Teams;

namespace TercerTiempo.Infrastructure.Persistence.Configurations;

internal sealed class MatchAttendanceConfiguration : IEntityTypeConfiguration<MatchAttendance>
{
    public void Configure(EntityTypeBuilder<MatchAttendance> builder)
    {
        // De un partido de liga o de uno propio del club: siempre uno de los dos.
        builder.ToTable("MatchAttendances", t => t.HasCheckConstraint(
            "CK_MatchAttendances_OneMatch",
            "([MatchId] IS NOT NULL AND [OwnMatchId] IS NULL) OR ([MatchId] IS NULL AND [OwnMatchId] IS NOT NULL)"));
        builder.ConfigureAggregate();
        builder.Ignore(a => a.IsOpen);
        builder.Ignore(a => a.IsRecorded);
        builder.Ignore(a => a.EventId);

        builder.Property(a => a.Notes).HasMaxLength(MatchAttendance.MaxNotesLength);
        builder.Property(a => a.DoorToken).HasMaxLength(MatchAttendance.DoorTokenLength).IsUnicode(false);

        builder.HasOne<Club>().WithMany().HasForeignKey(a => a.ClubId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Team>().WithMany().HasForeignKey(a => a.TeamId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Match>().WithMany().HasForeignKey(a => a.MatchId).OnDelete(DeleteBehavior.Restrict);
        // Sin cascada (el club ya borra en cascada las dos tablas): al borrar el partido propio, la aplicación borra antes su taquilla.
        builder.HasOne<OwnMatch>().WithMany().HasForeignKey(a => a.OwnMatchId).OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(a => a.Tickets).WithOne().HasForeignKey(t => t.AttendanceId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(a => a.Tickets).UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();

        builder.HasIndex(a => new { a.ClubId, a.MatchId }).IsUnique().HasFilter("[MatchId] IS NOT NULL");
        builder.HasIndex(a => new { a.ClubId, a.OwnMatchId }).IsUnique().HasFilter("[OwnMatchId] IS NOT NULL");
        builder.HasIndex(a => a.DoorToken).IsUnique().HasFilter("[DoorToken] IS NOT NULL");
    }
}

// Los partidos propios del club (amistosos, copa, torneos...) para la taquilla: datos del entorno, nunca de los reales.
internal sealed class OwnMatchConfiguration : IEntityTypeConfiguration<OwnMatch>
{
    public void Configure(EntityTypeBuilder<OwnMatch> builder)
    {
        builder.ToTable("OwnMatches");
        builder.ConfigureAggregate();
        builder.Ignore(m => m.Name);

        builder.Property(m => m.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(m => m.Opponent).HasMaxLength(OwnMatch.MaxOpponentLength);
        builder.Property(m => m.Title).HasMaxLength(OwnMatch.MaxTitleLength);
        builder.Property(m => m.Venue).HasMaxLength(OwnMatch.MaxVenueLength);

        builder.HasOne<Club>().WithMany().HasForeignKey(m => m.ClubId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Team>().WithMany().HasForeignKey(m => m.TeamId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(m => new { m.ClubId, m.KickoffAt });
    }
}

internal sealed class MatchTicketSaleConfiguration : IEntityTypeConfiguration<MatchTicketSale>
{
    public void Configure(EntityTypeBuilder<MatchTicketSale> builder)
    {
        builder.ToTable("MatchTicketSales");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.Name).HasMaxLength(MatchAttendance.MaxTicketNameLength).IsRequired();

        builder.HasIndex(t => new { t.AttendanceId, t.Order });
    }
}

// Los toques de la puerta: se borran con su taquilla. El tipo de entrada va sin clave ajena (SQL Server no admite dos
// caminos de borrado en cascada hasta aquí): al quitar un tipo o corregir la taquilla, la aplicación se ocupa de sus toques.
internal sealed class MatchAttendanceEntryConfiguration : IEntityTypeConfiguration<MatchAttendanceEntry>
{
    public void Configure(EntityTypeBuilder<MatchAttendanceEntry> builder)
    {
        builder.ToTable("MatchAttendanceEntries");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();

        builder.HasOne<MatchAttendance>().WithMany().HasForeignKey(e => e.AttendanceId).OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(e => new { e.AttendanceId, e.TicketId });
        builder.HasIndex(e => new { e.AttendanceId, e.RecordedAt });
    }
}

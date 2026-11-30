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
        builder.ToTable("MatchAttendances");
        builder.ConfigureAggregate();
        builder.Ignore(a => a.TicketsSold);
        builder.Ignore(a => a.RevenueCents);

        builder.Property(a => a.Notes).HasMaxLength(MatchAttendance.MaxNotesLength);

        builder.HasOne<Club>().WithMany().HasForeignKey(a => a.ClubId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Team>().WithMany().HasForeignKey(a => a.TeamId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Match>().WithMany().HasForeignKey(a => a.MatchId).OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(a => a.Tickets).WithOne().HasForeignKey(t => t.AttendanceId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(a => a.Tickets).UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();

        builder.HasIndex(a => new { a.ClubId, a.MatchId }).IsUnique();
    }
}

internal sealed class MatchTicketSaleConfiguration : IEntityTypeConfiguration<MatchTicketSale>
{
    public void Configure(EntityTypeBuilder<MatchTicketSale> builder)
    {
        builder.ToTable("MatchTicketSales");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Ignore(t => t.AmountCents);
        builder.Property(t => t.Name).HasMaxLength(MatchAttendance.MaxTicketNameLength).IsRequired();

        builder.HasIndex(t => new { t.AttendanceId, t.Order });
    }
}

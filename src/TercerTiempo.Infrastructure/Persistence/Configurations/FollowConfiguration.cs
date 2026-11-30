using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TercerTiempo.Domain.Coaches;
using TercerTiempo.Domain.Follows;
using TercerTiempo.Domain.Players;
using TercerTiempo.Domain.Teams;

namespace TercerTiempo.Infrastructure.Persistence.Configurations;

internal sealed class FollowConfiguration : IEntityTypeConfiguration<Follow>
{
    public void Configure(EntityTypeBuilder<Follow> builder)
    {
        // Cada seguimiento es de una cuenta de jugador o de una de entrenador, y el de un jugador lleva su ficha.
        builder.ToTable("Follows", t =>
        {
            t.HasCheckConstraint("CK_Follows_Owner",
                "([PlayerId] IS NOT NULL AND [CoachId] IS NULL) OR ([PlayerId] IS NULL AND [CoachId] IS NOT NULL)");
            t.HasCheckConstraint("CK_Follows_Target",
                "([Kind] = 'Team' AND [RosterEntryId] IS NULL) OR ([Kind] = 'Player' AND [RosterEntryId] IS NOT NULL)");
        });
        builder.ConfigureAggregate();
        builder.Ignore(f => f.Owner);

        builder.Property(f => f.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(f => f.Note).HasMaxLength(Follow.MaxNoteLength);

        builder.HasOne<Player>().WithMany().HasForeignKey(f => f.PlayerId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Coach>().WithMany().HasForeignKey(f => f.CoachId).OnDelete(DeleteBehavior.Cascade);
        // Los equipos no se borran; si el club quita la ficha de un jugador, su seguimiento se va con ella.
        builder.HasOne<Team>().WithMany().HasForeignKey(f => f.TeamId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<RosterEntry>().WithMany().HasForeignKey(f => f.RosterEntryId).OnDelete(DeleteBehavior.Cascade);

        // Una cuenta sigue cada equipo y cada ficha una sola vez.
        builder.HasIndex(f => new { f.PlayerId, f.TeamId }).IsUnique().HasFilter("[PlayerId] IS NOT NULL AND [RosterEntryId] IS NULL");
        builder.HasIndex(f => new { f.PlayerId, f.RosterEntryId }).IsUnique().HasFilter("[PlayerId] IS NOT NULL AND [RosterEntryId] IS NOT NULL");
        builder.HasIndex(f => new { f.CoachId, f.TeamId }).IsUnique().HasFilter("[CoachId] IS NOT NULL AND [RosterEntryId] IS NULL");
        builder.HasIndex(f => new { f.CoachId, f.RosterEntryId }).IsUnique().HasFilter("[CoachId] IS NOT NULL AND [RosterEntryId] IS NOT NULL");
        builder.HasIndex(f => f.RosterEntryId);
        builder.HasIndex(f => f.TeamId);
    }
}

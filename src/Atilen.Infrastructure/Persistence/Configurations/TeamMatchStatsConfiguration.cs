using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Atilen.Domain.Clubs;
using Atilen.Domain.Coaches;
using Atilen.Domain.Matches;
using Atilen.Domain.Performances;
using Atilen.Domain.Squads;

namespace Atilen.Infrastructure.Persistence.Configurations;

internal sealed class TeamMatchStatsConfiguration : IEntityTypeConfiguration<TeamMatchStats>
{
    public void Configure(EntityTypeBuilder<TeamMatchStats> builder)
    {
        builder.ToTable("TeamMatchStats");
        builder.ConfigureAggregate();

        builder.Property(s => s.Notes).HasMaxLength(TeamMatchStatsData.MaxNotesLength);
        builder.Property(s => s.VideoAnalyzer).HasMaxLength(TeamMatchStats.MaxVideoAnalyzerLength);
        // Con valor por defecto en SQL: una API anterior a estas columnas puede seguir guardando datos de equipo.
        builder.Property(s => s.GoalKicksFor).HasDefaultValue(0);
        builder.Property(s => s.GoalKicksAgainst).HasDefaultValue(0);

        builder.HasOne<Squad>().WithMany().HasForeignKey(s => s.SquadId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Match>().WithMany().HasForeignKey(s => s.MatchId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Coach>().WithMany().HasForeignKey(s => s.RecordedByCoachId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Club>().WithMany().HasForeignKey(s => s.RecordedByClubId).OnDelete(DeleteBehavior.Restrict);

        // Un único registro por plantilla y partido.
        builder.HasIndex(s => new { s.SquadId, s.MatchId }).IsUnique();
    }
}

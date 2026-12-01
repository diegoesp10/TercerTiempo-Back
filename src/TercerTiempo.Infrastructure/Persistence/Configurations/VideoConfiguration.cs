using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TercerTiempo.Domain.Coaches;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Competitions;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Players;
using TercerTiempo.Domain.Squads;
using TercerTiempo.Domain.Teams;
using TercerTiempo.Domain.Videos;

namespace TercerTiempo.Infrastructure.Persistence.Configurations;

internal sealed class MatchVideoConfiguration : IEntityTypeConfiguration<MatchVideo>
{
    public void Configure(EntityTypeBuilder<MatchVideo> builder)
    {
        builder.ToTable("MatchVideos");
        builder.ConfigureAggregate();
        builder.Ignore(v => v.IsDeleted);

        builder.Property(v => v.Part).HasConversion<string>().HasMaxLength(20);
        builder.Property(v => v.Title).HasMaxLength(150).IsRequired();
        builder.Property(v => v.FileName).HasMaxLength(255).IsRequired();
        builder.Property(v => v.ContentType).HasMaxLength(100).IsRequired();
        builder.Property(v => v.StorageKey).HasMaxLength(500).IsRequired();

        // Compresión en segundo plano. Los valores por defecto en SQL dejan insertar a una API anterior a estas columnas. El
        // 0 no es ningún estado: solo sin valor se queda el de la base, y HasSentinel se lo dice a EF para que no avise.
        builder.Property(v => v.Status).HasConversion<string>().HasMaxLength(20).HasDefaultValue(VideoStatus.Uploaded)
            .HasSentinel((VideoStatus)0);
        builder.Property(v => v.ProcessingProgress).HasDefaultValue(0);
        builder.Property(v => v.ProcessingAttempts).HasDefaultValue(0);
        builder.Property(v => v.ProcessingError).HasMaxLength(MatchVideo.MaxErrorLength);
        // El compresor y las peticiones de borrado pueden tocar la misma fila: quien llega tarde se entera.
        builder.Property<byte[]>("Version").IsRowVersion();
        builder.HasIndex(v => v.Status);

        builder.HasOne<Squad>().WithMany().HasForeignKey(v => v.SquadId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Team>().WithMany().HasForeignKey(v => v.TeamId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Match>().WithMany().HasForeignKey(v => v.MatchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Season>().WithMany().HasForeignKey(v => v.SeasonId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Coach>().WithMany().HasForeignKey(v => v.UploadedByCoachId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Club>().WithMany().HasForeignKey(v => v.UploadedByClubId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(v => v.MatchId);
        builder.HasIndex(v => v.SquadId);

        // Dos subidas de la misma parte que terminan a la vez: la comprobación de la aplicación las deja pasar a las dos,
        // la base no.
        builder.HasIndex(v => new { v.SquadId, v.MatchId, v.Part }).IsUnique().HasFilter("[DeletedAt] IS NULL");
    }
}

internal sealed class MatchVideoViewConfiguration : IEntityTypeConfiguration<MatchVideoView>
{
    public void Configure(EntityTypeBuilder<MatchVideoView> builder)
    {
        // Cada visualización es de una cuenta de jugador, de técnico o de club (de ahí sale su nombre en la lista).
        builder.ToTable("MatchVideoViews", t => t.HasCheckConstraint("CK_MatchVideoViews_Viewer",
            "([PlayerId] IS NOT NULL AND [CoachId] IS NULL AND [ClubId] IS NULL) OR " +
            "([PlayerId] IS NULL AND [CoachId] IS NOT NULL AND [ClubId] IS NULL) OR " +
            "([PlayerId] IS NULL AND [CoachId] IS NULL AND [ClubId] IS NOT NULL)"));
        builder.ConfigureAggregate();

        // Se van con el vídeo y con la cuenta que lo vio.
        builder.HasOne<MatchVideo>().WithMany().HasForeignKey(v => v.VideoId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Player>().WithMany().HasForeignKey(v => v.PlayerId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Coach>().WithMany().HasForeignKey(v => v.CoachId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Club>().WithMany().HasForeignKey(v => v.ClubId).OnDelete(DeleteBehavior.Cascade);

        // Una fila por persona y vídeo: dos reproducciones que empiezan a la vez no crean dos.
        builder.HasIndex(v => new { v.VideoId, v.UserId }).IsUnique();
        builder.HasIndex(v => v.PlayerId);
        builder.HasIndex(v => v.CoachId);
        builder.HasIndex(v => v.ClubId);
    }
}

internal sealed class MatchVideoAnalysisConfiguration : IEntityTypeConfiguration<MatchVideoAnalysis>
{
    public void Configure(EntityTypeBuilder<MatchVideoAnalysis> builder)
    {
        builder.ToTable("MatchVideoAnalyses");
        builder.ConfigureAggregate();

        builder.Property(a => a.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(a => a.Error).HasMaxLength(MatchVideoAnalysis.MaxErrorLength);
        builder.Property(a => a.OutputPath).HasMaxLength(500);
        builder.Property(a => a.AnalyzerName).HasMaxLength(40);
        builder.Property(a => a.AnalyzerVersion).HasMaxLength(40);
        builder.Property(a => a.Weights).HasMaxLength(500);
        builder.Property(a => a.BallFramesPct).HasPrecision(5, 1);
        builder.Property(a => a.CalibratedFramesPct).HasPrecision(5, 1);
        builder.Property(a => a.PitchLengthM).HasPrecision(5, 1);
        builder.Property(a => a.PitchWidthM).HasPrecision(5, 1);
        builder.Property(a => a.ReadFramesPct).HasPrecision(5, 1);
        builder.Property(a => a.WorkerId).HasMaxLength(MatchVideoAnalysis.MaxWorkerIdLength);
        builder.Property(a => a.Stage).HasMaxLength(MatchVideoAnalysis.MaxStageLength);
        builder.Property(a => a.LiveJson).HasMaxLength(MatchVideoAnalysis.MaxLiveLength);
        builder.Ignore(a => a.Log);
        // El analizador (servicio de vídeo) y las peticiones de la API (volver a analizar, volcar) pueden tocar la misma
        // fila: quien llega tarde se entera.
        builder.Property<byte[]>("Version").IsRowVersion();

        // Un análisis por vídeo; se va con él. La plantilla y el partido van sin clave ajena (ya los ata el vídeo).
        builder.HasOne<MatchVideo>().WithMany().HasForeignKey(a => a.VideoId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(a => a.VideoId).IsUnique();
        builder.HasIndex(a => a.Status);
    }
}

internal sealed class VideoAnalysisCropConfiguration : IEntityTypeConfiguration<VideoAnalysisCrop>
{
    public void Configure(EntityTypeBuilder<VideoAnalysisCrop> builder)
    {
        builder.ToTable("MatchVideoAnalysisCrops");
        builder.HasKey(c => new { c.AnalysisId, c.Tracklet });
        builder.Property(c => c.Content).IsRequired();

        builder.HasOne<MatchVideoAnalysis>().WithMany().HasForeignKey(c => c.AnalysisId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class VideoAnalyzerHeartbeatConfiguration : IEntityTypeConfiguration<VideoAnalyzerHeartbeat>
{
    public void Configure(EntityTypeBuilder<VideoAnalyzerHeartbeat> builder)
    {
        builder.ToTable("VideoAnalyzerHeartbeats");
        builder.HasKey(h => h.WorkerId);
        builder.Property(h => h.WorkerId).HasMaxLength(VideoAnalyzerHeartbeat.MaxWorkerIdLength);
    }
}

internal sealed class VideoUploadSessionConfiguration : IEntityTypeConfiguration<VideoUploadSession>
{
    public void Configure(EntityTypeBuilder<VideoUploadSession> builder)
    {
        builder.ToTable("VideoUploads");
        builder.ConfigureAggregate();
        builder.Ignore(s => s.IsComplete);
        builder.Ignore(s => s.NextChunk);
        builder.Ignore(s => s.TotalChunks);

        builder.Property(s => s.Part).HasConversion<string>().HasMaxLength(20);
        builder.Property(s => s.FileName).HasMaxLength(255).IsRequired();
        builder.Property(s => s.ContentType).HasMaxLength(100).IsRequired();
        builder.Property(s => s.StorageKey).HasMaxLength(500).IsRequired();

        builder.HasOne<Squad>().WithMany().HasForeignKey(s => s.SquadId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Match>().WithMany().HasForeignKey(s => s.MatchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Coach>().WithMany().HasForeignKey(s => s.CoachId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Club>().WithMany().HasForeignKey(s => s.ClubId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(s => s.CoachId);
    }
}

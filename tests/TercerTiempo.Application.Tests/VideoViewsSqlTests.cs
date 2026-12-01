using Microsoft.EntityFrameworkCore;
using TercerTiempo.Application.Common;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Coaches;
using TercerTiempo.Domain.Competitions;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Players;
using TercerTiempo.Domain.Squads;
using TercerTiempo.Domain.Teams;
using TercerTiempo.Domain.Videos;
using TercerTiempo.Infrastructure.Persistence;
using TercerTiempo.Infrastructure.Persistence.Stores;

namespace TercerTiempo.Application.Tests;

// La tabla de visualizaciones en SQL Server: una fila por persona y vídeo (la segunda que llega a la vez es un 409, no
// otra persona), el contador agrupado por vídeo y que se van con el vídeo.
public class VideoViewsSqlTests
{
    [LocalSqlFact]
    public async Task One_row_per_person_and_video_counted_per_video_and_gone_with_the_video()
    {
        // Base creada solo para esta prueba; nunca usa ni borra la base de desarrollo.
        var database = $"TercerTiempo_VideoViews_{Guid.NewGuid():N}";
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(
            $"Server=localhost;Database={database};Integrated Security=True;TrustServerCertificate=True;Connect Timeout=10").Options;
        await using var setup = new AppDbContext(options);
        try
        {
            await setup.Database.MigrateAsync();
            var now = DateTimeOffset.UtcNow;
            var competition = Competition.Create("Liga de prueba", "Primera", CompetitionLevel.Regional, 1, null, "Asturias", null);
            var year = SeasonYear.Create("2026/2027", new(2026, 8, 1), new(2027, 6, 30));
            var season = competition.AddSeason("2026/2027", new(2026, 8, 1), new(2027, 6, 30), null, year.Id);
            var team = Team.Create("Equipo", "EQ", null);
            var rival = Team.Create("Rival", "RI", null);
            var uploader = Coach.Register(Guid.NewGuid(), "Quien lo sube", now);
            var visitor = Coach.Register(Guid.NewGuid(), "Con un pase", now);
            var pelayo = Player.Register(Guid.NewGuid(), "Pelayo", Position.Forward, null, now);
            var club = Club.Register(Guid.NewGuid(), "Club del equipo", now);
            club.AddTeam(team.Id, now);
            var squad = Squad.Create(team.Id, season.Id, uploader.Id, now);
            var match = Match.Schedule(season.Id, 1, team.Id, rival.Id, now.AddDays(-2), null, null);
            var video = MatchVideo.Upload(squad.Id, team.Id, match.Id, season.Id, uploader.Id, VideoPart.FirstHalf, "Equipo vs Rival (1ª parte)",
                "partido-1.mp4", "video/mp4", 50_000_000, "clave-1", now);
            var other = MatchVideo.Upload(squad.Id, team.Id, match.Id, season.Id, uploader.Id, VideoPart.SecondHalf, "Equipo vs Rival (2ª parte)",
                "partido-2.mp4", "video/mp4", 50_000_000, "clave-2", now);
            setup.AddRange(year, competition, team, rival, uploader, visitor, pelayo, club, squad, match, video, other);
            await setup.SaveChangesAsync();

            await using (var db = new AppDbContext(options))
            {
                var views = new MatchVideoViewStore(db);
                views.Add(MatchVideoView.First(video.Id, new VideoViewer(pelayo.UserId, pelayo.Id, null, null), viaPass: false, now));
                views.Add(MatchVideoView.First(video.Id, new VideoViewer(visitor.UserId, null, visitor.Id, null), viaPass: true, now));
                views.Add(MatchVideoView.First(other.Id, new VideoViewer(club.UserId, null, null, club.Id), viaPass: false, now));
                await db.SaveChangesAsync();

                var counts = await views.CountByVideosAsync([video.Id, other.Id, Guid.NewGuid()]);
                Assert.Equal(2, counts[video.Id]);
                Assert.Equal(1, counts[other.Id]);
                Assert.Equal(2, counts.Count);
                Assert.Empty(await views.CountByVideosAsync([]));

                var seen = await views.GetAsync(video.Id, pelayo.UserId);
                Assert.NotNull(seen);
                Assert.True(seen.Again(viaPass: false, now.AddHours(1), TimeSpan.FromMinutes(30)));
                await db.SaveChangesAsync();
            }

            // Dos reproducciones de la misma persona que llegan a la vez: la segunda fila no entra.
            await using (var db = new AppDbContext(options))
            {
                new MatchVideoViewStore(db).Add(MatchVideoView.First(video.Id, new VideoViewer(pelayo.UserId, pelayo.Id, null, null), viaPass: false, now));
                await Assert.ThrowsAsync<ConflictException>(() => db.SaveChangesAsync());
            }

            await using (var db = new AppDbContext(options))
            {
                Assert.Equal(2, (await new MatchVideoViewStore(db).GetAsync(video.Id, pelayo.UserId))!.Times);
                await db.MatchVideos.Where(v => v.Id == video.Id).ExecuteDeleteAsync();
                Assert.Equal([other.Id], await db.MatchVideoViews.Select(v => v.VideoId).ToListAsync());
            }
        }
        finally
        {
            await setup.Database.EnsureDeletedAsync();
        }
    }
}

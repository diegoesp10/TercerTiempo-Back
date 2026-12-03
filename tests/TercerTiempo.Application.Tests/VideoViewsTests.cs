using System.Reflection;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Abstractions.Videos;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Videos;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Coaches;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Competitions;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Passes;
using TercerTiempo.Domain.Players;
using TercerTiempo.Domain.Squads;
using TercerTiempo.Domain.Teams;
using TercerTiempo.Domain.Videos;
using TercerTiempo.Infrastructure.Videos;

namespace TercerTiempo.Application.Tests;

// Contador de visualizaciones (Diego, 01-12-2026): cuenta personas distintas tras unos segundos de reproducción; quien lo
// subió y el club del equipo ven quién lo ha visto, y lo suyo no cuenta; los demás que pueden verlo, solo el número.
public class VideoViewsTests
{
    private static readonly TimeSpan Playback = TimeSpan.FromSeconds(12);

    [Fact]
    public async Task A_player_counts_once_and_watching_again_within_half_an_hour_is_the_same_time()
    {
        var f = new Fixture();

        var first = await f.Watch(f.PlayerUser);
        f.Clock.Advance(TimeSpan.FromMinutes(10));
        var again = await f.Watch(f.PlayerUser);

        Assert.Equal(1, first.Views);
        Assert.Equal(1, again.Views);
        var view = Assert.Single(f.Views.Rows);
        Assert.Equal(1, view.Times);
        Assert.Equal(f.Player.Id, view.PlayerId);
        Assert.False(view.ViaPass);
        Assert.True(view.LastViewedAt > view.FirstViewedAt);
    }

    [Fact]
    public async Task Watching_again_after_half_an_hour_is_one_more_time_but_still_one_person()
    {
        var f = new Fixture();

        await f.Watch(f.PlayerUser);
        f.Clock.Advance(TimeSpan.FromMinutes(31));
        var again = await f.Watch(f.PlayerUser);

        Assert.Equal(1, again.Views);
        Assert.Equal(2, Assert.Single(f.Views.Rows).Times);
    }

    [Fact]
    public async Task What_the_uploader_and_the_club_of_the_team_watch_is_not_counted()
    {
        var f = new Fixture();

        var byUploader = await f.Watch(f.UploaderUser);
        var byClub = await f.Watch(f.ClubUser);

        Assert.Equal(0, byUploader.Views);
        Assert.Equal(0, byClub.Views);
        Assert.Empty(f.Views.Rows);
        Assert.Equal(0, f.Saves);
    }

    [Fact]
    public async Task The_rest_of_the_staff_and_whoever_has_a_pass_count_and_the_pass_is_noted()
    {
        var f = new Fixture();

        await f.Watch(f.AssistantUser);
        var last = await f.Watch(f.PassHolderUser);

        Assert.Equal(2, last.Views);
        Assert.False(f.Views.Rows.Single(v => v.CoachId == f.Assistant.Id).ViaPass);
        Assert.True(f.Views.Rows.Single(v => v.CoachId == f.PassHolder.Id).ViaPass);
    }

    [Fact]
    public async Task Only_the_own_playback_ticket_of_that_video_records_a_view()
    {
        var f = new Fixture();
        var someoneElses = f.Tickets.Issue(f.Video.Id, f.Assistant.UserId).Ticket;
        var otherVideo = f.Tickets.Issue(Guid.NewGuid(), f.Player.UserId).Ticket;
        var download = f.Tickets.Issue(f.Video.Id, f.Player.UserId, download: true).Ticket;
        f.Clock.Advance(Playback);

        foreach (var ticket in new[] { someoneElses, otherVideo, download, "no-es-un-ticket-de-verdad" })
        {
            var error = await Assert.ThrowsAsync<ForbiddenException>(() => f.Record(f.PlayerUser).Handle(new(f.Video.Id, ticket), default));
            Assert.Equal(ErrorCode.VideoTicketInvalid, error.Code);
        }
        Assert.Empty(f.Views.Rows);
    }

    [Fact]
    public async Task A_view_sent_before_a_few_seconds_of_playback_is_refused()
    {
        var f = new Fixture();
        var ticket = f.Tickets.Issue(f.Video.Id, f.Player.UserId).Ticket;
        f.Clock.Advance(TimeSpan.FromSeconds(2));

        var error = await Assert.ThrowsAsync<DomainException>(() => f.Record(f.PlayerUser).Handle(new(f.Video.Id, ticket), default));

        Assert.Equal(ErrorCode.VideoViewTooSoon, error.Code);
        Assert.Empty(f.Views.Rows);
    }

    [Fact]
    public async Task Whoever_lost_access_after_the_ticket_no_longer_counts()
    {
        var f = new Fixture();
        var ticket = f.Tickets.Issue(f.Video.Id, f.PassHolder.UserId).Ticket;
        f.Pass.RevokedAfterRedeeming(f.Clock.GetUtcNow());
        f.Clock.Advance(Playback);

        var error = await Assert.ThrowsAsync<ForbiddenException>(() => f.Record(f.PassHolderUser).Handle(new(f.Video.Id, ticket), default));

        Assert.Equal(ErrorCode.VideoNotAllowed, error.Code);
        Assert.Empty(f.Views.Rows);
    }

    [Fact]
    public async Task Only_the_uploader_and_the_club_of_the_team_see_who_watched_it()
    {
        var f = new Fixture();
        await f.Watch(f.PlayerUser);
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        await f.Watch(f.PassHolderUser);

        foreach (var owner in new ICurrentUser[] { f.UploaderUser, f.ClubUser })
        {
            var list = await f.Viewers(owner).Handle(new(f.Video.Id), default);
            Assert.Equal(2, list.Views);
            Assert.Equal(["Abel Pasaporte", "Pelayo Fernández"], list.Viewers.Select(v => v.Name));
            Assert.Equal([AccountType.Coach, AccountType.Player], list.Viewers.Select(v => v.Kind));
            Assert.Equal([true, false], list.Viewers.Select(v => v.ViaPass));
            Assert.All(list.Viewers, v => Assert.Equal(1, v.Times));
        }

        foreach (var other in new ICurrentUser[] { f.AssistantUser, f.PlayerUser, f.PassHolderUser, new Admin() })
        {
            var error = await Assert.ThrowsAsync<ForbiddenException>(() => f.Viewers(other).Handle(new(f.Video.Id), default));
            Assert.Equal(ErrorCode.VideoViewersOwnerOnly, error.Code);
        }

        var stranger = await Assert.ThrowsAsync<ForbiddenException>(() => f.Viewers(new User(Guid.NewGuid(), CoachId: Guid.NewGuid())).Handle(new(f.Video.Id), default));
        Assert.Equal(ErrorCode.VideoNotAllowed, stranger.Code);
    }

    [Fact]
    public async Task The_coach_who_uploaded_it_and_left_the_squad_no_longer_sees_the_list_but_the_club_does()
    {
        var f = new Fixture();
        await f.Watch(f.PlayerUser);
        f.Squad.RemoveStaff(f.Uploader.Id, f.Clock.GetUtcNow());

        await Assert.ThrowsAsync<ForbiddenException>(() => f.Viewers(f.UploaderUser).Handle(new(f.Video.Id), default));
        Assert.Single((await f.Viewers(f.ClubUser).Handle(new(f.Video.Id), default)).Viewers);
    }

    [Fact]
    public async Task The_match_videos_carry_the_count_for_whoever_watches_and_the_list_only_for_the_owners()
    {
        var f = new Fixture();
        await f.Watch(f.PlayerUser);
        await f.Watch(f.AssistantUser);

        var forUploader = Assert.Single(await f.List(f.UploaderUser).Handle(new(f.Played.Id), default));
        var forClub = Assert.Single(await f.List(f.ClubUser).Handle(new(f.Played.Id), default));
        var forPlayer = Assert.Single(await f.List(f.PlayerUser).Handle(new(f.Played.Id), default));
        var forPassHolder = Assert.Single(await f.List(f.PassHolderUser).Handle(new(f.Played.Id), default));

        Assert.All(new[] { forUploader, forClub, forPlayer, forPassHolder }, v => Assert.Equal(2, v.Views));
        Assert.True(forUploader.CanSeeViewers);
        Assert.True(forClub.CanSeeViewers);
        Assert.False(forPlayer.CanSeeViewers);
        Assert.False(forPassHolder.CanSeeViewers);

        // De una plantilla abierta a solicitudes, quien no tiene acceso ve que hay vídeo, pero no cuánta gente lo ha visto.
        f.Squad.SetVisibility(SquadVisibility.Public);
        var locked = Assert.Single(await f.List(new User(Guid.NewGuid(), CoachId: Guid.NewGuid())).Handle(new(f.Played.Id), default));
        Assert.Equal(VideoAccessLevel.Locked, locked.Access);
        Assert.Null(locked.Views);
        Assert.False(locked.CanSeeViewers);
    }

    // «Eliminar» sale solo a quien de verdad puede borrarlo: el cuerpo técnico vigente. El club consulta la plantilla y
    // descarga el vídeo, pero no lo borra (antes le salía el botón y el borrado le daba 403).
    [Fact]
    public async Task Delete_is_offered_only_to_the_current_staff_who_can_actually_delete_it()
    {
        var f = new Fixture();

        var forClub = Assert.Single(await f.List(f.ClubUser).Handle(new(f.Played.Id), default));
        Assert.False(forClub.CanDelete);
        Assert.True(forClub.CanDownload);
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Delete(f.ClubUser).Handle(new(f.Video.Id), default));

        foreach (var user in new ICurrentUser[] { f.PlayerUser, f.PassHolderUser, new Admin() })
            Assert.False(Assert.Single(await f.List(user).Handle(new(f.Played.Id), default)).CanDelete);

        Assert.True(Assert.Single(await f.List(f.UploaderUser).Handle(new(f.Played.Id), default)).CanDelete);
        Assert.True(Assert.Single(await f.List(f.AssistantUser).Handle(new(f.Played.Id), default)).CanDelete);
        await f.Delete(f.AssistantUser).Handle(new(f.Video.Id), default);
        Assert.True(f.Video.IsDeleted);
    }

    [Fact]
    public async Task Deleting_the_video_also_deletes_who_watched_it()
    {
        var f = new Fixture();
        await f.Watch(f.PlayerUser);
        await f.Watch(f.PassHolderUser);

        await f.Delete(f.UploaderUser).Handle(new(f.Video.Id), default);

        Assert.True(f.Video.IsDeleted);
        Assert.Empty(f.Views.Rows);
    }

    private sealed record User(Guid? UserId, Guid? PlayerId = null, Guid? CoachId = null, Guid? ClubId = null) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public AccountType? AccountType => PlayerId != null ? Abstractions.Identity.AccountType.Player
            : CoachId != null ? Abstractions.Identity.AccountType.Coach
            : Abstractions.Identity.AccountType.Club;
    }

    private sealed record Admin : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public Guid? UserId { get; } = Guid.NewGuid();
        public AccountType? AccountType => null;
        public Guid? PlayerId => null;
        public Guid? CoachId => null;
        public Guid? ClubId => null;
        public bool IsAdmin => true;
    }

    private sealed class Fixture
    {
        public ManualClock Clock { get; } = new(DateTimeOffset.UtcNow);
        public Club Club { get; }
        public Coach Uploader { get; }
        public Coach Assistant { get; }
        public Coach PassHolder { get; }
        public Player Player { get; }
        public Team Team { get; } = Team.Create("CD Vallobín", "VAL", null);
        public Team Rival { get; } = Team.Create("Real Titánico", "TIT", null);
        public Match Played { get; }
        public Squad Squad { get; }
        public MatchVideo Video { get; }
        public MatchPass Pass { get; }
        public MemoryVideoTickets Tickets { get; }
        public MemoryViews Views { get; } = new();
        public int Saves { get; private set; }

        public User UploaderUser => new(Uploader.UserId, CoachId: Uploader.Id);
        public User AssistantUser => new(Assistant.UserId, CoachId: Assistant.Id);
        public User PassHolderUser => new(PassHolder.UserId, CoachId: PassHolder.Id);
        public User PlayerUser => new(Player.UserId, PlayerId: Player.Id);
        public User ClubUser => new(Club.UserId, ClubId: Club.Id);

        private readonly IMemoryCache _cache = new MemoryCache(new MemoryCacheOptions());

        public Fixture()
        {
            var now = Clock.GetUtcNow();
            Club = Club.Register(Guid.NewGuid(), "CD Vallobín", now);
            Club.AddTeam(Team.Id, now);
            Uploader = Coach.Register(Guid.NewGuid(), "Abel Pablo", now);
            Assistant = Coach.Register(Guid.NewGuid(), "Nel Ayudante", now);
            PassHolder = Coach.Register(Guid.NewGuid(), "Abel Pasaporte", now);
            Player = Player.Register(Guid.NewGuid(), "Pelayo Fernández", Position.Forward, null, now);

            var competition = Competition.Create("Liga", "Primera", CompetitionLevel.Regional, 1, null, "Asturias", null);
            var season = competition.AddSeason("2026/2027", new(2026, 8, 1), new(2027, 6, 30), null);
            Played = Match.Schedule(season.Id, 1, Team.Id, Rival.Id, now.AddDays(-2), null, null);
            Played.RecordResult(2, 1, now.AddDays(-2).AddHours(2));

            Squad = Squad.Create(Team.Id, season.Id, Uploader.Id, now);
            Squad.AddStaff(Assistant.Id, StaffRole.AssistantCoach, now);
            Squad.LinkPlayer(Squad.AddPlayer("Pelayo Fernández", Position.Forward, null, null, now).Id, Player.Id);

            Video = MatchVideo.Upload(Squad.Id, Team.Id, Played.Id, season.Id, Uploader.Id, VideoPart.Full, "CD Vallobín vs Real Titánico 29-11-2026",
                "partido.mp4", "video/mp4", 50_000_000, "clave", now);

            Pass = MatchPass.Create(Squad.Id, Team.Id, Played.Id, Club.Id, includesSheet: false, includesVideo: true, allowsDownload: false,
                0, "EUR", null, Uploader.Id, null, now, TimeSpan.FromDays(30));
            Pass.Redeem(PassHolder.UserId, PassHolder.DisplayName, now);

            Tickets = new MemoryVideoTickets(_cache, Options.Create(new VideoOptions()), Clock);
        }

        // Lo que hace la web: pide el ticket, reproduce unos segundos y manda la visualización.
        public async Task<VideoViewCountDto> Watch(User user)
        {
            var ticket = Tickets.Issue(Video.Id, user.UserId!.Value).Ticket;
            Clock.Advance(Playback);
            return await Record(user).Handle(new(Video.Id, ticket), default);
        }

        public RecordVideoViewHandler Record(ICurrentUser user) =>
            new(user, Tickets, VideoStore, SquadStore, ClubStore, PassStore, Views, Unit, Options.Create(new VideoOptions()), Clock);

        public ListVideoViewersHandler Viewers(ICurrentUser user) =>
            new(user, VideoStore, SquadStore, ClubStore, PassStore, Views, PlayerStore, CoachStore, Clock);

        public ListMatchVideosHandler List(ICurrentUser user) =>
            new(user, MatchStore, SquadStore, ClubStore, TeamStore, CoachStore, VideoStore, PassStore, Views, Clock);

        public DeleteVideoHandler Delete(ICurrentUser user) =>
            new(user, SquadStore, ClubStore, VideoStore,
                Stub<IMatchVideoAnalysisStore>((method, _) => method == nameof(IMatchVideoAnalysisStore.GetByVideoAsync) ? Task.FromResult<MatchVideoAnalysis?>(null) : throw new NotSupportedException(method)),
                Views,
                Stub<IVideoStorage>((_, _) => Task.CompletedTask),
                Stub<IVideoProcessingSignal>((_, _) => null),
                // Sin club ni licencia que vigilar: el aviso de espacio no se toca (y borrar no depende de él).
                new VideoStorageAlerts(
                    Stub<Domain.Alerts.IAlertStore>((method, _) => throw new NotSupportedException(method)),
                    new ClubVideoSpace(VideoStore, Stub<IVideoUploadStore>((method, _) => throw new NotSupportedException(method)),
                        Stub<Licensing.ILicensingCatalog>((method, _) => throw new NotSupportedException(method)), Clock),
                    Stub<IClubStore>((method, _) => method == nameof(IClubStore.GetByTeamAsync) ? Task.FromResult<Club?>(null) : throw new NotSupportedException(method)),
                    Stub<Domain.Licensing.ILicenseStore>((method, _) => throw new NotSupportedException(method)), Clock),
                Unit, Clock);

        private IMatchVideoStore VideoStore => Stub<IMatchVideoStore>((method, args) => method switch
        {
            nameof(IMatchVideoStore.GetByIdAsync) => Task.FromResult((Guid)args![0]! == Video.Id ? Video : null),
            nameof(IMatchVideoStore.GetByMatchAsync) => Task.FromResult<IReadOnlyList<MatchVideo>>((Guid)args![0]! == Video.MatchId && !Video.IsDeleted ? [Video] : []),
            _ => throw new NotSupportedException(method),
        });

        private ISquadStore SquadStore => Stub<ISquadStore>((method, args) => method switch
        {
            nameof(ISquadStore.GetByIdAsync) => Task.FromResult((Guid)args![0]! == Squad.Id ? Squad : null),
            nameof(ISquadStore.GetByIdsAsync) => Task.FromResult<IReadOnlyList<Squad>>(((IEnumerable<Guid>)args![0]!).Contains(Squad.Id) ? [Squad] : []),
            _ => throw new NotSupportedException(method),
        });

        private IClubStore ClubStore => Stub<IClubStore>((method, args) => method switch
        {
            nameof(IClubStore.GetByIdAsync) => Task.FromResult((Guid)args![0]! == Club.Id ? Club : null),
            nameof(IClubStore.GetByIdsAsync) => Task.FromResult<IReadOnlyList<Club>>(((IEnumerable<Guid>)args![0]!).Contains(Club.Id) ? [Club] : []),
            _ => throw new NotSupportedException(method),
        });

        private IMatchPassStore PassStore => Stub<IMatchPassStore>((method, args) => method switch
        {
            nameof(IMatchPassStore.GetRedeemedByAsync) => Task.FromResult<IReadOnlyList<MatchPass>>(Pass.RedeemedByUserId == (Guid)args![0]! ? [Pass] : []),
            _ => throw new NotSupportedException(method),
        });

        private IPlayerStore PlayerStore => Stub<IPlayerStore>((method, args) => method switch
        {
            nameof(IPlayerStore.GetByIdsAsync) => Task.FromResult<IReadOnlyList<Player>>(((IEnumerable<Guid>)args![0]!).Contains(Player.Id) ? [Player] : []),
            _ => throw new NotSupportedException(method),
        });

        private ICoachStore CoachStore => Stub<ICoachStore>((method, args) => method switch
        {
            nameof(ICoachStore.GetByIdsAsync) => Task.FromResult<IReadOnlyList<Coach>>(
                new[] { Uploader, Assistant, PassHolder }.Where(c => ((IEnumerable<Guid>)args![0]!).Contains(c.Id)).ToList()),
            _ => throw new NotSupportedException(method),
        });

        private ITeamStore TeamStore => Stub<ITeamStore>((method, _) => method switch
        {
            nameof(ITeamStore.GetByIdsAsync) => Task.FromResult<IReadOnlyList<Team>>([Team, Rival]),
            _ => throw new NotSupportedException(method),
        });

        private IMatchStore MatchStore => Stub<IMatchStore>((method, args) => method switch
        {
            nameof(IMatchStore.GetByIdAsync) => Task.FromResult((Guid)args![0]! == Played.Id ? Played : null),
            _ => throw new NotSupportedException(method),
        });

        private IUnitOfWork Unit => Stub<IUnitOfWork>((_, _) => Task.FromResult(++Saves));
    }

    public sealed class MemoryViews : IMatchVideoViewStore
    {
        public List<MatchVideoView> Rows { get; } = [];

        public Task<MatchVideoView?> GetAsync(Guid videoId, Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Rows.FirstOrDefault(v => v.VideoId == videoId && v.UserId == userId));

        public Task<IReadOnlyList<MatchVideoView>> GetByVideoAsync(Guid videoId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<MatchVideoView>>(Rows.Where(v => v.VideoId == videoId).ToList());

        public Task<IReadOnlyDictionary<Guid, int>> CountByVideosAsync(IReadOnlyCollection<Guid> videoIds, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<Guid, int>>(Rows.Where(v => videoIds.Contains(v.VideoId)).GroupBy(v => v.VideoId).ToDictionary(g => g.Key, g => g.Count()));

        public void Add(MatchVideoView view) => Rows.Add(view);

        public void Remove(MatchVideoView view) => Rows.Remove(view);
    }

    public sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    private static T Stub<T>(Func<string, object?[]?, object?> call) where T : class
    {
        var stub = DispatchProxy.Create<T, ClubAsStaffTests.StoreProxy>();
        ((ClubAsStaffTests.StoreProxy)(object)stub).Call = call;
        return stub;
    }
}

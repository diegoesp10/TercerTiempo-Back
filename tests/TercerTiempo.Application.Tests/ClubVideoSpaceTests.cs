using System.Reflection;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Licensing;
using TercerTiempo.Application.Videos;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Licensing;
using TercerTiempo.Domain.Videos;

namespace TercerTiempo.Application.Tests;

// El espacio de vídeo de un club: lo incluido en la licencia más las ampliaciones, contra lo que ocupan los vídeos de
// todos sus equipos y lo que reservan las subidas abiertas.
public class ClubVideoSpaceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = DateOnly.FromDateTime(Now.UtcDateTime);

    [Fact]
    public async Task The_trial_includes_the_base_space_and_counts_every_team_and_open_upload()
    {
        var world = new World();
        world.Stored[world.FirstTeam] = StorageUnits.Gb(30);
        world.Stored[world.SecondTeam] = StorageUnits.Gb(15);
        world.Open.Add(world.Upload(world.SecondTeam, StorageUnits.Gb(3)));

        var summary = await world.Space().DescribeAsync(world.Club, world.License, default);

        Assert.Equal((50, 50, 0, StorageUnits.Gb(50), StorageUnits.Gb(48), StorageUnits.Gb(2), false),
            (summary.IncludedGb, summary.PackGb, summary.PacksInEffect, summary.LimitBytes, summary.UsedBytes, summary.FreeBytes, summary.Full));
    }

    [Fact]
    public async Task A_video_that_does_not_fit_is_refused_with_its_size_and_what_is_left()
    {
        var world = new World();
        world.Stored[world.FirstTeam] = StorageUnits.Gb(45);
        world.Open.Add(world.Upload(world.FirstTeam, StorageUnits.Gb(3)));

        await world.Space().EnsureRoomAsync(world.Club, world.License, StorageUnits.Gb(2), default);
        var error = await Assert.ThrowsAsync<ConflictException>(() =>
            world.Space().EnsureRoomAsync(world.Club, world.License, 2_500_000_000, default));

        Assert.Equal(ErrorCode.VideoClubStorageFull, error.Code);
        Assert.Contains("2,5 GB", error.Message);
        Assert.Contains("2 GB libres de 50 GB", error.Message);
    }

    [Fact]
    public async Task Expired_uploads_no_longer_hold_space_and_packs_add_their_gigabytes()
    {
        var world = new World();
        world.License.Subscribe(BillingInterval.Monthly, 0, "mock", "sub_1", "cus_1", Now);
        world.License.ChangeStoragePacks(2, Today, Now);
        world.Stored[world.FirstTeam] = StorageUnits.Gb(120);
        world.Open.Add(world.Upload(world.FirstTeam, StorageUnits.Gb(6), expired: true));

        var summary = await world.Space().DescribeAsync(world.Club, world.License, default);

        Assert.Equal((2, StorageUnits.Gb(150), StorageUnits.Gb(120)), (summary.PacksInEffect, summary.LimitBytes, summary.UsedBytes));
    }

    [Fact]
    public async Task Reducing_the_space_below_what_the_videos_take_is_refused()
    {
        var world = new World();
        world.Stored[world.FirstTeam] = StorageUnits.Gb(70);
        var settings = LicensingSettings.CreateDefault(Now);

        await world.Space().EnsureFitsAsync(world.Club, settings, 1, default);
        var error = await Assert.ThrowsAsync<ConflictException>(() => world.Space().EnsureFitsAsync(world.Club, settings, 0, default));

        Assert.Equal(ErrorCode.LicenseStorageTooSmall, error.Code);
        Assert.Contains("70 GB", error.Message);
    }

    private sealed class World
    {
        public Guid FirstTeam { get; } = Guid.NewGuid();
        public Guid SecondTeam { get; } = Guid.NewGuid();
        public Club Club { get; }
        public AccountLicense License { get; }
        public Dictionary<Guid, long> Stored { get; } = [];
        public List<OpenVideoUpload> Open { get; } = [];

        public World()
        {
            Club = Club.Register(Guid.NewGuid(), "CD Vallobín", Now);
            Club.AddTeam(FirstTeam, Now);
            Club.AddTeam(SecondTeam, Now);
            License = AccountLicense.StartForClub(Club.Id, Today, 30, Now);
        }

        public OpenVideoUpload Upload(Guid teamId, long sizeBytes, bool expired = false)
        {
            var started = expired ? Now.AddDays(-3) : Now;
            var session = VideoUploadSession.Begin(
                Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), VideoPart.Full, "partido.mp4", "video/mp4", sizeBytes,
                8 * 1024 * 1024, "fakedatos/clubs/cd-vallobin/x.mp4|up", started, TimeSpan.FromHours(24));
            return new OpenVideoUpload(session, teamId);
        }

        public ClubVideoSpace Space() => new(
            Stub<IMatchVideoStore>((method, args) => method switch
            {
                nameof(IMatchVideoStore.SizeByTeamAsync) => Task.FromResult<IReadOnlyDictionary<Guid, long>>(
                    Stored.Where(pair => ((IReadOnlyCollection<Guid>)args![0]!).Contains(pair.Key)).ToDictionary()),
                _ => throw new NotSupportedException(method),
            }),
            Stub<IVideoUploadStore>((method, args) => method switch
            {
                nameof(IVideoUploadStore.GetOpenByTeamsAsync) => Task.FromResult<IReadOnlyList<OpenVideoUpload>>(
                    Open.Where(u => !u.Session.IsExpired((DateTimeOffset)args![1]!)).ToList()),
                _ => throw new NotSupportedException(method),
            }),
            new Catalog(),
            new FixedClock(Now));
    }

    private sealed class Catalog : ILicensingCatalog
    {
        public Task<LicensingSettings> GetAsync(CancellationToken cancellationToken = default) => Task.FromResult(LicensingSettings.CreateDefault(Now));
        public void Invalidate() { }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static T Stub<T>(Func<string, object?[]?, object?> call) where T : class
    {
        var result = DispatchProxy.Create<T, PlayerInvitationTests.StoreProxy>();
        ((PlayerInvitationTests.StoreProxy)(object)result).Call = call;
        return result;
    }
}

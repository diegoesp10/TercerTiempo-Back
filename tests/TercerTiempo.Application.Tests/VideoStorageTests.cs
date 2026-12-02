using System.Text;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Abstractions.Videos;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Videos;
using TercerTiempo.Domain.Videos;
using TercerTiempo.Infrastructure.Videos;

namespace TercerTiempo.Application.Tests;

public class VideoObjectNamesTests
{
    [Theory]
    [InlineData("C.D. Vallobín", "cd-vallobin")]
    [InlineData("Real Titánico", "real-titanico")]
    [InlineData("U.D. Llanera «B»", "ud-llanera-b")]
    [InlineData("Peña L'Ostia", "pena-lostia")]
    [InlineData("  ---  ", "equipo")]
    public void Names_become_plain_ascii_folders(string name, string slug) =>
        Assert.Equal(slug, VideoObjectNames.Slug(name, "equipo"));

    [Fact]
    public void Stem_starts_with_the_local_date_so_the_folder_sorts_by_match()
    {
        // 23:30 UTC del 30 de noviembre ya es 1 de diciembre en Asturias.
        var kickoff = new DateTimeOffset(2026, 11, 30, 23, 30, 0, TimeSpan.Zero);
        Assert.Equal("2026-12-01-cd-vallobin-vs-astur-cf-1a-parte", VideoObjectNames.Stem("C.D. Vallobín", "Astur C.F.", kickoff, VideoPart.FirstHalf));
        Assert.Equal("2026-12-01-local-vs-visitante", VideoObjectNames.Stem("", "", kickoff, VideoPart.Full));
    }
}

public class VideoKeysTests
{
    [Fact]
    public void New_keys_keep_folder_and_name_and_never_repeat()
    {
        var name = new VideoObjectName("clubs/cd-vallobin", "2026-11-30-cd-vallobin-vs-astur", ".MP4");
        var first = VideoKeys.New(name);
        var second = VideoKeys.New(name);

        Assert.Matches("^clubs/cd-vallobin/2026-11-30-cd-vallobin-vs-astur-[0-9a-f]{12}\\.mp4$", first);
        Assert.NotEqual(first, second);
        Assert.True(VideoKeys.IsSafe(first));
    }

    [Fact]
    public void Odd_names_are_cleaned_and_can_never_reach_the_internal_folders()
    {
        Assert.Matches("^clubs/x/video-[0-9a-f]{12}\\.mp4$", VideoKeys.New(new VideoObjectName("/clubs/../X/", "", "exe!")));
        Assert.Matches("^a/partido-[0-9a-f]{12}\\.webm$", VideoKeys.New(new VideoObjectName("uploads/a", "partido", "webm")));
        Assert.DoesNotContain("processing", VideoKeys.New(new VideoObjectName("processing", "x", ".mp4")));
    }

    [Theory]
    [InlineData("0193f2c1a7b84e2f9c3d5e6f7a8b9c0d.mp4", true)]
    [InlineData("clubs/cd-vallobin/2026-11-30-a-vs-b-1a2b3c4d5e6f.mp4", true)]
    [InlineData("../secreto.txt", false)]
    [InlineData("clubs/../../etc/passwd", false)]
    [InlineData("/etc/passwd", false)]
    [InlineData("clubs\\x.mp4", false)]
    [InlineData("clubs//x.mp4", false)]
    [InlineData("C:/x.mp4", false)]
    [InlineData("", false)]
    public void Only_relative_keys_inside_the_storage_are_safe(string key, bool safe) => Assert.Equal(safe, VideoKeys.IsSafe(key));
}

public class VideoStorageOptionsTests
{
    [Fact]
    public void Disk_needs_nothing_and_r2_says_what_is_missing()
    {
        Assert.Null(new VideoStorageOptions().Problem(16));
        Assert.Contains("Provider", new VideoStorageOptions { Provider = "s4" }.Problem(16));

        var r2 = new VideoStorageOptions { Provider = "r2" };
        Assert.Contains("AccountId", r2.Problem(16));
        r2.R2.AccountId = "abc123";
        Assert.Contains("Bucket", r2.Problem(16));
        r2.R2.Bucket = "tercertiempo-videos";
        Assert.Contains("AccessKeyId", r2.Problem(16));
        r2.R2.AccessKeyId = "id";
        r2.R2.SecretAccessKey = "secreto";
        Assert.Null(r2.Problem(16));
        Assert.Contains("ChunkSizeMb", r2.Problem(4));
    }

    [Fact]
    public void The_endpoint_carries_the_jurisdiction_of_the_bucket()
    {
        Assert.Equal("https://abc123.eu.r2.cloudflarestorage.com/", new R2StorageOptions { AccountId = "abc123" }.Endpoint().ToString());
        Assert.Equal("https://abc123.r2.cloudflarestorage.com/", new R2StorageOptions { AccountId = "abc123", Jurisdiction = "" }.Endpoint().ToString());

        var local = new R2StorageOptions { ServiceUrl = "http://s3:8333", PublicServiceUrl = "http://127.0.0.1:8333" };
        Assert.Equal("http://s3:8333/", local.Endpoint().ToString());
        Assert.Equal("http://127.0.0.1:8333/", local.PublicEndpoint().ToString());
    }
}

public class FileSystemVideoStorageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "tt-videos-" + Guid.NewGuid().ToString("N"));
    private readonly FileSystemVideoStorage _storage;
    private static readonly VideoObjectName Name = new("clubs/cd-vallobin", "2026-11-30-cd-vallobin-vs-astur", ".mp4");

    public FileSystemVideoStorageTests() =>
        _storage = new FileSystemVideoStorage(Options.Create(new VideoOptions { Directory = _root }));

    [Fact]
    public async Task Chunked_upload_lands_in_the_club_folder_once_it_measures_what_was_announced()
    {
        var upload = await _storage.BeginUploadAsync(Name, "video/mp4", default);
        Assert.Equal(5, await _storage.AppendUploadAsync(upload, 0, Bytes("hola "), 0, 5, default));
        // Un trozo cortado no deja nada y el reintento entra limpio.
        Assert.Equal(0, await _storage.AppendUploadAsync(upload, 1, Bytes("mun"), 5, 5, default));
        Assert.Equal(5, await _storage.AppendUploadAsync(upload, 1, Bytes("mundo"), 5, 5, default));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _storage.CommitUploadAsync(upload, 11, default));
        var key = await _storage.CommitUploadAsync(upload, 10, default);

        Assert.StartsWith("clubs/cd-vallobin/2026-11-30-cd-vallobin-vs-astur-", key);
        Assert.Equal("hola mundo", await File.ReadAllTextAsync(Path.Combine(_root, key)));
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "uploads")));
    }

    [Fact]
    public async Task Uploads_started_before_the_folders_still_complete()
    {
        Directory.CreateDirectory(Path.Combine(_root, "uploads"));
        await File.WriteAllTextAsync(Path.Combine(_root, "uploads", "0193f2c1a7b84e2f9c3d5e6f7a8b9c0d.part"), "abc");

        var key = await _storage.CommitUploadAsync("uploads/0193f2c1a7b84e2f9c3d5e6f7a8b9c0d.part", 3, default);

        Assert.Equal("0193f2c1a7b84e2f9c3d5e6f7a8b9c0d.mp4", key);
        Assert.Equal("abc", await File.ReadAllTextAsync(Path.Combine(_root, key)));
    }

    [Fact]
    public async Task Listing_shows_the_saved_videos_but_not_uploads_work_or_analyses()
    {
        var saved = await _storage.SaveAsync(Bytes("vídeo"), 6, Name, "video/mp4", default);
        await File.WriteAllTextAsync(Path.Combine(_root, "antiguo.mp4"), "x");
        await _storage.BeginUploadAsync(Name, "video/mp4", default);
        await File.WriteAllTextAsync(_storage.NewWorkFile(".mp4"), "trabajo");
        Directory.CreateDirectory(Path.Combine(_root, "analysis", "abc"));
        await File.WriteAllTextAsync(Path.Combine(_root, "analysis", "abc", "acta.json"), "{}");

        var listed = new List<StoredVideoObject>();
        await foreach (var item in _storage.ListAsync(default)) listed.Add(item);

        Assert.Equal(["antiguo.mp4", saved], listed.Select(o => o.Key).Order(StringComparer.Ordinal));
        Assert.Equal(1, _storage.CleanWork());
    }

    [Fact]
    public async Task Compression_works_on_the_file_itself_and_publishes_into_the_folder()
    {
        var original = await _storage.SaveAsync(Bytes("original"), 8, Name, "video/webm", default);
        await using (var copy = await _storage.LocalCopyAsync(original, default))
            Assert.Equal(Path.Combine(_root, original.Replace('/', Path.DirectorySeparatorChar)), copy.Path);

        var work = _storage.NewWorkFile(".mp4");
        await File.WriteAllTextAsync(work, "comprimido");
        var key = await _storage.PublishAsync(work, Name, "video/mp4", default);

        Assert.False(File.Exists(work));
        Assert.Equal("comprimido", await File.ReadAllTextAsync(Path.Combine(_root, key)));
        Assert.Null(await _storage.DirectLinkAsync(key, new VideoLink("video/mp4", null), default));
    }

    [Fact]
    public async Task Keys_that_leave_the_folder_are_refused()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => _storage.OpenReadAsync("../fuera.mp4", default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _storage.DeleteAsync("clubs/../../fuera.mp4", default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _storage.CommitUploadAsync("clubs/x.mp4|../../a", 1, default));
    }

    private static MemoryStream Bytes(string text) => new(Encoding.UTF8.GetBytes(text));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}

public class AdminVideoStorageCheckTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "tt-videos-" + Guid.NewGuid().ToString("N"));
    private readonly FileSystemVideoStorage _storage;
    private readonly List<MatchVideo> _videos = [];
    private readonly List<VideoUploadSession> _uploads = [];
    private static readonly VideoObjectName Name = new("clubs/cd-vallobin", "2026-11-30-cd-vallobin-vs-astur", ".mp4");

    public AdminVideoStorageCheckTests() =>
        _storage = new FileSystemVideoStorage(Options.Create(new VideoOptions { Directory = _root }));

    [Fact]
    public async Task The_check_finds_files_without_video_and_videos_without_file()
    {
        var used = await SavedAsync("usado", daysOld: 3);
        var oldOrphan = await SavedAsync("sobrante viejo", daysOld: 2);
        var recentOrphan = await SavedAsync("recién comprimido", daysOld: 0);
        var uploading = await UploadAboutToCloseAsync();
        _videos.Add(Video(used));
        var lost = Video("clubs/cd-vallobin/2026-11-01-a-vs-b-000000000000.mp4");
        _videos.Add(lost);

        var check = await new CheckVideoStorageHandler(new AdminUser(), VideoStore(), UploadStore(), _storage, TimeProvider.System)
            .Handle(new CheckVideoStorageQuery(), default);

        Assert.Equal("disk", check.Storage.Provider);
        Assert.Equal(4, check.Files);
        var orphans = check.Orphans.ToDictionary(o => o.Key, o => o.CanDelete);
        Assert.Equal(2, orphans.Count);
        Assert.True(orphans[oldOrphan]);
        Assert.False(orphans[recentOrphan]);
        Assert.False(orphans.ContainsKey(uploading));
        Assert.Equal(lost.Id, Assert.Single(check.Missing).VideoId);
    }

    [Fact]
    public async Task Only_old_files_without_video_are_deleted_and_each_key_is_checked_again()
    {
        var used = await SavedAsync("usado", daysOld: 3);
        var oldOrphan = await SavedAsync("sobrante viejo", daysOld: 2);
        var recentOrphan = await SavedAsync("recién comprimido", daysOld: 0);
        _videos.Add(Video(used));

        var result = await new DeleteOrphanVideoFilesHandler(new AdminUser(), VideoStore(), UploadStore(), _storage, TimeProvider.System)
            .Handle(new DeleteOrphanVideoFilesCommand([oldOrphan, recentOrphan, used, "clubs/no-esta.mp4", "../fuera.mp4"]), default);

        Assert.Equal(1, result.Deleted);
        Assert.Equal("sobrante viejo".Length, result.FreedBytes);
        Assert.Equal([recentOrphan, used, "clubs/no-esta.mp4", "../fuera.mp4"], result.Skipped);
        Assert.False(File.Exists(PathOf(oldOrphan)));
        Assert.True(File.Exists(PathOf(recentOrphan)));
        Assert.True(File.Exists(PathOf(used)));
    }

    [Fact]
    public async Task Only_the_administrator_sees_the_storage()
    {
        var user = new AdminUser(Admin: false);
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            new CheckVideoStorageHandler(user, VideoStore(), UploadStore(), _storage, TimeProvider.System).Handle(new CheckVideoStorageQuery(), default));
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            new DeleteOrphanVideoFilesHandler(user, VideoStore(), UploadStore(), _storage, TimeProvider.System).Handle(new DeleteOrphanVideoFilesCommand(["x.mp4"]), default));
    }

    private async Task<string> SavedAsync(string content, int daysOld)
    {
        var key = await _storage.SaveAsync(new MemoryStream(Encoding.UTF8.GetBytes(content)), Encoding.UTF8.GetByteCount(content), Name, "video/mp4", default);
        File.SetLastWriteTimeUtc(PathOf(key), DateTime.UtcNow.AddDays(-daysOld));
        return key;
    }

    // Una subida cerrada en el almacén cuyo vídeo aún no se ha guardado: su archivo no es un sobrante.
    private async Task<string> UploadAboutToCloseAsync()
    {
        var uploadKey = await _storage.BeginUploadAsync(Name, "video/mp4", default);
        await _storage.AppendUploadAsync(uploadKey, 0, new MemoryStream([1, 2, 3]), 0, 3, default);
        _uploads.Add(VideoUploadSession.Begin(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), VideoPart.Full, "partido.mp4", "video/mp4", 50L * 1024 * 1024,
            16 * 1024 * 1024, uploadKey, DateTimeOffset.UtcNow, TimeSpan.FromHours(24)));
        var key = await _storage.CommitUploadAsync(uploadKey, 3, default);
        File.SetLastWriteTimeUtc(PathOf(key), DateTime.UtcNow.AddDays(-2));
        return key;
    }

    private static MatchVideo Video(string key) =>
        MatchVideo.Upload(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), VideoPart.Full,
            "CD Vallobín vs Astur 30-11-2026", "partido.mp4", "video/mp4", 50L * 1024 * 1024, key, DateTimeOffset.UtcNow.AddDays(-3));

    private string PathOf(string key) => Path.Combine(_root, key.Replace('/', Path.DirectorySeparatorChar));

    private IMatchVideoStore VideoStore() => Stub<IMatchVideoStore>((method, _) => method == nameof(IMatchVideoStore.GetAllAsync)
        ? Task.FromResult<IReadOnlyList<MatchVideo>>(_videos)
        : throw new NotSupportedException(method));

    private IVideoUploadStore UploadStore() => Stub<IVideoUploadStore>((method, _) => method == nameof(IVideoUploadStore.GetAllAsync)
        ? Task.FromResult<IReadOnlyList<VideoUploadSession>>(_uploads)
        : throw new NotSupportedException(method));

    private static T Stub<T>(Func<string, object?[]?, object?> call) where T : class
    {
        var stub = System.Reflection.DispatchProxy.Create<T, PlayerInvitationTests.StoreProxy>();
        ((PlayerInvitationTests.StoreProxy)(object)stub).Call = call;
        return stub;
    }

    private sealed record AdminUser(bool Admin = true) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public Guid? UserId { get; } = Guid.NewGuid();
        public AccountType? AccountType => null;
        public Guid? PlayerId => null;
        public Guid? CoachId => null;
        public Guid? ClubId => null;
        public bool IsAdmin => Admin;
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}

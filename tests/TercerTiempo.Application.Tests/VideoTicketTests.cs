using System.Reflection;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Videos;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Videos;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Videos;
using TercerTiempo.Infrastructure.Videos;

namespace TercerTiempo.Application.Tests;

public class VideoTicketTests
{
    [Fact]
    public async Task Playback_ticket_does_not_download_but_a_download_ticket_does()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var tickets = new MemoryVideoTickets(cache, Options.Create(new VideoOptions()), TimeProvider.System);
        var video = MatchVideo.Upload(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            VideoPart.Full, "Partido", "video.webm", "video/webm", 2048, "video.webm", DateTimeOffset.UtcNow);
        var videos = Proxy<IMatchVideoStore>((_, _) => Task.FromResult<MatchVideo?>(video));
        var storage = Proxy<IVideoStorage>((method, _) => method == nameof(IVideoStorage.DirectLinkAsync)
            ? Task.FromResult<Uri?>(null)
            : Task.FromResult<Stream>(new MemoryStream([1, 2, 3])));
        var handler = new OpenVideoStreamHandler(tickets, videos, storage);

        var playback = tickets.Issue(video.Id, Guid.NewGuid()).Ticket;
        var stream = await handler.Handle(new(video.Id, playback), default);
        Assert.Null(stream.Redirect);
        await stream.Content!.DisposeAsync();
        var denied = await Assert.ThrowsAsync<ForbiddenException>(() => handler.Handle(new(video.Id, playback, Download: true), default));
        Assert.Equal(ErrorCode.VideoDownloadDenied, denied.Code);

        var download = tickets.Issue(video.Id, Guid.NewGuid(), download: true).Ticket;
        var file = await handler.Handle(new(video.Id, download, Download: true), default);
        Assert.Equal("video.webm", file.FileName);
        await file.Content!.DisposeAsync();
    }

    // Con R2 el archivo no pasa por el servicio: se manda al navegador al enlace firmado, que para descargar lleva el nombre
    // del partido y para ver no.
    [Fact]
    public async Task With_direct_links_the_file_is_not_opened_and_the_browser_is_sent_to_the_link()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var tickets = new MemoryVideoTickets(cache, Options.Create(new VideoOptions()), TimeProvider.System);
        var video = MatchVideo.Upload(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            VideoPart.Full, "Partido", "Vallobín vs Astur 30-11-2026.mp4", "video/mp4", 2048, "clubs/cd-vallobin/2026-11-30-a-vs-b-1a2b3c4d5e6f.mp4", DateTimeOffset.UtcNow);
        var videos = Proxy<IMatchVideoStore>((_, _) => Task.FromResult<MatchVideo?>(video));
        var links = new List<VideoLink>();
        var storage = Proxy<IVideoStorage>((method, args) =>
        {
            Assert.Equal(nameof(IVideoStorage.DirectLinkAsync), method);
            Assert.Equal(video.StorageKey, args![0]);
            links.Add((VideoLink)args[1]!);
            return Task.FromResult<Uri?>(new Uri("https://cuenta.eu.r2.cloudflarestorage.com/videos/firmado"));
        });
        var handler = new OpenVideoStreamHandler(tickets, videos, storage);

        var watch = await handler.Handle(new(video.Id, tickets.Issue(video.Id, Guid.NewGuid()).Ticket), default);
        var download = await handler.Handle(new(video.Id, tickets.Issue(video.Id, Guid.NewGuid(), download: true).Ticket, Download: true), default);

        Assert.Null(watch.Content);
        Assert.Equal("https://cuenta.eu.r2.cloudflarestorage.com/videos/firmado", watch.Redirect!.AbsoluteUri);
        Assert.NotNull(download.Redirect);
        Assert.Equal([new VideoLink("video/mp4", null), new VideoLink("video/mp4", "Vallobín vs Astur 30-11-2026.mp4")], links);
    }

    [Fact]
    public async Task Ticket_cannot_be_used_on_another_video_route()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var tickets = new MemoryVideoTickets(cache, Options.Create(new VideoOptions()), TimeProvider.System);
        var ticket = tickets.Issue(Guid.NewGuid(), Guid.NewGuid()).Ticket;
        var handler = new OpenVideoStreamHandler(tickets, null!, null!);
        await Assert.ThrowsAsync<ForbiddenException>(() => handler.Handle(new(Guid.NewGuid(), ticket), default));
    }

    private static T Proxy<T>(Func<string, object?[]?, object?> call) where T : class
    {
        var result = DispatchProxy.Create<T, PlayerInvitationTests.StoreProxy>();
        ((PlayerInvitationTests.StoreProxy)(object)result).Call = call;
        return result;
    }
}

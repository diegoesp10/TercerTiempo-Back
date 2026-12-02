using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Videos;
using TercerTiempo.Application.Videos.Analysis;
using TercerTiempo.Hosting;
using TercerTiempo.Infrastructure.Videos;
using TercerTiempo.Infrastructure.Videos.AnalysisWorker;

namespace TercerTiempo.Application.Tests;

// El trabajador de análisis en el equipo con la GPU: solo habla con /media/analyzer por HTTPS.
public class AnalysisWorkerTests
{
    [Theory]
    [InlineData("https://tercertiempo.es", "https://tercertiempo.es/")]
    [InlineData("https://app.example.com/tt/", "https://app.example.com/tt/")]
    [InlineData("http://127.0.0.1:8180", "http://127.0.0.1:8180/")]
    [InlineData("http://localhost:8180", "http://localhost:8180/")]
    [InlineData("http://pruebas-sesion.localhost:8180", "http://pruebas-sesion.localhost:8180/")]
    [InlineData("http://tercertiempo.es", null)]
    [InlineData("https://usuario:clave@tercertiempo.es", null)]
    [InlineData("https://tercertiempo.es/?a=1", null)]
    [InlineData("ftp://tercertiempo.es", null)]
    [InlineData("", null)]
    public void The_key_only_travels_unencrypted_inside_this_computer(string server, string? expected) =>
        Assert.Equal(expected, AnalysisWorkerRegistration.ServerAddress(server)?.ToString());

    [Fact]
    public async Task Every_call_carries_the_key_and_the_process_and_hangs_from_the_address_of_the_app()
    {
        var server = new FakeServer((_, _) => Json(HttpStatusCode.OK, """{ "command": "Pause" }"""));
        var client = Client(server);

        Assert.Equal(AnalyzerCommand.Pause, await client.ReportAsync(Guid.Empty, new AnalyzerReport(10), default));

        var seen = server.Seen.Single();
        Assert.Equal(("POST", $"https://app.example.com/tt/media/analyzer/jobs/{Guid.Empty}/report"), (seen.Method, seen.Uri));
        Assert.Equal(("Analyzer clave-del-trabajador", AnalyzerInstance.Current), (seen.Authorization, seen.Instance));
    }

    [Fact]
    public async Task Nothing_in_the_queue_is_no_job_and_a_full_one_brings_everything_the_analyzer_needs()
    {
        var job = WorkerWorld.Job();
        var server = new FakeServer((_, n) => n == 1
            ? new HttpResponseMessage(HttpStatusCode.NoContent)
            : Json(HttpStatusCode.OK, System.Text.Json.JsonSerializer.Serialize(job, AnalyzerApiClient.JsonOptions)));
        var client = Client(server);

        Assert.Null(await client.ClaimAsync(default));
        var claimed = await client.ClaimAsync(default);

        Assert.Equal((job.AnalysisId, job.Label, job.Video.DownloadPath, job.JobRunId), (claimed!.AnalysisId, claimed.Label, claimed.Video.DownloadPath, claimed.JobRunId));
    }

    [Fact]
    public async Task Too_many_calls_waits_what_the_server_says_and_tries_again()
    {
        var server = new FakeServer((_, n) => n == 1
            ? new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(1)) } }
            : Json(HttpStatusCode.OK, """{ "recovered": 2 }"""));

        var response = await Client(server).HeartbeatAsync(new AnalyzerHeartbeatRequest(DateTimeOffset.UtcNow, Fresh: true), default);

        Assert.Equal((2, 2), (response.Recovered, server.Seen.Count));
    }

    [Fact]
    public async Task A_rejected_key_a_passing_error_and_a_refused_result_are_told_apart()
    {
        var status = HttpStatusCode.Unauthorized;
        var body = "";
        var server = new FakeServer((_, _) => Json(status, body));
        var client = Client(server);

        await Assert.ThrowsAsync<AnalyzerKeyRejectedException>(() => client.ClaimAsync(default));

        status = HttpStatusCode.ServiceUnavailable;
        body = """{ "title": "No disponible", "detail": "Se está reiniciando" }""";
        var passing = await Assert.ThrowsAsync<AnalyzerServerException>(() => client.ClaimAsync(default));
        Assert.True(passing.Transient);
        Assert.Contains("Se está reiniciando", passing.Message);

        status = HttpStatusCode.BadRequest;
        body = """{ "title": "Datos no válidos", "errors": { "Crops": ["Los recortes juntos no pueden pasar de 12 MB."] } }""";
        var refused = await Assert.ThrowsAsync<AnalyzerServerException>(() => client.CompleteAsync(Guid.Empty, VideoAnalysisSamples.Result(null), default));
        Assert.False(refused.Transient);
        Assert.Contains("12 MB", refused.Message);
    }

    [Fact]
    public async Task A_cut_download_goes_on_where_it_stopped_and_a_complete_one_is_not_asked_again()
    {
        using var disk = new TempFolder();
        var video = Enumerable.Range(0, 1000).Select(i => (byte)i).ToArray();
        var server = new FakeServer((request, n) =>
        {
            if (n == 1)
            {
                // Se corta a los 400 bytes de los 1000 que anuncia.
                var cut = new ByteArrayContent(video[..400]);
                cut.Headers.ContentLength = video.Length;
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = cut };
            }
            var from = (int)request.Headers.Range!.Ranges.Single().From!.Value;
            var rest = new ByteArrayContent(video[from..]);
            rest.Headers.ContentRange = new ContentRangeHeaderValue(from, video.Length - 1, video.Length);
            return new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = rest };
        });
        var client = Client(server);
        var part = Path.Combine(disk.Path, "video.part");
        var job = WorkerWorld.Job(size: video.Length);

        var cut = await Assert.ThrowsAsync<AnalyzerServerException>(() => client.DownloadAsync(job, part, null, default));
        Assert.True(cut.Transient);
        Assert.Equal(400, new FileInfo(part).Length);

        Assert.Equal(1000, await client.DownloadAsync(job, part, null, default));
        Assert.Equal(video, File.ReadAllBytes(part));
        Assert.Equal(("GET", "https://app.example.com/tt/media/videos/x/analysis/download?expires=1&signature=a", "bytes=400-"),
            (server.Seen[1].Method, server.Seen[1].Uri, server.Seen[1].Range));

        // Ya estaba entero: el servidor contesta 416 con el tamaño y no se baja nada más.
        server.Respond = (_, _) => new HttpResponseMessage(HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            Content = new ByteArrayContent([]) { Headers = { ContentRange = new ContentRangeHeaderValue(video.Length) } },
        };
        Assert.Equal(1000, await client.DownloadAsync(job, part, null, default));

        server.Respond = (_, _) => new HttpResponseMessage(HttpStatusCode.NotFound);
        await Assert.ThrowsAsync<AnalyzerJobGoneException>(() => client.DownloadAsync(job, Path.Combine(disk.Path, "otro.part"), null, default));
    }

    [Fact]
    public async Task What_the_analyzer_tells_reaches_the_server_without_making_it_wait_and_nothing_is_lost_on_a_cut()
    {
        var api = new FakeAnalyzerApi();
        api.ReportFailures.Enqueue(new AnalyzerServerException(null, "No se llega al servidor", transient: true));
        await using var reporter = new JobReporter(api, WorkerWorld.Job(), new VideoAnalysisControl(), WorkerWorld.Fast, TimeProvider.System, NullLogger.Instance);
        reporter.Start();

        Assert.True(reporter.OnUpdateAsync(new VideoAnalysisUpdate(Log: "Cargando los detectores"), default).IsCompletedSuccessfully);
        await reporter.OnUpdateAsync(new VideoAnalysisUpdate(Percent: 10, Live: new VideoAnalysisLive("tracking", false)), default);
        await reporter.OnUpdateAsync(new VideoAnalysisUpdate(Percent: 30), default);
        await reporter.OnUpdateAsync(new VideoAnalysisUpdate(Percent: 20), default);

        await WaitFor(() => api.LogLines.Contains("Cargando los detectores") && api.ReportsCopy.Any(r => r.Percent == 30));
        Assert.Single(api.LogLines, l => l == "Cargando los detectores");
        Assert.DoesNotContain(api.ReportsCopy, r => r.Percent == 20);
    }

    [Fact]
    public async Task The_answers_pause_resume_or_stop_the_analysis()
    {
        var api = new FakeAnalyzerApi();
        var answer = new StrongBox<AnalyzerCommand>(AnalyzerCommand.Pause);
        api.Answer = _ => answer.Value;
        var control = new VideoAnalysisControl();
        await using var reporter = new JobReporter(api, WorkerWorld.Job(), control, WorkerWorld.Fast, TimeProvider.System, NullLogger.Instance);
        reporter.Start();

        await WaitFor(() => control.Paused);
        answer.Value = AnalyzerCommand.Continue;
        await WaitFor(() => !control.Paused);
        answer.Value = AnalyzerCommand.Stop;
        await WaitFor(() => reporter.Stopped.IsCancellationRequested);
    }

    [Fact]
    public async Task The_last_lines_go_out_before_the_result_twenty_at_a_time()
    {
        var api = new FakeAnalyzerApi();
        await using var reporter = new JobReporter(api, WorkerWorld.Job(), new VideoAnalysisControl(), WorkerWorld.Fast, TimeProvider.System, NullLogger.Instance);
        for (var i = 1; i <= 45; i++) reporter.Log($"Línea {i}");

        await reporter.FlushAsync(default);

        Assert.Equal([20, 20, 5], api.ReportsCopy.Select(r => r.Log!.Count));
        Assert.Equal("Línea 45", api.LogLines.Last());
    }

    [Fact]
    public async Task With_everything_on_one_computer_the_video_is_read_from_the_shared_folder_and_the_result_goes_back_with_its_models()
    {
        using var disk = new TempFolder();
        var world = new WorkerWorld(disk, sharedVideo: true);
        world.Analyzer.Run = VideoAnalysisSamples.Run() with { Models = [new VideoAnalysisModel("balon", "RF-DETR Medium", "rfdetr-balon-20261117-v2", "PyTorch", "7ac16f16")] };
        world.Analyzer.Updates = [new(Log: "Equipos separados"), new(Percent: 50, Live: new VideoAnalysisLive("tracking", false))];
        var job = WorkerWorld.Job();

        await world.Runner.RunAsync(job, default);

        Assert.Equal(Path.Combine(world.SharedFolder!, "comprimido.mp4"), world.Analyzer.Request!.VideoPath);
        Assert.Equal(Path.Combine(world.SharedFolder!, "analysis", job.VideoId.ToString("N")), world.Analyzer.Request.OutputFolder);
        Assert.Equal(("CD Vallobín", "Real Titánico", (decimal?)100m), (world.Analyzer.Request.OurTeam, world.Analyzer.Request.RivalTeam, world.Analyzer.Request.PitchLengthM));
        Assert.Equal(0, world.Api.Downloads);
        var result = Assert.Single(world.Api.Results);
        Assert.Equal(($"analysis/{job.VideoId:N}", job.JobRunId, "Ojeador", "7ac16f16"), (result.OutputPath, result.JobRunId, result.AnalyzerName, result.Models.Single().Fingerprint));
        Assert.Equal([696, 781], result.Crops.Select(c => c.Tracklet));
        Assert.Contains("Equipos separados", world.Api.LogLines);
        Assert.Empty(world.Api.Failures);
    }

    [Fact]
    public async Task On_another_computer_the_video_is_downloaded_once_and_kept_for_the_next_analysis()
    {
        using var disk = new TempFolder();
        var world = new WorkerWorld(disk);
        world.Api.VideoBytes = [1, 2, 3, 4, 5, 6, 7, 8];
        world.Api.DownloadFailures.Enqueue(new AnalyzerServerException(null, "se cortó la descarga", transient: true));
        world.Analyzer.Run = VideoAnalysisSamples.Run();
        var job = WorkerWorld.Job(size: 8);
        // Lo que quedara de otro archivo del mismo vídeo ya no sirve.
        Directory.CreateDirectory(world.Copies.DownloadFolder(job.VideoId));
        var old = Path.Combine(world.Copies.DownloadFolder(job.VideoId), "original.webm");
        File.WriteAllBytes(old, [9]);

        await world.Runner.RunAsync(job, default);

        var video = Path.Combine(world.Copies.DownloadFolder(job.VideoId), "comprimido.mp4");
        Assert.Equal((video, world.Copies.OutputFolder(job.VideoId)), (world.Analyzer.Request!.VideoPath, world.Analyzer.Request.OutputFolder));
        Assert.Equal(world.Api.VideoBytes, File.ReadAllBytes(video));
        Assert.False(File.Exists(old));
        Assert.Equal(2, world.Api.Downloads);
        Assert.Equal($"analisis/{job.VideoId:N}", world.Api.Results.Single().OutputPath);
        Assert.Contains(world.Api.LogLines, l => l.StartsWith("Bajando el vídeo al equipo del analizador"));
        Assert.Contains("Vídeo bajado en menos de un minuto.", world.Api.LogLines);

        // Volver a analizarlo no lo baja otra vez.
        await world.Runner.RunAsync(job with { AnalysisId = Guid.NewGuid() }, default);
        Assert.Equal(2, world.Api.Downloads);
    }

    [Fact]
    public async Task When_the_server_says_stop_the_analyzer_is_cut_nothing_is_delivered_and_its_run_is_closed()
    {
        using var disk = new TempFolder();
        var world = new WorkerWorld(disk, sharedVideo: true);
        world.Analyzer.Run = VideoAnalysisSamples.Run();
        var cut = false;
        world.Analyzer.WhileRunning = async (_, token) =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), token);
            }
            catch (OperationCanceledException)
            {
                cut = true;
                throw;
            }
        };
        world.Api.Answer = _ => AnalyzerCommand.Stop;
        var job = WorkerWorld.Job();

        await world.Runner.RunAsync(job, default);

        Assert.True(cut);
        Assert.Empty(world.Api.Results);
        Assert.Empty(world.Api.Failures);
        // Solo el aviso de que ha parado, para que el servidor cierre su ejecución en «Trabajos».
        Assert.Equal(job.JobRunId, Assert.Single(world.Api.Releases).JobRunId);
    }

    [Fact]
    public async Task A_pause_from_the_app_reaches_the_analyzer_and_so_does_the_resume()
    {
        using var disk = new TempFolder();
        var world = new WorkerWorld(disk, sharedVideo: true);
        world.Analyzer.Run = VideoAnalysisSamples.Run();
        var answer = new StrongBox<AnalyzerCommand>(AnalyzerCommand.Continue);
        world.Api.Answer = _ => answer.Value;
        var timeline = new List<bool>();
        world.Analyzer.WhileRunning = async (control, token) =>
        {
            // Pausado ya al pedirlo: empieza parado hasta que lo reanudan.
            timeline.Add(control.Paused);
            await WaitFor(() => !control.Paused, token);
            answer.Value = AnalyzerCommand.Pause;
            await WaitFor(() => control.Paused, token);
            timeline.Add(control.Paused);
            answer.Value = AnalyzerCommand.Continue;
            await WaitFor(() => !control.Paused, token);
            timeline.Add(control.Paused);
        };

        await world.Runner.RunAsync(WorkerWorld.Job(paused: true), default);

        Assert.Equal([true, true, false], timeline);
        Assert.Single(world.Api.Results);
    }

    [Fact]
    public async Task A_failure_of_the_analysis_itself_is_definitive_and_a_passing_one_is_not()
    {
        using var disk = new TempFolder();
        var world = new WorkerWorld(disk, sharedVideo: true);
        var job = WorkerWorld.Job();
        world.Analyzer.Failure = new VideoAnalysisException("Este equipo no tiene una GPU que el analizador pueda usar (torch no ve CUDA): el vídeo no se analiza.");

        await world.Runner.RunAsync(job, default);
        world.Analyzer.Failure = new IOException("El disco se llenó");
        await world.Runner.RunAsync(job, default);

        Assert.Equal([(job.JobRunId, true), (job.JobRunId, false)], world.Api.Failures.Select(f => (f.JobRunId, f.Definitive)));
        Assert.StartsWith("Este equipo no tiene una GPU", world.Api.Failures[0].Message);
        Assert.Equal("El disco se llenó", world.Api.Failures[1].Message);
        Assert.Empty(world.Api.Results);
    }

    [Fact]
    public async Task Shutting_down_mid_analysis_gives_the_video_back_to_the_queue()
    {
        using var disk = new TempFolder();
        var world = new WorkerWorld(disk, sharedVideo: true);
        var job = WorkerWorld.Job();
        using var stopping = new CancellationTokenSource();
        world.Analyzer.WhileRunning = async (_, token) =>
        {
            await stopping.CancelAsync();
            await Task.Delay(TimeSpan.FromSeconds(30), token);
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => world.Runner.RunAsync(job, stopping.Token));

        Assert.Equal(job.JobRunId, Assert.Single(world.Api.Releases).JobRunId);
        Assert.Empty(world.Api.Results);
        Assert.Empty(world.Api.Failures);
    }

    [Fact]
    public async Task The_result_is_delivered_again_after_a_passing_error_and_a_refused_one_ends_as_a_failure()
    {
        using var disk = new TempFolder();
        var world = new WorkerWorld(disk, sharedVideo: true);
        world.Analyzer.Run = VideoAnalysisSamples.Run();
        var job = WorkerWorld.Job();
        world.Api.CompleteFailures.Enqueue(new AnalyzerServerException(503, "El servidor contestó 503: se está reiniciando", transient: true));

        await world.Runner.RunAsync(job, default);

        Assert.Equal((1, 2), (world.Api.Results.Count, world.Api.CompleteCalls));
        Assert.Empty(world.Api.Failures);

        world.Api.CompleteFailures.Enqueue(new AnalyzerServerException(400, "El servidor contestó 400: la propuesta es de la versión 3", transient: false));
        await world.Runner.RunAsync(job, default);

        var failure = Assert.Single(world.Api.Failures);
        Assert.True(failure.Definitive);
        Assert.StartsWith("El servidor no aceptó el resultado del análisis", failure.Message);
    }

    [Fact]
    public async Task Crops_that_do_not_fit_in_one_request_are_left_out()
    {
        using var disk = new TempFolder();
        var world = new WorkerWorld(disk, sharedVideo: true);
        var crops = Enumerable.Range(1, 30).ToDictionary(i => i, _ => new byte[AnalyzerProtocol.MaxCropBytes]);
        crops[100] = new byte[AnalyzerProtocol.MaxCropBytes + 1];
        world.Analyzer.Run = VideoAnalysisSamples.Run() with { Crops = crops };

        await world.Runner.RunAsync(WorkerWorld.Job(), default);

        var result = world.Api.Results.Single();
        Assert.Equal(Enumerable.Range(1, 24), result.Crops.Select(c => c.Tracklet));
        Assert.True(result.Crops.Sum(c => (long)c.Content.Length) <= AnalyzerProtocol.MaxCropsTotalBytes);
    }

    [Fact]
    public async Task A_video_the_server_does_not_hand_over_goes_back_to_the_queue_unless_the_analysis_is_no_longer_its_own()
    {
        using var disk = new TempFolder();
        var world = new WorkerWorld(disk);
        world.Api.DownloadGone = true;
        var job = WorkerWorld.Job();

        await world.Runner.RunAsync(job, default);

        var failure = Assert.Single(world.Api.Failures);
        Assert.False(failure.Definitive);
        Assert.StartsWith("No se pudo bajar el vídeo del servidor", failure.Message);

        world.Api.Answer = _ => AnalyzerCommand.Stop;
        await world.Runner.RunAsync(job, default);
        Assert.Single(world.Api.Failures);
        Assert.Single(world.Api.Releases);
    }

    [Fact]
    public void A_storage_key_outside_the_shared_folder_is_never_read()
    {
        using var disk = new TempFolder();
        var world = new WorkerWorld(disk, sharedVideo: true);
        File.WriteAllBytes(Path.Combine(disk.Path, "secreto.mp4"), [1]);

        Assert.NotNull(world.Copies.Shared(WorkerWorld.Job()));
        Assert.Null(world.Copies.Shared(WorkerWorld.Job(key: "../secreto.mp4")));
        Assert.Null(world.Copies.Shared(WorkerWorld.Job(key: "no-existe.mp4")));
    }

    [Fact]
    public async Task The_copies_of_the_videos_the_club_deleted_are_removed_and_nothing_else()
    {
        using var disk = new TempFolder();
        var world = new WorkerWorld(disk);
        var deleted = Guid.NewGuid();
        var kept = Guid.NewGuid();
        Directory.CreateDirectory(world.Copies.DownloadFolder(deleted));
        Directory.CreateDirectory(world.Copies.OutputFolder(deleted));
        Directory.CreateDirectory(world.Copies.DownloadFolder(kept));
        var other = Path.Combine(world.Copies.WorkDirectory, AnalyzerLocalCopies.DownloadsFolder, "no-es-un-video");
        Directory.CreateDirectory(other);
        world.Api.Gone = ids => ids.Where(id => id == deleted).ToList();

        await world.Copies.CleanUpAsync(default);

        Assert.False(Directory.Exists(world.Copies.DownloadFolder(deleted)));
        Assert.False(Directory.Exists(world.Copies.OutputFolder(deleted)));
        Assert.True(Directory.Exists(world.Copies.DownloadFolder(kept)));
        Assert.True(Directory.Exists(other));
        Assert.Equal(new[] { deleted, kept }.Order(), Assert.Single(world.Api.GoneAsked).Order());
    }

    [Fact]
    public async Task The_worker_introduces_itself_analyzes_what_it_is_given_and_says_goodbye_when_stopped()
    {
        using var disk = new TempFolder();
        var world = new WorkerWorld(disk, sharedVideo: true);
        world.Analyzer.Run = VideoAnalysisSamples.Run();
        world.Api.Jobs.Enqueue(WorkerWorld.Job());
        var service = world.Service();

        await service.StartAsync(default);
        await WaitFor(() => world.Api.Results.Count == 1);
        await service.StopAsync(default);

        Assert.True(world.Api.FirstFresh);
        Assert.Equal(1, world.Api.Forgotten);
    }

    [Fact]
    public void A_signed_link_is_valid_for_its_video_until_it_expires_and_survives_a_restart_with_the_same_key()
    {
        var now = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
        var video = Guid.NewGuid();
        const string secret = "clave-de-jwt-de-al-menos-treinta-y-dos-caracteres";
        var (expires, signature) = AnalysisWorld.LinkParts(Links(secret).Create(video, now.AddHours(6)));

        Assert.True(Links(secret).IsValid(video, expires, signature, now));
        Assert.False(Links("otra-clave-de-jwt-de-al-menos-treinta-y-dos-caracteres").IsValid(video, expires, signature, now));
        Assert.False(Links(secret).IsValid(video, expires, signature, now.AddHours(6).AddSeconds(1)));
        Assert.False(Links(secret).IsValid(video, expires, new string('0', 200), now));

        static AnalyzerVideoLinks Links(string key) => new(Options.Create(new TercerTiempo.Infrastructure.Identity.JwtOptions { Key = key }));
    }

    [Fact]
    public async Task Only_a_key_whose_fingerprint_the_server_knows_gets_in_and_never_a_user_token()
    {
        var ok = await Authenticate($"Analyzer {LocalKey}", "EQUIPO-GPU:4242");
        Assert.True(ok.Succeeded);
        Assert.Equal(new AnalyzerCaller("local", "EQUIPO-GPU:4242"), ok.Principal!.AnalyzerCaller());

        Assert.False((await Authenticate("Analyzer otra-clave", "EQUIPO-GPU:4242")).Succeeded);
        Assert.False((await Authenticate("Analyzer " + new string('a', 300), null)).Succeeded);
        Assert.True((await Authenticate("Bearer eyJhbGciOiJIUzI1NiJ9.e30.x", null)).None);
        Assert.True((await Authenticate(null, null)).None);

        // Una cabecera de proceso rara no se cuela en el identificador del trabajador.
        Assert.Equal("local@desconocido:0", (await Authenticate($"Analyzer {LocalKey}", "equipo con espacios:1; otra")).Principal!.AnalyzerCaller().WorkerId);
    }

    private const string LocalKey = "tt-clave-de-pruebas-del-trabajador";

    private static async Task<AuthenticateResult> Authenticate(string? authorization, string? instance)
    {
        // La huella en mayúsculas también vale (la configuración la puede traer así).
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(LocalKey)));
        var analysis = new VideoAnalysisOptions { Workers = [new() { Name = "nube", KeyHash = "00" }, new() { Name = "local", KeyHash = hash }] };
        var handler = new AnalyzerAuthenticationHandler(new FixedMonitor<AuthenticationSchemeOptions>(new()), NullLoggerFactory.Instance, UrlEncoder.Default,
            new FixedMonitor<VideoAnalysisOptions>(analysis));
        var context = new DefaultHttpContext();
        if (authorization is not null) context.Request.Headers.Authorization = authorization;
        if (instance is not null) context.Request.Headers[AnalyzerProtocol.InstanceHeader] = instance;
        await handler.InitializeAsync(new AuthenticationScheme(AnalyzerProtocol.Scheme, null, typeof(AnalyzerAuthenticationHandler)), context);
        return await handler.AuthenticateAsync();
    }

    private static AnalyzerApiClient Client(FakeServer server)
    {
        var http = new HttpClient(server);
        AnalysisWorkerRegistration.Configure(http, new AnalysisWorkerOptions { Server = "https://app.example.com/tt", Key = "clave-del-trabajador" });
        return new AnalyzerApiClient(http, WorkerWorld.Fast, NullLogger<AnalyzerApiClient>.Instance);
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    internal static async Task WaitFor(Func<bool> condition, CancellationToken cancellationToken = default)
    {
        var limit = DateTime.UtcNow.AddSeconds(15);
        while (!condition())
        {
            if (DateTime.UtcNow > limit) throw new TimeoutException("No llegó a pasar a tiempo");
            await Task.Delay(20, cancellationToken);
        }
    }

    private sealed class FixedMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;
        public T Get(string? name) => value;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    private sealed record SeenRequest(string Method, string Uri, string? Authorization, string? Instance, string? Range);

    private sealed class FakeServer(Func<HttpRequestMessage, int, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public Func<HttpRequestMessage, int, HttpResponseMessage> Respond = respond;
        public readonly List<SeenRequest> Seen = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Seen.Add(new SeenRequest(request.Method.Method, request.RequestUri!.ToString(), request.Headers.Authorization?.ToString(),
                request.Headers.TryGetValues(AnalyzerProtocol.InstanceHeader, out var instance) ? instance.Single() : null, request.Headers.Range?.ToString()));
            return Task.FromResult(Respond(request, Seen.Count));
        }
    }
}

// El trabajador con su API, su analizador y su carpeta de pruebas, con los tiempos acortados.
internal sealed class WorkerWorld
{
    public static readonly AnalysisWorkerTimings Fast = new()
    {
        Heartbeat = TimeSpan.FromMilliseconds(50),
        Control = TimeSpan.FromMilliseconds(20),
        MinReportGap = TimeSpan.Zero,
        Progress = TimeSpan.FromMilliseconds(50),
        Request = TimeSpan.FromSeconds(5),
        DownloadStall = TimeSpan.FromSeconds(2),
        DownloadAttempts = 3,
        RetryFirst = TimeSpan.FromMilliseconds(10),
        RetryMax = TimeSpan.FromMilliseconds(50),
        ResultPatience = TimeSpan.FromSeconds(5),
        FailurePatience = TimeSpan.FromSeconds(5),
        ReleasePatience = TimeSpan.FromSeconds(2),
        KeyRejected = TimeSpan.FromMilliseconds(50),
    };

    public readonly FakeAnalyzerApi Api = new();
    public readonly FakeAnalyzer Analyzer = new();
    public readonly AnalyzerLocalCopies Copies;
    public readonly AnalysisJobRunner Runner;
    public readonly string? SharedFolder;
    private readonly AnalysisWorkerOptions _options;

    public WorkerWorld(TempFolder disk, bool sharedVideo = false)
    {
        if (sharedVideo)
        {
            SharedFolder = disk.Create("videos");
            File.WriteAllBytes(Path.Combine(SharedFolder, "comprimido.mp4"), [1, 2, 3, 4]);
        }
        _options = new AnalysisWorkerOptions
        {
            Server = "http://127.0.0.1:8180",
            Key = "clave",
            Directory = disk.Path,
            WorkDirectory = Path.Combine(disk.Path, "trabajador"),
            SharedVideosDirectory = SharedFolder ?? "",
            PollSeconds = 5,
        };
        Copies = new AnalyzerLocalCopies(Options.Create(_options), Api, Fast, TimeProvider.System, NullLogger<AnalyzerLocalCopies>.Instance);
        Runner = new AnalysisJobRunner(Api, Analyzer, Copies, Fast, TimeProvider.System, NullLogger<AnalysisJobRunner>.Instance);
    }

    public AnalysisWorkerService Service() =>
        new(Api, Runner, Copies, Options.Create(_options), Fast, TimeProvider.System, NullLogger<AnalysisWorkerService>.Instance);

    public static AnalyzerJob Job(long size = 4, string key = "comprimido.mp4", bool paused = false) => new(
        Guid.NewGuid(), Guid.NewGuid(), "CD Vallobín - Real Titánico (partido completo)", "CD Vallobín", "Real Titánico", 100m, 64m, null, paused, 1,
        new AnalyzerVideoFile(key, size, "video/mp4", "/media/videos/x/analysis/download?expires=1&signature=a", DateTimeOffset.UtcNow.AddHours(6)),
        Guid.NewGuid());
}

// El servidor visto desde el trabajador: apunta lo que le llega y contesta lo que diga cada prueba.
internal sealed class FakeAnalyzerApi : IAnalyzerApi
{
    private readonly Lock _lock = new();
    private readonly List<AnalyzerReport> _reports = [];
    private int _downloads;
    private int _completeCalls;
    private int _forgotten;
    private bool? _firstFresh;

    public Func<AnalyzerReport, AnalyzerCommand> Answer = _ => AnalyzerCommand.Continue;
    public readonly Queue<Exception> ReportFailures = new();
    public readonly Queue<Exception> CompleteFailures = new();
    public readonly Queue<Exception> DownloadFailures = new();
    public readonly Queue<AnalyzerJob> Jobs = new();
    public readonly List<AnalyzerResult> Results = [];
    public readonly List<AnalyzerFailure> Failures = [];
    public readonly List<AnalyzerRelease> Releases = [];
    public readonly List<IReadOnlyList<Guid>> GoneAsked = [];
    public Func<IReadOnlyList<Guid>, IReadOnlyList<Guid>> Gone = _ => [];
    public byte[] VideoBytes = [1, 2, 3, 4];
    public bool DownloadGone;

    public int Downloads => Volatile.Read(ref _downloads);
    public int CompleteCalls => Volatile.Read(ref _completeCalls);
    public int Forgotten => Volatile.Read(ref _forgotten);
    public bool? FirstFresh { get { lock (_lock) return _firstFresh; } }

    public IReadOnlyList<AnalyzerReport> ReportsCopy
    {
        get { lock (_lock) return _reports.ToList(); }
    }

    public IReadOnlyList<string> LogLines => ReportsCopy.SelectMany(r => r.Log ?? []).ToList();

    public Task<AnalyzerHeartbeatResponse> HeartbeatAsync(AnalyzerHeartbeatRequest request, CancellationToken cancellationToken)
    {
        lock (_lock) _firstFresh ??= request.Fresh;
        return Task.FromResult(new AnalyzerHeartbeatResponse(0));
    }

    public Task ForgetAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _forgotten);
        return Task.CompletedTask;
    }

    public Task<AnalyzerJob?> ClaimAsync(CancellationToken cancellationToken)
    {
        lock (_lock) return Task.FromResult(Jobs.TryDequeue(out var job) ? job : null);
    }

    public Task<AnalyzerCommand> ReportAsync(Guid analysisId, AnalyzerReport report, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (ReportFailures.TryDequeue(out var failure)) return Task.FromException<AnalyzerCommand>(failure);
            _reports.Add(report);
        }
        return Task.FromResult(Answer(report));
    }

    public Task<bool> CompleteAsync(Guid analysisId, AnalyzerResult result, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _completeCalls);
        lock (_lock)
        {
            if (CompleteFailures.TryDequeue(out var failure)) return Task.FromException<bool>(failure);
            Results.Add(result);
        }
        return Task.FromResult(true);
    }

    public Task<bool> FailAsync(Guid analysisId, AnalyzerFailure failure, CancellationToken cancellationToken)
    {
        lock (_lock) Failures.Add(failure);
        return Task.FromResult(true);
    }

    public Task<bool> ReleaseAsync(Guid analysisId, AnalyzerRelease release, CancellationToken cancellationToken)
    {
        lock (_lock) Releases.Add(release);
        return Task.FromResult(true);
    }

    public Task<IReadOnlyList<Guid>> GoneAsync(IReadOnlyList<Guid> videoIds, CancellationToken cancellationToken)
    {
        lock (_lock) GoneAsked.Add(videoIds.ToList());
        return Task.FromResult(Gone(videoIds));
    }

    // Como la descarga de verdad: sigue donde se quedó el archivo .part; con un fallo pendiente, se corta a la mitad.
    public Task<long> DownloadAsync(AnalyzerJob job, string partPath, Action<long>? progress, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _downloads);
        if (DownloadGone) return Task.FromException<long>(new AnalyzerJobGoneException());

        var existing = File.Exists(partPath) ? (int)new FileInfo(partPath).Length : 0;
        var rest = VideoBytes[existing..];
        Exception? failure;
        lock (_lock) DownloadFailures.TryDequeue(out failure);
        using (var file = new FileStream(partPath, FileMode.Append))
            file.Write(failure is null ? rest : rest[..(rest.Length / 2)]);
        if (failure is not null) return Task.FromException<long>(failure);

        progress?.Invoke(VideoBytes.Length);
        return Task.FromResult((long)VideoBytes.Length);
    }
}

internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "tt-trabajador-" + Guid.NewGuid().ToString("N"));

    public TempFolder() => Directory.CreateDirectory(Path);

    public string Create(string name)
    {
        var path = System.IO.Path.Combine(Path, name);
        Directory.CreateDirectory(path);
        return path;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Lo limpia el sistema más adelante.
        }
    }
}

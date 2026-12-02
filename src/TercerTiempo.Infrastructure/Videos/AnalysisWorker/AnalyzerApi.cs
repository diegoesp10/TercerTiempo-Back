using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using TercerTiempo.Application.Videos.Analysis;

namespace TercerTiempo.Infrastructure.Videos.AnalysisWorker;

// Lo que el trabajador de análisis pide al servidor: todo por /media/analyzer (y la descarga firmada del vídeo), nunca la
// base ni el disco del servidor.
internal interface IAnalyzerApi
{
    Task<AnalyzerHeartbeatResponse> HeartbeatAsync(AnalyzerHeartbeatRequest request, CancellationToken cancellationToken);

    Task ForgetAsync(CancellationToken cancellationToken);

    // null si no hay nada que analizar.
    Task<AnalyzerJob?> ClaimAsync(CancellationToken cancellationToken);

    Task<AnalyzerCommand> ReportAsync(Guid analysisId, AnalyzerReport report, CancellationToken cancellationToken);

    Task<bool> CompleteAsync(Guid analysisId, AnalyzerResult result, CancellationToken cancellationToken);

    Task<bool> FailAsync(Guid analysisId, AnalyzerFailure failure, CancellationToken cancellationToken);

    Task<bool> ReleaseAsync(Guid analysisId, AnalyzerRelease release, CancellationToken cancellationToken);

    Task<IReadOnlyList<Guid>> GoneAsync(IReadOnlyList<Guid> videoIds, CancellationToken cancellationToken);

    // Baja el archivo del vídeo a `partPath`, siguiendo donde se quedó si ya hay algo; devuelve los bytes del archivo
    // entero. `progress` recibe los bytes que lleva.
    Task<long> DownloadAsync(AnalyzerJob job, string partPath, Action<long>? progress, CancellationToken cancellationToken);
}

// El servidor no acepta la clave (401): no tiene sentido insistir cada pocos segundos.
internal sealed class AnalyzerKeyRejectedException() : Exception(
    "El servidor no acepta la clave de este trabajador (AnalysisWorker:Key): comprueba que su huella esté en Analysis:Workers del servidor.");

// El vídeo ya no se puede bajar (404): se ha eliminado o su análisis ya no es de este trabajador. Se deja sin devolver nada.
internal sealed class AnalyzerJobGoneException() : Exception("El vídeo ya no se puede bajar: se ha eliminado o su análisis ya no es de este trabajador.");

// Un fallo hablando con el servidor. Transient: la red, un 5xx, un tiempo agotado; se vuelve a intentar.
internal sealed class AnalyzerServerException(int? status, string message, bool transient) : Exception(message)
{
    public int? Status { get; } = status;

    public bool Transient { get; } = transient;
}

internal sealed class AnalyzerApiClient(HttpClient http, AnalysisWorkerTimings timings, ILogger<AnalyzerApiClient> logger) : IAnalyzerApi
{
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private static readonly TimeSpan MaxRetryAfter = TimeSpan.FromMinutes(15);

    public async Task<AnalyzerHeartbeatResponse> HeartbeatAsync(AnalyzerHeartbeatRequest request, CancellationToken cancellationToken) =>
        await PostAsync<AnalyzerHeartbeatResponse>("media/analyzer/heartbeat", request, cancellationToken) ?? new AnalyzerHeartbeatResponse(0);

    public async Task ForgetAsync(CancellationToken cancellationToken)
    {
        using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Delete, "media/analyzer/heartbeat"), HttpCompletionOption.ResponseContentRead, allowRangeEnd: false, cancellationToken);
    }

    public Task<AnalyzerJob?> ClaimAsync(CancellationToken cancellationToken) =>
        PostAsync<AnalyzerJob>("media/analyzer/jobs/claim", null, cancellationToken);

    public async Task<AnalyzerCommand> ReportAsync(Guid analysisId, AnalyzerReport report, CancellationToken cancellationToken) =>
        (await PostAsync<AnalyzerReportResponse>($"media/analyzer/jobs/{analysisId}/report", report, cancellationToken))?.Command ?? AnalyzerCommand.Stop;

    public async Task<bool> CompleteAsync(Guid analysisId, AnalyzerResult result, CancellationToken cancellationToken) =>
        (await PostAsync<AnalyzerAck>($"media/analyzer/jobs/{analysisId}/result", result, cancellationToken))?.Accepted == true;

    public async Task<bool> FailAsync(Guid analysisId, AnalyzerFailure failure, CancellationToken cancellationToken) =>
        (await PostAsync<AnalyzerAck>($"media/analyzer/jobs/{analysisId}/failure", failure, cancellationToken))?.Accepted == true;

    public async Task<bool> ReleaseAsync(Guid analysisId, AnalyzerRelease release, CancellationToken cancellationToken) =>
        (await PostAsync<AnalyzerAck>($"media/analyzer/jobs/{analysisId}/release", release, cancellationToken))?.Accepted == true;

    public async Task<IReadOnlyList<Guid>> GoneAsync(IReadOnlyList<Guid> videoIds, CancellationToken cancellationToken) =>
        (await PostAsync<AnalyzerGoneResponse>("media/analyzer/videos/gone", new AnalyzerGoneRequest(videoIds), cancellationToken))?.Gone ?? [];

    public async Task<long> DownloadAsync(AnalyzerJob job, string partPath, Action<long>? progress, CancellationToken cancellationToken)
    {
        var path = job.Video.DownloadPath.TrimStart('/');
        while (true)
        {
            var existing = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;
            using var response = await SendAsync(() =>
            {
                var request = new HttpRequestMessage(HttpMethod.Get, path);
                if (existing > 0) request.Headers.Range = new RangeHeaderValue(existing, null);
                return request;
            }, HttpCompletionOption.ResponseHeadersRead, allowRangeEnd: true, cancellationToken);

            if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
            {
                // Lo que había ya era el archivo entero; si no cuadra con su tamaño, era de otra cosa: se empieza de cero.
                if (existing > 0 && existing == response.Content.Headers.ContentRange?.Length) return existing;
                File.Delete(partPath);
                continue;
            }

            var append = response.StatusCode == HttpStatusCode.PartialContent && existing > 0;
            var written = append ? existing : 0;
            var total = response.Content.Headers.ContentRange?.Length
                ?? (response.Content.Headers.ContentLength is { } length ? written + length : null);

            await using (var file = new FileStream(partPath, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 20, useAsync: true))
            await using (var body = await response.Content.ReadAsStreamAsync(cancellationToken))
            {
                var buffer = new byte[1 << 20];
                using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                while (true)
                {
                    stall.CancelAfter(timings.DownloadStall);
                    int read;
                    try
                    {
                        read = await body.ReadAsync(buffer, stall.Token);
                    }
                    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                    {
                        throw new AnalyzerServerException(null, "la descarga se quedó parada sin recibir nada", transient: true);
                    }
                    catch (Exception ex) when (ex is HttpRequestException or IOException)
                    {
                        throw new AnalyzerServerException(null, $"se cortó la descarga ({ex.Message})", transient: true);
                    }
                    if (read == 0) break;
                    await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    written += read;
                    progress?.Invoke(written);
                }
            }

            if (total is { } expected && written != expected)
                throw new AnalyzerServerException(null, $"la descarga terminó con {written} de {expected} bytes", transient: true);
            return written;
        }
    }

    private async Task<T?> PostAsync<T>(string path, object? body, CancellationToken cancellationToken) where T : class
    {
        using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Post, path) { Content = body is null ? null : JsonContent.Create(body, options: JsonOptions) },
            HttpCompletionOption.ResponseContentRead, allowRangeEnd: false, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NoContent) return null;
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(JsonOptions, cancellationToken);
        }
        catch (JsonException ex)
        {
            throw new AnalyzerServerException((int)response.StatusCode, $"El servidor contestó algo que no se puede leer ({ex.Message}).", transient: true);
        }
    }

    // Cada intento con su propio mensaje (uno ya enviado no se vuelve a mandar) y con su tiempo máximo (la descarga solo
    // hasta las cabeceras: el cuerpo lo vigila la detección de descargas paradas). Si el servidor contesta 429, se espera lo
    // que diga Retry-After y se repite; un 401 es la clave; cualquier otro error se describe con lo que diga el servidor.
    private async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> create, HttpCompletionOption completion, bool allowRangeEnd, CancellationToken cancellationToken)
    {
        while (true)
        {
            var request = create();
            HttpResponseMessage response;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeout.CancelAfter(timings.Request);
                try
                {
                    response = await http.SendAsync(request, completion, timeout.Token);
                }
                catch (HttpRequestException ex)
                {
                    request.Dispose();
                    throw new AnalyzerServerException(null, $"No se llega al servidor ({ex.Message}).", transient: true);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    request.Dispose();
                    throw new AnalyzerServerException(null, "El servidor no contesta (tiempo agotado).", transient: true);
                }
            }

            if (response.IsSuccessStatusCode || (allowRangeEnd && response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable))
                return response;

            var method = request.Method;
            request.Dispose();
            using (response)
            {
                switch (response.StatusCode)
                {
                    case HttpStatusCode.TooManyRequests:
                        var wait = RetryAfter(response);
                        logger.LogWarning("El servidor pide esperar {Seconds:0} s (demasiadas llamadas desde esta dirección)", wait.TotalSeconds);
                        await Task.Delay(wait, cancellationToken);
                        continue;
                    case HttpStatusCode.Unauthorized:
                        throw new AnalyzerKeyRejectedException();
                    case HttpStatusCode.NotFound when method == HttpMethod.Get:
                        throw new AnalyzerJobGoneException();
                }

                var status = (int)response.StatusCode;
                var detail = await ProblemAsync(response, cancellationToken);
                throw new AnalyzerServerException(status, $"El servidor contestó {status}: {detail}", transient: status >= 500 || status == 408);
            }
        }
    }

    private static TimeSpan RetryAfter(HttpResponseMessage response)
    {
        var retry = response.Headers.RetryAfter;
        var wait = retry?.Delta ?? (retry?.Date is { } date ? date - DateTimeOffset.UtcNow : TimeSpan.FromSeconds(30));
        return wait < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : wait > MaxRetryAfter ? MaxRetryAfter : wait;
    }

    // El «detail» (o los errores por campo) del problem+json, o el texto tal cual, recortado.
    private static async Task<string> ProblemAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        string text;
        try
        {
            using var read = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            read.CancelAfter(TimeSpan.FromSeconds(30));
            text = await response.Content.ReadAsStringAsync(read.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return response.ReasonPhrase ?? "sin detalle";
        }

        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
                    return Trim(string.Join(" ", errors.EnumerateObject().SelectMany(e => e.Value.ValueKind == JsonValueKind.Array ? e.Value.EnumerateArray().Select(m => m.ToString()) : [e.Value.ToString()])));
                if (root.TryGetProperty("detail", out var detail) && detail.ValueKind == JsonValueKind.String)
                    return Trim(detail.GetString() ?? "");
            }
        }
        catch (JsonException)
        {
            // No es problem+json: el texto tal cual.
        }
        return Trim(text.Length > 0 ? text : response.ReasonPhrase ?? "sin detalle");
    }

    private static string Trim(string text)
    {
        var compact = text.ReplaceLineEndings(" ").Trim();
        return compact.Length > 500 ? compact[..500] : compact;
    }
}

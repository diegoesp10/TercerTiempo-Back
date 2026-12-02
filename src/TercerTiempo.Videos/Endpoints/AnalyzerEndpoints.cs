using System.Security.Claims;
using TercerTiempo.Application.Videos.Analysis;
using TercerTiempo.Hosting;

namespace TercerTiempo.Videos.Endpoints;

// Lo que usa el trabajador de análisis (TercerTiempo.AnalysisWorker) desde el equipo con la GPU. Solo con su clave
// (Authorization: Analyzer <clave>, Analysis:Workers); el token de una cuenta no entra aquí.
internal static class AnalyzerEndpoints
{
    public static IEndpointRouteBuilder MapAnalyzerEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/media/analyzer").WithTags("Analizador").RequireAuthorization(AnalyzerProtocol.Policy);

        group.MapPost("/heartbeat", (AnalyzerHeartbeatRequest request, ClaimsPrincipal user, VideoAnalysisProcessor processor, CancellationToken ct) =>
                processor.HeartbeatAsync(user.AnalyzerCaller(), request, ct))
            .WithName("AnalyzerHeartbeat")
            .WithSummary("Latido del trabajador de análisis")
            .WithDescription("Cada 30 s mientras está en marcha; el primero al arrancar, con fresh: true. Deja al trabajador «en línea» para la app (la cola dice si hay alguno conectado) y devuelve cuántos análisis han vuelto a la cola: los de un trabajador que dejó de dar señales (Analysis:LeaseMinutes) y, con fresh, los que tenía a medias otro proceso de este mismo trabajador en este equipo.");

        group.MapDelete("/heartbeat", async (ClaimsPrincipal user, VideoAnalysisProcessor processor, CancellationToken ct) =>
            {
                await processor.ForgetAsync(user.AnalyzerCaller(), ct);
                return Results.NoContent();
            })
            .WithName("AnalyzerSignOff")
            .WithSummary("El trabajador se apaga")
            .WithDescription("Al cerrarse: deja de contar como conectado sin esperar a que caduque su latido.");

        group.MapPost("/jobs/claim", async (ClaimsPrincipal user, VideoAnalysisProcessor processor, CancellationToken ct) =>
                await processor.ClaimAsync(user.AnalyzerCaller(), ct) is { } job ? Results.Ok(job) : Results.NoContent())
            .Produces<AnalyzerJob>()
            .Produces(StatusCodes.Status204NoContent)
            .WithName("ClaimVideoAnalysis")
            .WithSummary("Pedir el siguiente análisis")
            .WithDescription("Toma el primer vídeo en cola (204 si no hay ninguno) y lo deja «en marcha» a nombre de este proceso, con un alquiler de Analysis:LeaseMinutes que renueva cada aviso de …/report. Si este proceso ya tenía uno (se reinició la conexión), devuelve ese. Trae lo que necesita el analizador (equipos, medidas del campo, plantilla del acta oficial) y el enlace firmado para bajar el vídeo (video.downloadPath, válido hasta video.downloadExpiresAt y solo mientras tenga el análisis). paused: true si alguien lo pausó antes de empezar.");

        group.MapPost("/jobs/{analysisId:guid}/report", async (Guid analysisId, AnalyzerReport report, ClaimsPrincipal user, VideoAnalysisProcessor processor, CancellationToken ct) =>
                new AnalyzerReportResponse(await processor.ReportAsync(user.AnalyzerCaller(), analysisId, report, ct)))
            .WithName("ReportVideoAnalysis")
            .WithSummary("Cómo va el análisis")
            .WithDescription("Progreso, estado en directo y líneas nuevas del registro (todo opcional): renueva el alquiler. La respuesta dice qué hacer: Continue, Pause (alguien lo pausó en la app: parar el analizador sin perder lo hecho hasta que vuelva Continue) o Stop (se canceló, se borró el vídeo o ya no es de este proceso: dejarlo sin devolver nada y llamar a …/release, que solo cierra su ejecución en «Trabajos»).");

        group.MapPost("/jobs/{analysisId:guid}/result", (Guid analysisId, AnalyzerResult result, ClaimsPrincipal user, VideoAnalysisProcessor processor, CancellationToken ct) =>
                processor.CompleteAsync(user.AnalyzerCaller(), analysisId, result, ct))
            .WithName("CompleteVideoAnalysis")
            .WithSummary("Devolver el resultado")
            .WithDescription("La propuesta del acta (acta-propuesta.json, versión 1 o 2), la cobertura, los modelos con su huella y los recortes de cada jugador (hasta 512 KB cada uno y 12 MB entre todos). Queda lista para revisarla en la app. accepted: false si el análisis ya no es de este proceso (se canceló o volvió a la cola).")
            .ProducesValidationProblem();

        group.MapPost("/jobs/{analysisId:guid}/failure", (Guid analysisId, AnalyzerFailure failure, ClaimsPrincipal user, VideoAnalysisProcessor processor, CancellationToken ct) =>
                processor.FailAsync(user.AnalyzerCaller(), analysisId, failure, ct))
            .WithName("FailVideoAnalysis")
            .WithSummary("El análisis falló")
            .WithDescription("Con el motivo. definitive: true si repetirlo no va a servir (sin GPU, vídeo ilegible); si no, vuelve a la cola mientras queden intentos (Analysis:MaxAttempts).");

        group.MapPost("/jobs/{analysisId:guid}/release", (Guid analysisId, AnalyzerRelease release, ClaimsPrincipal user, VideoAnalysisProcessor processor, CancellationToken ct) =>
                processor.ReleaseAsync(user.AnalyzerCaller(), analysisId, release, ct))
            .WithName("ReleaseVideoAnalysis")
            .WithSummary("Soltar el análisis")
            .WithDescription("El trabajador se apaga a medias: el vídeo vuelve a la cola sin gastar un intento. También tras un Stop, para cerrar su ejecución en «Trabajos»: como el análisis ya no es suyo, no vuelve a la cola (accepted: false).");

        group.MapPost("/videos/gone", (AnalyzerGoneRequest request, VideoAnalysisProcessor processor, CancellationToken ct) =>
                processor.GoneAsync(request, ct))
            .WithName("AnalyzerGoneVideos")
            .WithSummary("Qué vídeos ya no existen")
            .WithDescription("De una lista de vídeos que el trabajador guarda en su equipo (hasta 200), los que el club ya ha borrado: su copia y lo que dejó el analizador se pueden borrar.")
            .ProducesValidationProblem();

        // Fuera del grupo de /media/videos: no es una cuenta, así que no pasa por la puerta de licencias. El enlace lo da
        // …/jobs/claim, caduca y solo vale mientras este proceso tenga el análisis del vídeo; si no, 404.
        app.MapGet("/media/videos/{videoId:guid}/analysis/download", async (Guid videoId, long? expires, string? signature, ClaimsPrincipal user, HttpContext http, VideoAnalysisProcessor processor, CancellationToken ct) =>
            {
                var download = await processor.OpenVideoAsync(user.AnalyzerCaller(), videoId, expires ?? 0, signature, ct);
                if (download is null) return Results.NotFound();
                http.Response.Headers.CacheControl = "no-store";
                if (download.Redirect is { } link) return Results.Redirect(link.AbsoluteUri);
                return Results.File(download.Content!, download.ContentType, enableRangeProcessing: true);
            })
            .RequireAuthorization(AnalyzerProtocol.Policy)
            .WithTags("Analizador")
            .WithName("DownloadVideoForAnalysis")
            .WithSummary("Bajar el vídeo para analizarlo")
            .WithDescription("El archivo del vídeo tal como está guardado, con rangos (Range/206) para seguir una descarga cortada. Con los vídeos en R2 (Videos:Storage:Provider = r2) no lo sirve: responde 302 a un enlace firmado de R2, que también admite rangos (el cliente HTTP no lleva allí la cabecera Authorization). Con la clave del trabajador y el enlace firmado de …/jobs/claim.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }
}

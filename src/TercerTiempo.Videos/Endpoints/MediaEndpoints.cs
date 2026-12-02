using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Abstractions.Videos;
using TercerTiempo.Application.Videos;
using TercerTiempo.Domain.Videos;
using TercerTiempo.Hosting;
using TercerTiempo.Repository.Videos;

namespace TercerTiempo.Videos.Endpoints;

internal static class MediaEndpoints
{
    public static IEndpointRouteBuilder MapMediaEndpoints(this IEndpointRouteBuilder app)
    {
        MapUploads(app);
        MapVideos(app);
        MapClubStorage(app);
        MapAdmin(app);
        return app;
    }

    // El espacio de vídeo del club: lo ve aunque la licencia haya caducado (para saber qué ocupa antes de renovar).
    private static void MapClubStorage(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/media/clubs/me/storage").WithTags("Espacio de vídeo").RequireAuthorization();

        group.MapGet("", (IVideosRepository videos, CancellationToken ct) => videos.GetClubStorageAsync(ct))
            .WithName("GetClubVideoStorage")
            .WithSummary("Espacio de vídeo del club, con lo que ocupa cada equipo y cada vídeo")
            .WithDescription("Solo la cuenta del club. Lo que incluye la licencia (también en la prueba) más las ampliaciones contratadas, lo que ocupan los vídeos de todos sus equipos (todas las temporadas, sin los eliminados) y lo que reservan las subidas sin terminar; cada equipo y cada vídeo (partido, parte, estado, lo que ocupa ahora y al subirlo, quién lo subió), del que más ocupa al que menos. Los GB son decimales, como los factura Cloudflare R2. El espacio se amplía con PUT /api/licensing/club/storage-packs.")
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("/check", (IVideosRepository videos, CancellationToken ct) => videos.CheckClubStorageAsync(ct))
            .WithName("CheckClubVideoStorage")
            .WithSummary("Comprobar el espacio del club con el almacén")
            .WithDescription("Solo la cuenta del club. Lista en el almacén (Cloudflare R2) la carpeta de los vídeos del club y la cruza con la base: lo que ocupa de verdad cada equipo, los vídeos cuyo archivo falta o mide distinto y los archivos de su carpeta que no son de ningún vídeo (de más de un día; no cuentan en su espacio). No enseña las claves del almacén.")
            .ProducesProblem(StatusCodes.Status403Forbidden);
    }

    // Lo del administrador va aquí y no en la API: el almacén (y sus claves de R2) solo los tiene el servicio de vídeo.
    private static void MapAdmin(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/media/admin/videos").WithTags("Administración").RequireAuthorization(AuthClaims.AdminPolicy);

        group.MapGet("", (IVideoAdminRepository admin, CancellationToken ct) => admin.ListAsync(ct))
            .WithName("ListAdminVideos")
            .WithSummary("Todos los vídeos de la web")
            .WithDescription("Cada vídeo publicado (sin los eliminados) con su club y equipo, quién lo subió, la parte, el estado de la compresión, lo que ocupa ahora y lo que ocupaba al subirlo, las personas distintas que lo han visto, el estado de su análisis y la clave de su archivo en el almacén. Con los totales (lo que ocupan, lo ahorrado al comprimir), las subidas por trozos sin cerrar, el espacio libre del disco (null en R2) y dónde se guardan (disk o r2, la carpeta o el bucket). Para verlo, POST /media/admin/videos/{videoId}/ticket. Solo administradores.");

        // Con el token del administrador las rutas de las cuentas solo admiten lecturas (el POST de su ticket daría 403): el
        // suyo va aquí. Es el mismo ticket de reproducción, sin descarga, y lo que ve el administrador no cuenta como visualización.
        group.MapPost("/{videoId:guid}/ticket", (Guid videoId, IVideosRepository videos, CancellationToken ct) => videos.IssueTicketAsync(videoId, false, ct))
            .WithName("IssueAdminVideoTicket")
            .WithSummary("Ticket de reproducción para el administrador")
            .WithDescription("Ticket para GET /media/videos/{videoId}/stream?ticket=... de cualquier vídeo publicado, sin pase y sin descarga; lo que ve el administrador no cuenta en las visualizaciones del vídeo. Solo administradores.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/storage", (IVideoAdminRepository admin, CancellationToken ct) => admin.CheckStorageAsync(ct))
            .WithName("CheckVideoStorage")
            .WithSummary("Revisar el almacén de vídeos")
            .WithDescription("Recorre el almacén entero (la carpeta del servidor o el bucket de R2, sin las subidas a medias ni la carpeta de trabajo de la compresión) y lo cruza con los vídeos de la base: archivos sin vídeo (sobrantes: vídeos eliminados cuyo archivo no se pudo quitar, originales que quedaron tras comprimir, compresiones cortadas), con canDelete si llevan más de 24 horas, y vídeos cuyo archivo falta. Solo administradores.");

        group.MapPost("/storage/orphans/delete", (DeleteOrphanVideoFilesRequest request, IVideoAdminRepository admin, CancellationToken ct) => admin.DeleteOrphansAsync(request, ct))
            .WithName("DeleteOrphanVideoFiles")
            .WithSummary("Borrar archivos sobrantes del almacén")
            .WithDescription("Hasta 500 claves de la revisión. Cada una se vuelve a comprobar en el momento: solo se borra si sigue en el almacén, ningún vídeo ni subida sin cerrar la usa y lleva más de 24 horas; las demás vuelven en skipped. No se puede deshacer. Solo administradores.")
            .ProducesValidationProblem();
    }

    private static void MapUploads(IEndpointRouteBuilder app)
    {
        // Toda subida es sobre una plantilla concreta: pasa por la puerta de licencias del equipo.
        var group = app.MapGroup("/media/squads").WithTags("Subidas").RequireAuthorization().RequireLicense(LicenseScope.Squad);

        group.MapPost("/{squadId:guid}/matches/{matchId:guid}/video", async (Guid squadId, Guid matchId, IFormFile file, VideoPart? part, HttpContext http, IVideosRepository videos, IOptions<VideoOptions> options, CancellationToken ct) =>
            {
                // El límite por defecto de Kestrel (30 MB) se queda corto para un partido entero.
                if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
                    limit.MaxRequestBodySize = options.Value.MaxSizeBytes + 1024 * 1024;

                await using var content = file.OpenReadStream();
                return await videos.UploadAsync(squadId, matchId, part ?? VideoPart.Full, new VideoUpload(file.FileName, file.ContentType, file.Length, content), ct);
            })
            .DisableAntiforgery()
            .WithName("UploadMatchVideo")
            .WithSummary("Subir el vídeo de un partido de una sola vez")
            .WithDescription("Club propietario o cuerpo técnico vigente. multipart/form-data con los campos file (mp4 o webm hasta Videos:MaxSizeMb) y part (Full, FirstHalf o SecondHalf; Full por defecto). 409 si no cabe en el espacio de vídeo del club. El vídeo se llama como el partido («Local vs Visitante dd-mm-aaaa», con la parte si va en dos), no como el archivo. Para un partido entero usa la subida por trozos (…/video/uploads). El vídeo queda en cola para comprimirse; mientras tanto se sirve tal cual.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{squadId:guid}/matches/{matchId:guid}/video/uploads", (Guid squadId, Guid matchId, BeginVideoUploadRequest request, IVideosRepository videos, CancellationToken ct) => videos.BeginUploadAsync(squadId, matchId, request, ct))
            .WithName("BeginVideoUpload")
            .WithSummary("Empezar una subida de vídeo por trozos")
            .WithDescription("Club propietario o cuerpo técnico vigente. Declara parte, archivo, tipo (mp4 o webm) y tamaño (hasta Videos:MaxSizeMb; un partido entero en 1080p ronda los 6 GB). 409 si el vídeo no cabe en el espacio de vídeo del club (lo incluido en su licencia más las ampliaciones; ver GET /media/squads/{squadId}/video-space): desde aquí su tamaño queda reservado hasta terminar, cancelar o caducar. Devuelve el id de la subida y el tamaño de trozo (Videos:ChunkSizeMb); los trozos se envían en orden a PUT …/video-uploads/{uploadId}/chunks/{index} y al final se llama a …/complete. La sesión caduca si pasan Videos:UploadExpiryHours horas sin recibir ningún trozo.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/{squadId:guid}/video-space", (Guid squadId, IVideosRepository videos, CancellationToken ct) => videos.GetSquadSpaceAsync(squadId, ct))
            .WithName("GetSquadVideoSpace")
            .WithSummary("Espacio de vídeo que le queda al club de la plantilla")
            .WithDescription("Cuerpo técnico vigente de la plantilla: lo que incluye la licencia del club, sus ampliaciones, lo que ocupan los vídeos de todos sus equipos y lo que queda libre, para saber antes de subir si el vídeo cabe.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/{squadId:guid}/video-uploads/{uploadId:guid}", (Guid squadId, Guid uploadId, IVideosRepository videos, CancellationToken ct) => videos.GetUploadAsync(squadId, uploadId, ct))
            .WithName("GetVideoUpload")
            .WithSummary("Estado de una subida por trozos (para reanudarla)")
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPut("/{squadId:guid}/video-uploads/{uploadId:guid}/chunks/{index:int}", async (Guid squadId, Guid uploadId, int index, HttpContext http, IVideosRepository videos, IOptions<VideoOptions> options, CancellationToken ct) =>
            {
                if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
                    limit.MaxRequestBodySize = options.Value.ChunkSizeBytes + 1024 * 1024;

                var length = http.Request.ContentLength ?? 0;
                return await videos.AppendChunkAsync(squadId, uploadId, index, length, http.Request.Body, ct);
            })
            .Accepts<byte[]>("application/octet-stream")
            .WithName("AppendVideoChunk")
            .WithSummary("Enviar un trozo del vídeo")
            .WithDescription("Cuerpo binario (application/octet-stream) con Content-Length. Los trozos van en orden y todos miden Videos:ChunkSizeMb salvo el último. Devuelve los bytes recibidos y el siguiente índice esperado.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPost("/{squadId:guid}/video-uploads/{uploadId:guid}/complete", (Guid squadId, Guid uploadId, IVideosRepository videos, CancellationToken ct) => videos.CompleteUploadAsync(squadId, uploadId, ct))
            .WithName("CompleteVideoUpload")
            .WithSummary("Cerrar la subida y publicar el vídeo")
            .WithDescription("Publica el vídeo tal cual se subió y lo pone en cola para comprimirlo (status Uploaded → Processing → Ready); se puede ver y descargar desde este momento.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapDelete("/{squadId:guid}/video-uploads/{uploadId:guid}", (Guid squadId, Guid uploadId, IVideosRepository videos, CancellationToken ct) => videos.CancelUploadAsync(squadId, uploadId, ct))
            .WithName("CancelVideoUpload")
            .WithSummary("Cancelar una subida y borrar el temporal")
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static void MapVideos(IEndpointRouteBuilder app)
    {
        // Los vídeos nunca son públicos: los ven los de la plantilla (club, cuerpo técnico, jugadores), el administrador y
        // quien tenga un pase del partido que los incluya. Todos requieren la licencia vigente del equipo que los subió.
        var group = app.MapGroup("/media/videos").WithTags("Vídeos").RequireLicense(LicenseScope.Video);

        group.MapPost("/{videoId:guid}/ticket", (Guid videoId, IVideosRepository videos, CancellationToken ct) => videos.IssueTicketAsync(videoId, false, ct))
            .RequireAuthorization()
            .WithName("IssueVideoTicket")
            .WithSummary("Ticket de reproducción")
            .WithDescription("Comprueba el acceso al vídeo (de la plantilla o con un pase del partido) y emite un ticket para el reproductor, que no puede enviar el JWT: GET /media/videos/{videoId}/stream?ticket=... El ticket se renueva mientras se usa (Videos:TicketMinutes) hasta un máximo de Videos:TicketMaxHours.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/{videoId:guid}/stream", async (Guid videoId, string ticket, HttpContext http, IVideosRepository videos, CancellationToken ct) =>
            {
                var stream = await videos.OpenStreamAsync(videoId, ticket, false, ct);
                http.Response.Headers.CacheControl = "no-store";
                if (stream.Redirect is { } link) return Results.Redirect(link.AbsoluteUri);
                // Rangos habilitados: el reproductor pide trozos y permite saltar en la línea de tiempo.
                return Results.File(stream.Content!, stream.ContentType, enableRangeProcessing: true);
            })
            .WithName("StreamVideo")
            .WithSummary("Reproducir un vídeo")
            .WithDescription("Sirve el archivo (el comprimido si ya está listo; si no, el original) con soporte de rangos (Range/206). Los vídeos están en R2, así que no lo sirve: responde 302 a un enlace firmado de R2 (válido Videos:Storage:R2:LinkMinutes) y el navegador pide allí los rangos. Requiere un ticket vigente de POST /media/videos/{videoId}/ticket.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/{videoId:guid}/download-ticket", (Guid videoId, IVideosRepository videos, CancellationToken ct) => videos.IssueTicketAsync(videoId, true, ct))
            .RequireAuthorization()
            .WithName("IssueVideoDownloadTicket")
            .WithSummary("Ticket de descarga")
            .WithDescription("Solo el club propietario, el cuerpo técnico vigente de la plantilla y quien tenga un pase del partido con descarga. Devuelve un ticket para GET /media/videos/{videoId}/download?ticket=..., válido Videos:DownloadTicketMinutes minutos.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/{videoId:guid}/download", async (Guid videoId, string ticket, HttpContext http, IVideosRepository videos, CancellationToken ct) =>
            {
                var stream = await videos.OpenStreamAsync(videoId, ticket, true, ct);
                http.Response.Headers.CacheControl = "no-store";
                if (stream.Redirect is { } link) return Results.Redirect(link.AbsoluteUri);
                // Con rangos, el navegador puede reanudar una descarga de varios GB que se corte.
                return Results.File(stream.Content!, stream.ContentType, stream.FileName, enableRangeProcessing: true);
            })
            .WithName("DownloadVideo")
            .WithSummary("Descargar el archivo de un vídeo")
            .WithDescription("Sirve el archivo como adjunto, con soporte de rangos para reanudar. Responde 302 a un enlace firmado de R2 que lo descarga con el nombre del partido. Requiere un ticket de descarga vigente; el de reproducción no sirve.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/{videoId:guid}/views", (Guid videoId, RecordVideoViewRequest request, IVideosRepository videos, CancellationToken ct) => videos.RecordViewAsync(videoId, request, ct))
            .RequireAuthorization()
            .WithName("RecordVideoView")
            .WithSummary("Apuntar una visualización")
            .WithDescription("La web la manda tras unos segundos de reproducción, no al abrir la página, con el ticket de reproducción con el que se está viendo (tiene que ser de este vídeo y de la propia cuenta; el de descarga no vale). Cuenta personas: una fila por persona y vídeo con la primera y la última vez y cuántas veces; volver a verlo suma una vez a esa persona si han pasado Videos:ViewRepeatMinutes minutos desde la última. Lo que ven la cuenta que lo subió y el club del equipo no se apunta, ni lo del administrador. Devuelve cuántas personas distintas lo han visto. 403 (video.ticket_invalid) si el ticket no vale; 422 (video.view_too_soon) si llega antes de Videos:ViewMinSeconds segundos desde que se emitió el ticket.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/{videoId:guid}/views", (Guid videoId, IVideosRepository videos, CancellationToken ct) => videos.GetViewersAsync(videoId, ct))
            .RequireAuthorization()
            .WithName("ListVideoViewers")
            .WithSummary("Quién ha visto un vídeo")
            .WithDescription("Solo la cuenta que lo subió y el club del equipo (canSeeViewers en la lista de vídeos del partido); para los demás, también el resto del cuerpo técnico, los jugadores, quien lo ve con un pase y el administrador, 403 (video.viewers_owner_only): ellos ven solo el contador (views). Cada persona con su nombre, el tipo de cuenta, si lo vio con un pase, la primera y la última vez y cuántas veces, de la más reciente a la más antigua.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapDelete("/{videoId:guid}", (Guid videoId, IVideosRepository videos, CancellationToken ct) => videos.DeleteAsync(videoId, ct))
            .RequireAuthorization()
            .WithName("DeleteVideo")
            .WithSummary("Eliminar un vídeo")
            .WithDescription("Solo el club propietario o el cuerpo técnico vigente de la plantilla. Si se estaba comprimiendo, la compresión se para.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }
}

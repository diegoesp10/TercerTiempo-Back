using Atilen.Application.Auth.Verification;
using Atilen.Application.Abstractions.Identity;
using Atilen.Application.Admin;
using Atilen.Application.Clubs.Invitations;
using Atilen.Application.Jobs;
using Atilen.Application.Squads.Injuries;
using Atilen.Repository.Admin;

namespace Atilen.Api.Endpoints;

internal static class AdminEndpoints
{
    public static IEndpointRouteBuilder MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/admin/login", (AdminLoginCommand command, IAdminRepository admin, CancellationToken ct) => admin.LoginAsync(command, ct))
            .WithTags("Admin")
            .WithName("AdminLogin")
            .WithSummary("Inicio de sesión del administrador")
            .WithDescription("Solo usuarios con el rol Admin (Admin:UserName y Admin:Password de la configuración). Devuelve un JWT con el claim admin, independiente de las cuentas de jugador, técnico y club. Tras 5 fallos seguidos el usuario queda bloqueado 5 minutos. Con Admin:RequireMfa (publicación; apagado en Development) no devuelve token sino mfa: un billete de 5 minutos para POST /api/admin/login/mfa y, la primera vez, la clave y el otpauth:// del QR para dar de alta Microsoft Authenticator.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        app.MapPost("/api/admin/login/mfa", (AdminVerifyMfaCommand command, IAdminRepository admin, CancellationToken ct) => admin.VerifyMfaAsync(command, ct))
            .WithTags("Admin")
            .WithName("AdminVerifyMfa")
            .WithSummary("Segundo paso del login del administrador")
            .WithDescription("Con el billete del login y el código de 6 cifras de la app de autenticación devuelve el JWT de administrador. El primer código bueno deja dada de alta la app (el QR ya no se vuelve a enseñar). Un código ya usado no vale. Los códigos falsos cuentan para el bloqueo (5 fallos, 5 minutos). 409 si el billete caducó o la cuenta está bloqueada; 400 en code si el código no es correcto.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);

        var group = app.MapGroup("/api/admin").WithTags("Admin").RequireAuthorization(AuthClaims.AdminPolicy);

        group.MapGet("/injury-types", (IAdminRepository admin, CancellationToken ct) => admin.GetInjuryTypesAsync(ct))
            .WithName("GetAdminInjuryTypes")
            .WithSummary("Catálogo de tipos de lesión")
            .WithDescription("Todos, también los retirados, con su duración media, su orden y cuántas lesiones guardadas los usan. Solo administradores.");

        group.MapPost("/injury-types", (SaveInjuryTypeCommand command, IAdminRepository admin, CancellationToken ct) => admin.SaveInjuryTypeAsync(command with { Code = null }, ct))
            .WithName("CreateInjuryType")
            .WithSummary("Añadir un tipo de lesión")
            .WithDescription("El código sale del nombre y no cambia aunque luego se renombre. 409 si ya hay uno con ese nombre. Solo administradores.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/injury-types/{code}", (string code, SaveInjuryTypeCommand command, IAdminRepository admin, CancellationToken ct) => admin.SaveInjuryTypeAsync(command with { Code = code }, ct))
            .WithName("UpdateInjuryType")
            .WithSummary("Cambiar un tipo de lesión")
            .WithDescription("Nombre, duración media, orden, si se ofrece (active = false lo retira: deja de salir al registrar lesiones nuevas, pero las que ya lo tienen lo conservan) y lo que pregunta: sitio fijo (baseSite) con lo que lo precisa (sites), o clase de sitio (siteKind) con todos los de la clase o solo los de sites; y si lleva grado. El nombre nuevo se ve también en las lesiones ya guardadas; las lesiones ya guardadas conservan su sitio aunque el tipo deje de ofrecerlo. Solo administradores.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/injury-types/{code}", (string code, IAdminRepository admin, CancellationToken ct) => admin.DeleteInjuryTypeAsync(code, ct))
            .WithName("DeleteInjuryType")
            .WithSummary("Borrar un tipo de lesión")
            .WithDescription("Solo si ninguna lesión guardada lo usa (409 si alguna lo tiene: entonces se retira). Solo administradores.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/body-sites", (IAdminRepository admin, CancellationToken ct) => admin.GetBodySitesAsync(ct))
            .WithName("GetAdminBodySites")
            .WithSummary("Catálogo de sitios del cuerpo")
            .WithDescription("Todos, también los retirados, con su clase, zona, grupo, lado y orden, y cuántas lesiones, tipos de lesión y sitios de su grupo los usan. Solo administradores.");

        group.MapPost("/body-sites", (SaveBodySiteCommand command, IAdminRepository admin, CancellationToken ct) => admin.SaveBodySiteAsync(command with { Code = null }, ct))
            .WithName("CreateBodySite")
            .WithSummary("Añadir un sitio del cuerpo")
            .WithDescription("El código sale del nombre y no cambia aunque luego se renombre. El grupo es otro sitio de la misma clase que no esté a su vez en un grupo. 409 si ya hay uno con ese nombre. Solo administradores.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/body-sites/{code}", (string code, SaveBodySiteCommand command, IAdminRepository admin, CancellationToken ct) => admin.SaveBodySiteAsync(command with { Code = code }, ct))
            .WithName("UpdateBodySite")
            .WithSummary("Cambiar un sitio del cuerpo")
            .WithDescription("Nombre, clase, zona, grupo, si tiene lado y cómo concuerda, orden y si se ofrece (active = false lo retira: deja de salir en las lesiones nuevas, pero las que ya lo tienen lo conservan). Un sitio que es grupo de otros no entra en otro grupo ni cambia de clase. Solo administradores.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/body-sites/{code}", (string code, IAdminRepository admin, CancellationToken ct) => admin.DeleteBodySiteAsync(code, ct))
            .WithName("DeleteBodySite")
            .WithSummary("Borrar un sitio del cuerpo")
            .WithDescription("Solo si no lo usa ninguna lesión, ningún tipo de lesión ni ningún sitio de su grupo (409 si no: entonces se retira). Solo administradores.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/jobs", (string? provider, int? requests, IAdminRepository admin, CancellationToken ct) => admin.GetJobsAsync(provider, requests, ct))
            .WithName("GetJobs")
            .WithSummary("Trabajos en segundo plano y llamadas a webs externas")
            .WithDescription("Cada trabajo (datos de las ligas, actas públicas) con su intervalo, si está en marcha, cuándo toca el siguiente y su última ejecución; el historial de ejecuciones; los contadores de cada web (peticiones de la hora y el día frente a sus límites, pausas) y las últimas llamadas reales (requests, 200 por defecto, filtrables por provider). Solo administradores.");

        group.MapPost("/jobs/{job}/run", (string job, IAdminRepository admin, CancellationToken ct) => admin.RunJobAsync(job, ct))
            .WithName("RunJob")
            .WithSummary("Lanzar un trabajo ahora")
            .WithDescription("Lo pone en marcha sin esperar a su hora (football-data u official-sheets) y devuelve su estado. Los límites de peticiones de cada web se siguen respetando. 409 si ya está en marcha o está desactivado. Solo administradores.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/jobs/runs/review", (ReviewJobRunsCommand command, IAdminRepository admin, CancellationToken ct) => admin.ReviewJobRunsAsync(command, ct))
            .WithName("ReviewJobRuns")
            .WithSummary("Marcar los errores de unas ejecuciones")
            .WithDescription("seen (visto) o solved (solucionado): sus errores, o su fallo si no dejó mensajes, dejan de salir como pendientes en /jobs; null los deja otra vez pendientes. Hasta 200 ejecuciones a la vez, de cualquiera de las dos bases (descargas y trabajos del entorno); devuelve cuántas siguen en el historial y han quedado así (404 si ninguna). Solo administradores.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapDelete("/jobs/runs/{runId:guid}", async (Guid runId, IAdminRepository admin, CancellationToken ct) =>
            {
                await admin.DeleteJobRunAsync(runId, ct);
                return Results.NoContent();
            })
            .WithName("DeleteJobRun")
            .WithSummary("Borrar una ejecución del historial")
            .WithDescription("Se borra con sus errores; las llamadas que hizo siguen en el registro de llamadas. 404 si ya no está y 409 si sigue en marcha. Solo administradores.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/seasons/{seasonYearId:guid}/current", (Guid seasonYearId, IAdminRepository admin, CancellationToken ct) => admin.SetCurrentSeasonAsync(seasonYearId, ct))
            .WithName("SetCurrentSeason")
            .WithSummary("Cambiar la temporada actual")
            .WithDescription("La temporada actual es la que ve quien no elige otra y la única en la que se puede editar (plantillas de club, nombramientos). La sincronización la cambia sola al empezar una temporada nueva. Solo administradores.")
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/football-sync", (IAdminRepository admin, CancellationToken ct) => admin.GetFootballSyncSettingsAsync(ct))
            .WithName("GetFootballSyncSettings")
            .WithSummary("Qué descarga la sincronización de las ligas")
            .WithDescription("La pasada automática (CurrentRound: solo la jornada en curso, de hoy menos daysBack a hoy más daysAhead; FullSeason: la temporada entera), si la jornada lleva plantillas, cada cuántos días toca la pasada completa y cuándo fue la última, la jornada en curso de hoy y las ligas sincronizadas. Solo administradores.");

        group.MapPut("/football-sync", (UpdateFootballSyncSettingsCommand command, IAdminRepository admin, CancellationToken ct) => admin.UpdateFootballSyncSettingsAsync(command, ct))
            .WithName("UpdateFootballSyncSettings")
            .WithSummary("Cambiar la sincronización automática de las ligas")
            .WithDescription("Se aplica desde la siguiente pasada. La pasada automática solo puede ser CurrentRound o FullSeason (unas fechas fijas se quedarían viejas). Solo administradores.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPost("/football-sync/run", (RunFootballSyncCommand command, IAdminRepository admin, CancellationToken ct) => admin.RunFootballSyncAsync(command, ct))
            .WithName("RunFootballSync")
            .WithSummary("Sincronizar ahora las ligas, eligiendo qué")
            .WithDescription("scope: CurrentRound (la jornada en curso de los ajustes), DateRange (de from a to, hasta 366 días) o FullSeason. competitionIds limita a esas ligas (vacío = todas). includeRosters descarga también el catálogo de jugadores (por defecto: sí en la temporada completa; en la jornada, lo de los ajustes; en fechas, no). Con fechas solo se tocan los partidos de esos días, sus clasificaciones y los equipos nuevos; los partidos ocultos por la API solo se releen si ya estaban guardados. 409 si ya está en marcha. Solo administradores.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/live-downloads", (IAdminRepository admin, CancellationToken ct) => admin.GetLiveDownloadsAsync(ct))
            .WithName("GetLiveDownloads")
            .WithSummary("Descargas en directo")
            .WithDescription("Lo que está descargando (o descargó por última vez) la sincronización de las ligas: cada liga con su fase y sus cifras y los últimos partidos, equipos, clasificaciones y plantillas tocados. Y la cola de actas pedidas a la federación: cada partido con su estado, los límites de asturfutbol.es (hora y día), la pausa si la hay y cuándo terminaría. Solo administradores.");

        group.MapGet("/presence", (string? q, IAdminRepository admin, CancellationToken ct) => admin.GetPresenceAsync(q, ct))
            .WithName("GetPresence")
            .WithSummary("Gente en sesión")
            .WithDescription("Las sesiones de las cuentas (club, cuerpo técnico y jugadores) con señales en los últimos 30 minutos: nombre, email, equipos, página en la que están, dispositivo y estado (online si han dado señales en los últimos 150 segundos, idle si no). `q` busca por nombre, email o equipo. Vive en memoria: solo para verlo, sin guardar nada. Solo administradores.");

        group.MapPost("/sheet-downloads/cancel", (bool? onlyFinished, IAdminRepository admin, CancellationToken ct) => admin.CancelSheetDownloadsAsync(onlyFinished ?? false, ct))
            .WithName("CancelSheetDownloads")
            .WithSummary("Vaciar la cola de actas")
            .WithDescription("Quita de la cola las actas pendientes (onlyFinished=true: solo limpia la lista de las ya terminadas). Devuelve cuántas filas se quitan. Solo administradores.");

        group.MapGet("/payment-events", (Guid? licenseId, int? max, IAdminRepository admin, CancellationToken ct) => admin.GetPaymentEventsAsync(licenseId, max, ct))
            .WithName("ListPaymentEvents")
            .WithSummary("Cola de eventos de la pasarela")
            .WithDescription("Los avisos de la pasarela (webhooks de Stripe o eventos de la simulada) del más reciente al primero: tipo, estado (pending, processed, ignored, failed), intentos, próximo reintento, error y qué hicieron en la licencia. licenseId filtra por licencia. Solo administradores.");

        group.MapPost("/payment-events/{id:guid}/retry", (Guid id, IAdminRepository admin, CancellationToken ct) => admin.RetryPaymentEventAsync(id, ct))
            .WithName("RetryPaymentEvent")
            .WithSummary("Reintentar un evento de la pasarela")
            .WithDescription("Lo vuelve a poner en la cola para aplicarlo ya (por ejemplo, uno fallido tras arreglar la causa). Solo administradores.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/licenses/{licenseId:guid}/simulate", async (Guid licenseId, SimulateLicenseEventRequest request, IAdminRepository admin, CancellationToken ct) =>
            new SimulateLicenseEventResponse(await admin.SimulateLicenseEventAsync(licenseId, request.Event, ct)))
            .WithName("SimulateLicenseEvent")
            .WithSummary("Simular un aviso de la pasarela")
            .WithDescription("Solo con la pasarela simulada y licencias con suscripción. RenewalPaid: cobra la renovación que toca (invoice.paid); RenewalFailed: la rechaza (invoice.payment_failed, con su intento y el siguiente reintento); SubscriptionDeleted: da la suscripción por terminada (customer.subscription.deleted). Deja el evento en la cola, como haría Stripe. Solo administradores.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/licenses", (IAdminRepository admin, CancellationToken ct) => admin.GetLicensesAsync(ct))
            .WithName("GetLicensesOverview")
            .WithSummary("Licencias y cobros de todos los clubes")
            .WithDescription("Cada licencia con su estado de cobro (trial, trial-plan, active, grace, unpaid, cancelled, trial-ended), si da acceso, los técnicos y las ampliaciones del espacio de vídeo contratados, el espacio del club y lo que ocupan sus vídeos, la próxima renovación y su importe, lo que debe y desde cuándo, y lo cobrado; un resumen (en prueba, al día, en gracia, impagadas, lo que se debe, lo cobrado y el ingreso mensual recurrente) y los últimos pagos. Solo administradores.");

        group.MapGet("/email", (IAdminRepository admin, CancellationToken ct) => admin.GetEmailSetupAsync(ct))
            .WithName("GetAdminEmailSetup")
            .WithSummary("Cómo está configurado el envío de correo")
            .WithDescription("Modo (folder: no sale ninguno; test: solo a la lista de pruebas; live: a todos), servidor, remitente, a dónde van las respuestas, la lista de pruebas, si hay usuario del servidor (nunca la contraseña) y, si no puede salir ningún correo, por qué. Solo administradores.");

        group.MapPost("/email/test", (SendTestEmailsCommand command, IAdminRepository admin, CancellationToken ct) => admin.SendTestEmailsAsync(command, ct))
            .WithName("SendAdminTestEmails")
            .WithSummary("Mandar un ejemplo de cada correo de la app")
            .WithDescription("Manda en el momento, sin la cola ni reintentos, un ejemplo de cada correo (verificar la cuenta, contraseña nueva, contraseña cambiada y cambio de horario a la federación) a la dirección dada, con «Prueba ·» delante del asunto y enlaces que no valen. Devuelve qué ha pasado con cada uno: aceptado por el servidor, guardado en la carpeta (en pruebas, si la dirección no está en la lista) o el fallo. 400 si la dirección no es válida. Solo administradores.")
            .ProducesValidationProblem();

        group.MapGet("/licensing-settings", (IAdminRepository admin, CancellationToken ct) => admin.GetLicensingSettingsAsync(ct))
            .WithName("GetLicensingSettings")
            .WithSummary("Precios y prueba de las licencias")
            .WithDescription("Moneda, días de prueba, técnicos de la prueba, tope de licencias de técnico por club, espacio de vídeo (GB que incluye la licencia de club, GB de cada ampliación y ampliaciones por club como mucho) y los precios mensual y anual en céntimos con IVA (con sus ids de precio de Stripe) de la licencia de club (Club), de cada licencia de técnico (StaffSeat), de cada ampliación del espacio (StoragePack) y de las individuales (IndividualPlayer, IndividualCoach). provider es la pasarela del entorno (configuración, no editable aquí). Solo administradores.");

        group.MapPut("/licensing-settings", (UpdateLicensingSettingsCommand command, IAdminRepository admin, CancellationToken ct) => admin.UpdateLicensingSettingsAsync(command, ct))
            .WithName("UpdateLicensingSettings")
            .WithSummary("Cambiar precios y prueba de las licencias")
            .WithDescription("Sustituye la moneda, la prueba (días y técnicos), el tope de técnicos por club, el espacio de vídeo (incluido, tamaño de cada ampliación y tope) y todos los precios (Club, StaffSeat, StoragePack, IndividualPlayer e IndividualCoach). Vale para las altas, pruebas y renovaciones nuevas: las suscripciones ya creadas en Stripe siguen cobrando su precio hasta que se cambie su renovación (con la pasarela simulada, la próxima renovación ya cobra el precio nuevo). Los ids de Stripe empiezan por price_. Solo administradores.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/club-invitations", (IAdminRepository admin, CancellationToken ct) => admin.GetClubInvitationsAsync(ct))
            .WithName("GetClubInvitations")
            .WithSummary("Invitaciones de clubes a la beta")
            .WithDescription("Todas, de la más reciente a la más antigua, con su estado (available, used, expired, revoked) y el club que la usó. Solo administradores.");

        group.MapGet("/club-invitations/clubs", (string? q, IAdminRepository admin, CancellationToken ct) => admin.SearchInvitationClubsAsync(q, ct))
            .WithName("SearchInvitationClubs")
            .WithSummary("Buscar clubes para invitarlos")
            .WithDescription("Hasta 20 clubes del catálogo cuyo nombre o el de uno de sus equipos contiene q (sin tildes ni mayúsculas; desde 2 letras), con sus equipos y ligas, la cuenta si ya se han dado de alta y su invitación (la disponible o, si no, la última). teamId es el que se manda al crear la invitación. Solo administradores.");

        group.MapPost("/club-invitations", (CreateClubInvitationCommand command, IAdminRepository admin, CancellationToken ct) => admin.CreateClubInvitationAsync(command, ct))
            .WithName("CreateClubInvitation")
            .WithSummary("Crear una invitación de club")
            .WithDescription("Genera un código de un solo uso para que un club se dé de alta durante la beta cerrada (Registration:ClubInviteRequired). note es para el administrador; expiresInDays, opcional (1-365). Solo administradores.")
            .ProducesValidationProblem();

        group.MapPost("/club-invitations/{id:guid}/revoke", (Guid id, IAdminRepository admin, CancellationToken ct) => admin.RevokeClubInvitationAsync(id, ct))
            .WithName("RevokeClubInvitation")
            .WithSummary("Anular una invitación de club")
            .WithDescription("Deja de servir para darse de alta. Una ya usada no se puede anular (422). Solo administradores.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/clubs", (IAdminRepository admin, CancellationToken ct) => admin.GetClubsAsync(ct))
            .WithName("GetAdminClubs")
            .WithSummary("Clubes con cuenta y su verificación")
            .WithDescription("Todos los clubes dados de alta, por nombre, con sus equipos, la fecha de alta y desde cuándo están verificados (verifiedAt; null si no lo están). Un club se verifica aceptando el correo que le llega al darse de alta. Solo administradores.");

        group.MapPost("/clubs/{id:guid}/verification-email", (Guid id, IAdminRepository admin, CancellationToken ct) => admin.SendClubVerificationEmailAsync(id, ct))
            .WithName("SendClubVerificationEmail")
            .WithSummary("Volver a mandar a un club el correo para verificar su cuenta")
            .WithDescription("Para el club que no lo recibió o al que le caducó (el enlace vale 7 días): le llega al correo de su cuenta. Como mucho uno cada 2 minutos y 5 al día por cuenta, también los que pide el propio club (409). 409 si ya está verificado; 503 si el envío de correo no está configurado. Solo administradores.")
            .Produces<VerificationEmailDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        group.MapPost("/teams/{teamId:guid}/crest", (Guid teamId, ImportCrestRequest request, IAdminRepository admin, CancellationToken ct) => admin.ImportTeamCrestAsync(teamId, request.Url, ct))
            .WithName("ImportTeamCrest")
            .WithSummary("Importar el escudo de un equipo desde una URL")
            .WithDescription("Para los equipos que no tienen escudo guardado ni en el proveedor de datos: descarga la imagen (nunca de asturfutbol.es, de donde solo se leen actas) (png, jpg, gif, webp o svg, hasta 2 MB) y la guarda en Crests:Directory; a partir de entonces crestUrl apunta a GET /api/teams/{teamId}/crest. Solo administradores.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        return app;
    }
}

internal sealed record SimulateLicenseEventRequest(Atilen.Application.Licensing.SimulatedLicenseEvent Event);

internal sealed record SimulateLicenseEventResponse(string Summary);


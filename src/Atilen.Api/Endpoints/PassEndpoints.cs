using Atilen.Application.Abstractions.Identity;
using Atilen.Repository.Passes;

namespace Atilen.Api.Endpoints;

internal static class PassEndpoints
{
    public static IEndpointRouteBuilder MapPassEndpoints(this IEndpointRouteBuilder app)
    {
        // Pases por partido: lo único que abre lo interno (acta interna y vídeos) a alguien de fuera de la plantilla.
        var squadPasses = app.MapGroup("/api/squads/{squadId:guid}/matches/{matchId:guid}/passes").WithTags("Pases").RequireAuthorization();

        squadPasses.MapGet("/", (Guid squadId, Guid matchId, IPassesRepository passes, CancellationToken ct) => passes.ListMatchPassesAsync(squadId, matchId, ct))
            .WithName("ListMatchPasses")
            .WithSummary("Pases generados para un partido")
            .WithDescription("Solo el club propietario o el cuerpo técnico vigente de la plantilla. Incluye los precios vigentes del partido, si hay acta y vídeo, y cada pase con su código, a quién va, si se canjeó y quién. canGive dice si quien pregunta puede dar y revocar pases (el club o el primer entrenador vigente); al resto del cuerpo técnico le salen todos con canRevoke a false.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        squadPasses.MapPost("/", (Guid squadId, Guid matchId, CreateMatchPassRequest request, IPassesRepository passes, CancellationToken ct) =>
                passes.CreateMatchPassAsync(squadId, matchId, request, ct))
            .WithName("CreateMatchPass")
            .WithSummary("Generar un pase para un partido")
            .WithDescription("Solo el club propietario o el primer entrenador vigente de la plantilla, para partidos ya jugados (el resto del cuerpo técnico recibe 403, squad.head_coach_only). Devuelve un código de un solo uso (también como enlace {frontal}/pase/{código}) que abre el acta interna, los vídeos o ambos de ese partido a la cuenta que lo canjee; con allowsDownload también puede descargar los vídeos. Sin precio se aplica el del club para ese partido. Caduca si no se canjea en Passes:RedeemDays días. Con sendTo va a esa cuenta: solo ella puede canjearlo, le llega un aviso y le espera en «Mis pases» (409 si la cuenta no sale en el buscador de destinatarios o ya ve lo interno de la plantilla).")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        squadPasses.MapDelete("/{passId:guid}", (Guid squadId, Guid matchId, Guid passId, IPassesRepository passes, CancellationToken ct) =>
                passes.RevokeMatchPassAsync(squadId, matchId, passId, ct))
            .WithName("RevokeMatchPass")
            .WithSummary("Revocar un pase")
            .WithDescription("Solo el club propietario o el primer entrenador vigente (el resto del cuerpo técnico recibe 403, squad.head_coach_only), y solo mientras nadie lo haya canjeado: uno ya canjeado, de pago o gratis, no se revoca (422, pass.redeemed_cannot_revoke) y quien lo canjeó conserva el acceso.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        app.MapGet("/api/squads/{squadId:guid}/pass-recipients", (Guid squadId, string? q, IPassesRepository passes, CancellationToken ct) =>
                passes.SearchRecipientsAsync(squadId, q, ct))
            .WithTags("Pases")
            .RequireAuthorization()
            .WithName("SearchPassRecipients")
            .WithSummary("Buscar a qué cuenta mandar un pase")
            .WithDescription("Solo quien puede dar pases de la plantilla: el club propietario o su primer entrenador vigente. Con al menos 2 letras, hasta 20 cuentas cuyo nombre se parece a q (con la tolerancia del buscador): los clubes y los técnicos con perfil (los mismos que da el buscador a cualquiera), los jugadores con cuenta de las plantillas que lleva quien busca y quien ya trató con él (pidió acceso al club, o canjeó o recibió uno de sus pases). Nunca quien ya ve lo interno de esta plantilla (su club, su cuerpo técnico de hoy y sus jugadores) ni la propia cuenta. Sin correos ni fotos.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        var mine = app.MapGroup("/api/passes").WithTags("Pases").RequireAuthorization();

        mine.MapGet("/mine", (IPassesRepository passes, CancellationToken ct) => passes.ListMineAsync(ct))
            .WithName("ListMyPasses")
            .WithSummary("Mis pases y mis solicitudes")
            .WithDescription("Pases canjeados por la cuenta (con el partido y lo que abren) y sus solicitudes de acceso, con el código listo para canjear de las aprobadas.");

        mine.MapGet("/given", (IPassesRepository passes, CancellationToken ct) => passes.ListGivenAsync(ct))
            .WithName("ListGivenPasses")
            .WithSummary("Pases que he dado")
            .WithDescription("El técnico, los que ha generado él (desde el acta interna o desde «Mis pases»); el club, todos los de sus equipos: los suyos, los de sus solicitudes aprobadas y los de su cuerpo técnico, con quién lo dio. Cada uno con el partido, lo que abre, el precio, el estado y, si se canjeó, quién y cuándo; canRevoke solo si nadie lo ha canjeado y la cuenta sigue pudiendo dar pases de esa plantilla. Los 500 más recientes. canGive dice si la cuenta puede dar pases ahora (club con equipos o primer entrenador vigente de alguna plantilla). Las demás cuentas reciben la lista vacía.");

        mine.MapGet("/giveable", (IPassesRepository passes, CancellationToken ct) => passes.ListGiveableAsync(ct))
            .WithName("ListGiveableMatches")
            .WithSummary("Partidos de los que puedo dar pases")
            .WithDescription("Las plantillas de las que la cuenta puede dar pases (el club, las de sus equipos de cualquier temporada; el técnico, aquellas de las que hoy es el primer entrenador), cada una con sus partidos ya jugados y si tienen acta interna y vídeo, para elegir el partido al generar un pase desde «Mis pases». El pase se genera con POST /api/squads/{squadId}/matches/{matchId}/passes, con las mismas comprobaciones que desde el acta interna. Las demás cuentas reciben la lista vacía.");

        mine.MapPost("/requests", (PassAccessRequest request, IPassesRepository passes, CancellationToken ct) => passes.CreateRequestAsync(request, ct))
            .WithName("CreatePassRequest")
            .WithSummary("Solicitar acceso a lo interno de un partido")
            .WithDescription("Solo para plantillas públicas de un club, partidos ya jugados y cuentas de fuera de la plantilla. Llega al club como aviso; al aprobarla se genera un pase para quien la pidió, al precio que fije el club.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        mine.MapDelete("/requests/{requestId:guid}", (Guid requestId, IPassesRepository passes, CancellationToken ct) => passes.CancelRequestAsync(requestId, ct))
            .WithName("CancelPassRequest")
            .WithSummary("Retirar una solicitud pendiente")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        mine.MapGet("/{code}", (string code, IPassesRepository passes, CancellationToken ct) => passes.GetByCodeAsync(code, ct))
            .WithName("GetPassByCode")
            .WithSummary("Ver un pase antes de canjearlo")
            .WithDescription("Partido, equipo, club, lo que incluye, precio y estado. No revela quién lo canjeó.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        mine.MapPost("/{code}/redeem", (string code, IPassesRepository passes, CancellationToken ct) => passes.RedeemAsync(code, ct))
            .WithName("RedeemPass")
            .WithSummary("Canjear un pase")
            .WithDescription("Lo deja ligado a esta cuenta para siempre (un solo canje). Si tiene precio lo cobra con la pasarela configurada (de momento simulada) y registra el reparto: Passes:ClubSharePercent para el club y el resto para la plataforma. Los de la propia plantilla no lo necesitan (409).")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        var club = app.MapGroup("/api/clubs/me/passes").WithTags("Pases").RequireAuthorization();

        club.MapGet("/requests", (IPassesRepository passes, CancellationToken ct) => passes.ListClubRequestsAsync(ct))
            .WithName("ListClubPassRequests")
            .WithSummary("Solicitudes de acceso recibidas")
            .WithDescription("Solo cuentas de club. Primero las pendientes; después las 50 últimas decididas.")
            .ProducesProblem(StatusCodes.Status403Forbidden);

        club.MapPost("/requests/{requestId:guid}/approve", (Guid requestId, ApprovePassRequest request, IPassesRepository passes, CancellationToken ct) =>
                passes.ApproveRequestAsync(requestId, request, ct))
            .WithName("ApprovePassRequest")
            .WithSummary("Aprobar una solicitud y generar su pase")
            .WithDescription("Genera un pase de un solo uso que solo puede canjear quien lo pidió. Sin precio se aplica el del club para ese partido.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        club.MapPost("/requests/{requestId:guid}/reject", (Guid requestId, IPassesRepository passes, CancellationToken ct) => passes.RejectRequestAsync(requestId, ct))
            .WithName("RejectPassRequest")
            .WithSummary("Rechazar una solicitud")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        club.MapGet("/prices", (IPassesRepository passes, CancellationToken ct) => passes.GetClubPricesAsync(ct))
            .WithName("GetClubPassPrices")
            .WithSummary("Precios de los pases del club")
            .WithDescription("Precio por defecto del acta y del vídeo, el reparto (Passes:ClubSharePercent) y cada partido jugado de sus equipos con su precio propio si lo tiene.")
            .ProducesProblem(StatusCodes.Status403Forbidden);

        club.MapPut("/prices", (ClubPassPricesRequest request, IPassesRepository passes, CancellationToken ct) => passes.SetClubPricesAsync(request, ct))
            .WithName("SetClubPassPrices")
            .WithSummary("Cambiar los precios por defecto")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden);

        club.MapPut("/prices/squads/{squadId:guid}/matches/{matchId:guid}", (Guid squadId, Guid matchId, MatchPassPriceRequest request, IPassesRepository passes, CancellationToken ct) =>
                passes.SetMatchPriceAsync(squadId, matchId, request, ct))
            .WithName("SetMatchPassPrice")
            .WithSummary("Precio propio de un partido")
            .WithDescription("null en un precio vuelve al del club. Solo partidos jugados de los equipos del club.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        club.MapGet("/earnings", (IPassesRepository passes, CancellationToken ct) => passes.GetClubEarningsAsync(ct))
            .WithName("GetClubPassEarnings")
            .WithSummary("Ventas de pases del club")
            .WithDescription("Totales (bruto, parte del club y parte de la plataforma) y las ventas recientes.")
            .ProducesProblem(StatusCodes.Status403Forbidden);

        var payouts = app.MapGroup("/api/clubs/me/payouts").WithTags("Pases").RequireAuthorization();

        payouts.MapGet("/", (IPassesRepository passes, CancellationToken ct) => passes.GetClubPayoutsAsync(ct))
            .WithName("GetClubPayouts")
            .WithSummary("Saldo y cobros del club")
            .WithDescription("Solo cuentas de club. Lo acumulado con los pases que se puede cobrar, lo que va de camino al banco y lo ya cobrado, la cuenta de cobro (estado y últimos dígitos; el número entero solo lo tiene la pasarela), los cobros y los movimientos del saldo con el saldo tras cada uno. Si la cuenta seguía en revisión, le pregunta antes a la pasarela.")
            .ProducesProblem(StatusCodes.Status403Forbidden);

        payouts.MapPost("/account", (IPassesRepository passes, CancellationToken ct) => passes.StartPayoutOnboardingAsync(ct))
            .WithName("StartPayoutOnboarding")
            .WithSummary("Dar de alta la cuenta de cobro")
            .WithDescription("Solo cuentas de club. Devuelve adónde ir: el alta en la pasarela de pagos, donde el club pone su CIF y su cuenta bancaria (la app no los guarda), o la página de cobros si no hace falta. Con la pasarela simulada la cuenta queda activa al momento con una cuenta bancaria de prueba.")
            .ProducesProblem(StatusCodes.Status403Forbidden);

        payouts.MapPost("/", (IPassesRepository passes, CancellationToken ct) => passes.RequestPayoutAsync(ct))
            .WithName("RequestClubPayout")
            .WithSummary("Cobrar lo acumulado")
            .WithDescription("Solo cuentas de club con la cuenta de cobro activa. Manda todo el saldo a la cuenta bancaria del club, a partir de Passes:MinPayoutCents (409 si no llega). Dos cobros a la vez del mismo club: el segundo recibe 409. Si la pasarela lo rechaza, el importe vuelve al saldo y responde 409 con el motivo.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        app.MapGet("/api/admin/pass-history", (Guid? clubId, DateOnly? from, DateOnly? to, IPassesRepository passes, CancellationToken ct) =>
                passes.GetPassHistoryAsync(clubId, from, to, ct))
            .WithTags("Admin")
            .RequireAuthorization(AuthClaims.AdminPolicy)
            .WithName("GetPassHistory")
            .WithSummary("Histórico de pases")
            .WithDescription("Solo administrador. Todos los pases generados (por la fecha en que se generaron, filtrables por club y por días de la hora de aquí): quién y cómo los generó, qué pasó con ellos y, si se vendieron, cuánto se pagó, el reparto, la pasarela y su referencia. Devuelve los 1.000 más recientes con los totales de todo el filtro.")
            .ProducesValidationProblem();

        app.MapGet("/api/admin/pass-transactions", (Guid? clubId, DateOnly? from, DateOnly? to, IPassesRepository passes, CancellationToken ct) =>
                passes.GetPassTransactionsAsync(clubId, from, to, ct))
            .WithTags("Admin")
            .RequireAuthorization(AuthClaims.AdminPolicy)
            .WithName("GetPassTransactions")
            .WithSummary("Histórico interno de transacciones")
            .WithDescription("Solo administrador. El libro de movimientos del dinero de los pases: cada venta (con lo del club y lo de la plataforma), cada cobro de un club y cada cobro devuelto, con el saldo del club tras cada línea y cómo va cada cobro. Devuelve los 1.000 más recientes del filtro con sus totales, el saldo que los clubes tienen sin cobrar y lo que va de camino al banco.")
            .ProducesValidationProblem();

        app.MapGet("/api/admin/pass-earnings", (IPassesRepository passes, CancellationToken ct) => passes.GetPlatformEarningsAsync(ct))
            .WithTags("Admin")
            .RequireAuthorization(AuthClaims.AdminPolicy)
            .WithName("GetPlatformPassEarnings")
            .WithSummary("Ventas de pases de toda la plataforma")
            .WithDescription("Solo administrador. Totales y desglose por club de lo vendido, lo que corresponde a cada club y lo de la plataforma.");

        return app;
    }
}

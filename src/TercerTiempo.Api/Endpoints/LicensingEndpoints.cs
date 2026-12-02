using TercerTiempo.Repository.Licensing;

namespace TercerTiempo.Api.Endpoints;

internal static class LicensingEndpoints
{
    public static IEndpointRouteBuilder MapLicensingEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/licensing").WithTags("Licencias").RequireAuthorization();

        group.MapGet("/plans", (ILicensingRepository licensing, CancellationToken ct) => licensing.GetCatalogAsync(ct))
            .AllowAnonymous()
            .WithName("GetLicensingPlans")
            .WithSummary("Precios de las licencias")
            .WithDescription("Público. El precio mensual y anual de la licencia de club (el primer equipo y sus filiales, con todas las funciones para el club), de cada licencia de técnico y de las licencias individuales de jugador y de entrenador sin club, la prueba (días y técnicos incluidos), el tope de técnicos por club y la pasarela en uso («mock» = pago simulado).");

        group.MapGet("/status", (ILicensingRepository licensing, CancellationToken ct) => licensing.GetStatusAsync(ct))
            .WithName("GetLicensingStatus")
            .WithSummary("Estado de licencia de la cuenta")
            .WithDescription("Para cualquier cuenta: si pertenece a algún equipo con licencia vigente (prueba o pagada) y la licencia de cada club al que pertenece (club: la suya, con todos sus equipos; técnico o jugador: la de los clubes de sus plantillas, con solo sus equipos), con su renovación, los técnicos contratados y los de cada equipo; si puede usar sus herramientas propias (por su club o por su licencia individual) y, para jugadores y entrenadores, su licencia individual si la tiene o si no le cubre ningún club (entonces estrena la prueba). Incluye los precios.");

        group.MapGet("/club", (ILicensingRepository licensing, CancellationToken ct) => licensing.GetClubLicenseAsync(ct))
            .WithName("GetClubLicense")
            .WithSummary("Licencia del club")
            .WithDescription("Solo clubes. Una licencia de club, que cubre el primer equipo y sus filiales con todas las funciones para el club, más las licencias de técnico contratadas (una bolsa para todos sus equipos). Empieza con la prueba (con unos técnicos incluidos) al darse de alta y después se paga como suscripción mensual o anual. Sin licencia vigente, el club, su cuerpo técnico y sus jugadores pierden el acceso a los datos privados de sus equipos (no se borran).")
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("/club/checkout", (LicenseCheckoutRequest request, ILicensingRepository licensing, CancellationToken ct) => licensing.BeginCheckoutAsync(request, ct))
            .WithName("BeginLicenseCheckout")
            .WithSummary("Contratar la licencia de club")
            .WithDescription("Solo clubes sin suscripción en marcha. Crea la sesión de pago de la suscripción del club (licencia de club y, si se piden ya, licencias de técnico) y devuelve la URL a la que llevar al club (Stripe Checkout, o una página del propio frontal con la pasarela simulada). Los técnicos deben cubrir los nombramientos que ya tiene el club. Si queda prueba o periodo pagado, hoy no se cobra nada: el primer cobro llega al acabarse.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        var me = group.MapGroup("/me");

        me.MapGet("", (ILicensingRepository licensing, CancellationToken ct) => licensing.GetMyLicenseAsync(ct))
            .WithName("GetMyLicense")
            .WithSummary("Mi licencia individual")
            .WithDescription("Solo jugadores y entrenadores. La licencia individual de la cuenta, para sus herramientas propias (biblioteca, planificación y seguimiento; el entrenador, también la previa de los partidos) cuando no le cubre la de un club. Nunca abre los datos privados de ningún equipo. La primera vez estrena la prueba (una sola por cuenta). CoveredByClub dice si ahora mismo ya le cubre la licencia de su club.")
            .ProducesProblem(StatusCodes.Status403Forbidden);

        me.MapPost("/checkout", (LicenseRenewalRequest request, ILicensingRepository licensing, CancellationToken ct) => licensing.BeginMyCheckoutAsync(request, ct))
            .WithName("BeginMyLicenseCheckout")
            .WithSummary("Contratar la licencia individual")
            .WithDescription("Solo jugadores y entrenadores sin suscripción en marcha y a los que no cubre la licencia de un club (409 si les cubre). Crea la sesión de pago y devuelve la URL a la que llevarlos (Stripe Checkout o, con la pasarela simulada, una página del propio frontal). Si queda prueba o periodo pagado, hoy no se cobra nada.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        me.MapPost("/checkout/{sessionId}/confirm", (string sessionId, ILicensingRepository licensing, CancellationToken ct) => licensing.ConfirmMyPaymentAsync(sessionId, ct))
            .WithName("ConfirmMyLicensePayment")
            .WithSummary("Confirmar el pago de la licencia individual")
            .WithDescription("Como el de la licencia de club, para un pago de la licencia individual de quien lo pide. 409 si aún no está pagado; repetirlo no cambia nada.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        me.MapPut("/renewal", (LicenseRenewalRequest request, ILicensingRepository licensing, CancellationToken ct) => licensing.ChangeMyRenewalAsync(request, ct))
            .WithName("ChangeMyLicenseRenewal")
            .WithSummary("Cambiar la facturación de la licencia individual")
            .WithDescription("Pasa a facturación mensual o anual a partir de la próxima renovación (durante la prueba, ya).")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);

        me.MapPost("/renewal/cancel", (ILicensingRepository licensing, CancellationToken ct) => licensing.CancelMyRenewalAsync(ct))
            .WithName("CancelMyLicenseRenewal")
            .WithSummary("Cancelar la renovación de la licencia individual")
            .WithDescription("Deja de renovarse; sus herramientas siguen hasta el final de lo pagado (o de la prueba) y lo que guardó se conserva.");

        me.MapPost("/renewal/resume", (ILicensingRepository licensing, CancellationToken ct) => licensing.ResumeMyRenewalAsync(ct))
            .WithName("ResumeMyLicenseRenewal")
            .WithSummary("Reactivar la renovación de la licencia individual")
            .WithDescription("Mientras la licencia sigue vigente: vuelve a renovarse con la misma facturación.");

        group.MapGet("/checkout/{sessionId}", (string sessionId, ILicensingRepository licensing, CancellationToken ct) => licensing.GetCheckoutAsync(sessionId, ct))
            .WithName("GetLicenseCheckout")
            .WithSummary("Detalle de un pago")
            .WithDescription("Solo el club o la persona del pago (licencia de club o individual).")
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/checkout/{sessionId}/confirm", (string sessionId, ILicensingRepository licensing, CancellationToken ct) => licensing.ConfirmPaymentAsync(sessionId, ct))
            .WithName("ConfirmLicensePayment")
            .WithSummary("Confirmar un pago")
            .WithDescription("Pregunta a la pasarela por la sesión y, si está completada, da de alta la suscripción del club. Con Stripe es la vuelta del club tras pagar (el webhook hace lo mismo desde la cola de eventos, lo que llegue antes); con la pasarela simulada, después de pagar en su página. 409 si aún no está pagada. Repetirlo no cambia nada.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/checkout/{sessionId}/simulate", (string sessionId, SimulatedPaymentRequest request, ILicensingRepository licensing, CancellationToken ct) => licensing.SimulatePaymentAsync(sessionId, request, ct))
            .WithName("SimulateLicensePayment")
            .WithSummary("Pagar en la pasarela simulada")
            .WithDescription("Solo con Licensing:Provider = mock y solo el club o la persona del pago. Hace de Stripe Checkout con sus tarjetas de prueba: Succeeded completa la sesión y deja en la cola de eventos los mismos avisos que mandaría Stripe (checkout.session.completed y, si se cobra ya, invoice.paid); el resto la rechaza con el código de Stripe (card_declined, insufficient_funds, expired_card, authentication_failed). No se envían datos de tarjeta.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/club/renewal", (LicenseRenewalRequest request, ILicensingRepository licensing, CancellationToken ct) => licensing.ChangeRenewalAsync(request, ct))
            .WithName("ChangeLicenseRenewal")
            .WithSummary("Cambiar la facturación")
            .WithDescription("Solo clubes con la licencia contratada. Pasa a facturación mensual o anual a partir de la próxima renovación (durante la prueba, ya).")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/club/staff-seats", (StaffSeatsRequest request, ILicensingRepository licensing, CancellationToken ct) => licensing.ChangeStaffSeatsAsync(request, ct))
            .WithName("ChangeStaffSeats")
            .WithSummary("Comprar o quitar licencias de técnico")
            .WithDescription("Solo clubes, una vez contratada la licencia de club y con la renovación activa. Fija cuántas licencias de técnico tiene el club (una bolsa para todos sus equipos). Las que se añaden valen ya y, si hay un periodo pagado, se cobra al momento su parte proporcional hasta la renovación; durante la prueba no se cobra nada hasta el primer cobro. Las que se quitan valen desde la próxima renovación y nunca por debajo de los nombramientos vigentes o pendientes.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPut("/club/storage-packs", (StoragePacksRequest request, ILicensingRepository licensing, CancellationToken ct) => licensing.ChangeStoragePacksAsync(request, ct))
            .WithName("ChangeStoragePacks")
            .WithSummary("Ampliar o reducir el espacio de vídeo del club")
            .WithDescription("Solo clubes, una vez contratada la licencia de club y con la renovación activa. Fija cuántas ampliaciones del espacio de vídeo tiene el club (cada una suma StoragePackGb a lo que incluye la licencia, para todos sus equipos). Las que se añaden valen ya y, con un periodo pagado, se cobra al momento su parte proporcional hasta la renovación. Las que se quitan valen desde la próxima renovación (el espacio baja ya) y nunca por debajo de lo que ocupan los vídeos del club: 409 si no cabrían.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPost("/club/renewal/cancel", (ILicensingRepository licensing, CancellationToken ct) => licensing.CancelRenewalAsync(ct))
            .WithName("CancelLicenseRenewal")
            .WithSummary("Cancelar la renovación")
            .WithDescription("Solo clubes. La suscripción deja de renovarse; el club conserva el acceso hasta el final de lo pagado (o de la prueba).");

        group.MapPost("/club/renewal/resume", (ILicensingRepository licensing, CancellationToken ct) => licensing.ResumeRenewalAsync(ct))
            .WithName("ResumeLicenseRenewal")
            .WithSummary("Reactivar la renovación")
            .WithDescription("Solo clubes, mientras la licencia sigue vigente: vuelve a renovarse con la misma facturación y los mismos técnicos.");

        // Avisos de Stripe: el cuerpo se lee tal cual porque la firma se calcula sobre él. Se guardan en la cola de eventos y
        // se responde enseguida; los aplica el proceso de la cola, con reintentos.
        group.MapPost("/stripe/webhook", async (HttpRequest request, ILicensingRepository licensing, CancellationToken ct) =>
            {
                using var reader = new StreamReader(request.Body);
                var payload = await reader.ReadToEndAsync(ct);
                await licensing.HandleWebhookAsync(payload, request.Headers["Stripe-Signature"].ToString(), ct);
                return Results.Ok();
            })
            .AllowAnonymous()
            .ExcludeFromDescription()
            .WithName("StripeLicenseWebhook");

        return app;
    }
}

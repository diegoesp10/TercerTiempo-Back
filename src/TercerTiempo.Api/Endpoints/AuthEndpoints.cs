using TercerTiempo.Application.Auth;
using TercerTiempo.Application.Auth.ChangePassword;
using TercerTiempo.Application.Auth.Login;
using TercerTiempo.Application.Auth.Register;
using TercerTiempo.Repository.Auth;
using TercerTiempo.Repository.Presence;

namespace TercerTiempo.Api.Endpoints;

internal static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth").WithTags("Auth");

        group.MapGet("/invite/{inviteCode}", (string inviteCode, IAuthRepository auth, CancellationToken ct) => auth.GetInviteAsync(inviteCode, ct))
            .WithName("GetInvite")
            .WithSummary("Consultar un código personal antes del alta")
            .WithDescription("Sin sesión. Devuelve la ficha (nombre, dorsal, posición) y la plantilla que hay detrás de un código personal vigente, para que el jugador confirme que es la suya antes de crear la cuenta. Nunca devuelve otras fichas.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/registration-options", (IAuthRepository auth, CancellationToken ct) => auth.GetRegistrationOptionsAsync(ct))
            .WithName("GetRegistrationOptions")
            .WithSummary("Condiciones del alta")
            .WithDescription("Sin sesión. clubInviteRequired = true durante la beta cerrada: el alta de un club exige en accessCode una invitación generada por el administrador.");

        group.MapGet("/club-invitation/{code}", (string code, IAuthRepository auth, CancellationToken ct) => auth.GetClubInvitationAsync(code, ct))
            .WithName("GetClubInvitation")
            .WithSummary("Consultar una invitación de club antes del alta")
            .WithDescription("Sin sesión. Si la invitación a la beta vale, devuelve para qué club es (clubName): en el alta ese club va fijado y no se puede cambiar. 404 si no existe, ha caducado, se ha usado o se ha anulado.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/register", (RegisterCommand command, IAuthRepository auth, CancellationToken ct) => auth.RegisterAsync(command, ct))
            .WithName("Register")
            .WithSummary("Alta en la plataforma")
            .WithDescription("Crea el usuario y su perfil según accountType y devuelve el JWT ya iniciado. Player: solo necesita el accessCode personal que le ha entregado su club o entrenador; el nombre es el de la ficha y la cuenta queda vinculada a ella al crearse (posición y fecha de nacimiento opcionales). Coach: necesita el accessCode que le ha entregado su club; al crear la cuenta se canjea y entra en el cuerpo técnico de la plantilla del equipo. Club: el nombre del club tal y como figura en GET /api/clubs/catalog; solo puede haber una cuenta por club y al crearla quedan vinculados sus equipos. Jugador o entrenador sin club (independent = true): sin código; el jugador da su nombre y su posición, el entrenador su nombre; empieza con un mes de prueba de la licencia individual y puede entrar en un club más adelante con el código que le den.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/login", (LoginCommand command, IAuthRepository auth, CancellationToken ct) => auth.LoginAsync(command, ct))
            .WithName("Login")
            .WithSummary("Inicio de sesión")
            .WithDescription("Devuelve un JWT (caduca según Jwt:ExpirationMinutes) y la cuenta: perfil de jugador con su plantilla, o perfil de técnico con sus plantillas.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapGet("/me", async (IAuthRepository auth, CancellationToken ct) =>
                await auth.GetMyAccountAsync(ct) is { } account ? Results.Ok(account) : Results.NoContent())
            .WithName("GetMyAccount")
            .WithSummary("Cuenta autenticada")
            .WithDescription("Tipo de cuenta y perfil: el jugador con la plantilla a la que está vinculado; el técnico con las plantillas que gestiona y sus nombramientos; el club con sus equipos y nombramientos. Es también la comprobación de la sesión guardada: sin una sesión de cuenta que valga (sin token, caducado, de antes de cambiar la contraseña o el del administrador) responde 204 sin contenido, nunca 401.")
            .Produces<AccountDto>()
            .Produces(StatusCodes.Status204NoContent);

        group.MapGet("/password", (IAuthRepository auth, CancellationToken ct) => auth.GetPasswordStatusAsync(ct))
            .RequireAuthorization()
            .WithName("GetPasswordStatus")
            .WithSummary("Estado de la contraseña")
            .WithDescription("Cuándo se cambió la contraseña por última vez y si ya se puede volver a cambiar: como mucho un cambio cada 24 horas.");

        group.MapPut("/password", async (ChangePasswordCommand command, IAuthRepository auth, IPresenceRepository presence, CancellationToken ct) =>
            {
                var session = await auth.ChangePasswordAsync(command, ct);
                // El token de antes ya no vale: su sesión sale de la lista de gente en sesión y la nueva entra con su latido.
                await presence.EndAsync(ct);
                return session;
            })
            .RequireAuthorization()
            .WithName("ChangePassword")
            .WithSummary("Cambiar la contraseña")
            .WithDescription("Cualquier cuenta (club, cuerpo técnico o jugador), con su contraseña actual. La nueva: al menos 10 caracteres con mayúscula, minúscula, número y símbolo, 5 caracteres distintos, sin el email, sin palabras o series fáciles de adivinar y distinta de la actual. Como mucho un cambio cada 24 horas (409 si no). Cinco intentos fallidos bloquean la cuenta 15 minutos. Cierra las demás sesiones y devuelve un token nuevo para esta.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }
}

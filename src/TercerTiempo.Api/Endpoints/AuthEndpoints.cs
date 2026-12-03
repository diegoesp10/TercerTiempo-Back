using Microsoft.AspNetCore.Http.HttpResults;
using TercerTiempo.Application.Auth;
using TercerTiempo.Application.Auth.ChangePassword;
using TercerTiempo.Application.Auth.Login;
using TercerTiempo.Application.Auth.PasswordReset;
using TercerTiempo.Application.Auth.Verification;
using TercerTiempo.Application.Auth.Register;
using TercerTiempo.Application.Common;
using TercerTiempo.Hosting;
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

        group.MapPost("/register", async (RegisterCommand command, HttpContext http, IAuthRepository auth, CancellationToken ct) =>
                RefreshCookie.Issue(http, await auth.RegisterAsync(command, ct)))
            .WithName("Register")
            .WithSummary("Alta en la plataforma")
            .WithDescription("Crea el usuario y su perfil según accountType y devuelve el JWT ya iniciado (y la cookie que renueva la sesión, como en /login). Player: solo necesita el accessCode personal que le ha entregado su club o entrenador; el nombre es el de la ficha y la cuenta queda vinculada a ella al crearse (posición y fecha de nacimiento opcionales). Coach: necesita el accessCode que le ha entregado su club; al crear la cuenta se canjea y entra en el cuerpo técnico de la plantilla del equipo. Club: el nombre del club tal y como figura en GET /api/clubs/catalog; solo puede haber una cuenta por club y al crearla quedan vinculados sus equipos. Jugador o entrenador sin club (independent = true): sin código; el jugador da su nombre y su posición, el entrenador su nombre; empieza con un mes de prueba de la licencia individual y puede entrar en un club más adelante con el código que le den.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/login", async (LoginCommand command, HttpContext http, IAuthRepository auth, CancellationToken ct) =>
                RefreshCookie.Issue(http, await auth.LoginAsync(command, ct)))
            .WithName("Login")
            .WithSummary("Inicio de sesión")
            .WithDescription("Devuelve un JWT de acceso corto (Jwt:ExpirationMinutes, 15 minutos) y la cuenta: perfil de jugador con su plantilla, o perfil de técnico con sus plantillas. La sesión se renueva con POST /api/auth/refresh gracias a una cookie HttpOnly, SameSite=Strict y limitada a /api/auth que nunca sale en el cuerpo. rememberMe (por defecto true): la cookie dura Jwt:RefreshDays sin usarla; con false se borra al cerrar el navegador y la sesión acaba tras Jwt:SessionHours sin usarse. Ninguna sesión pasa de Jwt:RefreshMaxDays.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapPost("/refresh", async Task<Results<Ok<AuthResponse>, NoContent>> (HttpContext http, IAuthRepository auth, CancellationToken ct) =>
            {
                try
                {
                    return TypedResults.Ok(RefreshCookie.Issue(http, await auth.RefreshAsync(RefreshCookie.Read(http), ct)));
                }
                catch (InvalidCredentialsException)
                {
                    // Sin sesión que renovar no es un error de la web: 204, como /me, y la cookie fuera.
                    RefreshCookie.Clear(http);
                    return TypedResults.NoContent();
                }
            })
            .AllowAnonymous()
            .WithName("RefreshSession")
            .WithSummary("Renovar la sesión")
            .WithDescription("Sin cuerpo ni token: con la cookie de la sesión (la envía el navegador con credentials: 'include'). Devuelve un JWT de acceso nuevo y la cuenta al día, y cambia la cookie por otra (rotación). La anterior se acepta Jwt:RefreshGraceSeconds más, por si dos pestañas renuevan a la vez; usarla después cierra la sesión entera (alguien la ha copiado). 204 sin contenido (nunca 401) si no hay sesión que renovar: sin cookie, caducada, cerrada o de antes de cambiar la contraseña; hay que volver a entrar. El administrador no renueva.");

        group.MapPost("/logout", async (HttpContext http, IAuthRepository auth, IPresenceRepository presence, CancellationToken ct) =>
            {
                await auth.LogoutAsync(RefreshCookie.Read(http), ct);
                await presence.EndAsync(ct);
                RefreshCookie.Clear(http);
                return Results.NoContent();
            })
            .AllowAnonymous()
            .WithName("Logout")
            .WithSummary("Cerrar la sesión")
            .WithDescription("Cierra en el servidor la sesión de la cookie (o la del token de acceso si no llega la cookie) y la borra: aunque alguien la hubiera copiado, deja de valer. Funciona también con el token de acceso caducado. Siempre 204.")
            .Produces(StatusCodes.Status204NoContent);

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

        group.MapPut("/password", async (ChangePasswordCommand command, HttpContext http, IAuthRepository auth, IPresenceRepository presence, CancellationToken ct) =>
            {
                var session = await auth.ChangePasswordAsync(command, ct);
                // El token de antes ya no vale: su sesión sale de la lista de gente en sesión y la nueva entra con su latido.
                await presence.EndAsync(ct);
                return RefreshCookie.Issue(http, session);
            })
            .RequireAuthorization()
            .WithName("ChangePassword")
            .WithSummary("Cambiar la contraseña")
            .WithDescription("Cualquier cuenta (club, cuerpo técnico o jugador), con su contraseña actual. La nueva: al menos 10 caracteres con mayúscula, minúscula, número y símbolo, 5 caracteres distintos, sin el email, sin palabras o series fáciles de adivinar y distinta de la actual. Como mucho un cambio cada 24 horas (409 si no). Cinco intentos fallidos bloquean la cuenta 15 minutos. Cierra todas las sesiones de la cuenta (también las que se renovaban solas en otros dispositivos) y abre una nueva para esta, con su token y su cookie, que se mantiene o no como la de antes.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/password/forgot", async (RequestPasswordResetCommand command, IAuthRepository auth, CancellationToken ct) =>
            {
                await auth.RequestPasswordResetAsync(command, ct);
                return Results.Accepted();
            })
            .AllowAnonymous()
            .RequireRateLimiting(PasswordResetRateLimits.Forgot)
            .WithName("RequestPasswordReset")
            .WithSummary("Pedir el enlace para poner una contraseña nueva")
            .WithDescription("Sin sesión. Si el email es de una cuenta de club, cuerpo técnico o jugador, le llega un correo con un enlace para poner una contraseña nueva, que vale 1 hora y una sola vez (el del administrador no: su contraseña es la de la configuración). Responde siempre 202, exista o no la cuenta: el correo sale por detrás, sin esperar al servidor de correo. A una misma cuenta le llega como mucho un enlace cada 2 minutos y 5 al día (lo demás no se manda, con la misma respuesta); desde una misma dirección IP se pueden pedir 5 cada 15 minutos (429 y Retry-After después). 503 si el envío de correo no está configurado.")
            .Produces(StatusCodes.Status202Accepted)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        group.MapPost("/password/reset/check", (VerifyPasswordResetQuery query, IAuthRepository auth, CancellationToken ct) =>
                auth.VerifyPasswordResetAsync(query, ct))
            .AllowAnonymous()
            .RequireRateLimiting(PasswordResetRateLimits.Reset)
            .WithName("CheckPasswordReset")
            .WithSummary("Comprobar el enlace de la contraseña nueva")
            .WithDescription("Sin sesión. token: lo que va detrás de # en el enlace del correo, en el cuerpo (nunca en la dirección, que acaba en los registros). Si el enlace aún vale, devuelve el email de su cuenta sin gastarlo. 409 si ha caducado, ya se ha usado (o la contraseña ha cambiado después de pedirlo) o no es un enlace de la app. 20 intentos cada 15 minutos por dirección IP, contando también los de poner la contraseña.")
            .Produces<PasswordResetLinkDto>()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        // La cookie de este navegador no se toca: puede ser de otra cuenta. Si era de esta, su sesión ya está cerrada y la
        // próxima renovación la borra.
        group.MapPost("/password/reset", async (ResetPasswordCommand command, IAuthRepository auth, CancellationToken ct) =>
            {
                await auth.ResetPasswordAsync(command, ct);
                return Results.NoContent();
            })
            .AllowAnonymous()
            .RequireRateLimiting(PasswordResetRateLimits.Reset)
            .WithName("ResetPassword")
            .WithSummary("Poner la contraseña nueva con el enlace del correo")
            .WithDescription("Sin sesión, con el token del enlace. La contraseña nueva, escrita dos veces, con las mismas reglas que al darse de alta: al menos 10 caracteres con mayúscula, minúscula, número y símbolo, 5 caracteres distintos, sin el email y sin palabras o series fáciles de adivinar. Gasta el enlace, desbloquea la cuenta si estaba bloqueada y cierra todas sus sesiones, también las que se renovaban solas en otros dispositivos; no abre ninguna: se entra después con la contraseña nueva. Cuenta como cambio de contraseña (el siguiente desde la cuenta, a las 24 horas). Al correo llega el aviso del cambio. 409 si el enlace ya no vale; 20 intentos cada 15 minutos por dirección IP.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapPost("/verification", (IAuthRepository auth, CancellationToken ct) => auth.ResendVerificationAsync(ct))
            .RequireAuthorization()
            .WithName("ResendVerification")
            .WithSummary("Pedir otra vez el correo para verificar la cuenta")
            .WithDescription("Club, cuerpo técnico o jugador con la cuenta aún sin verificar: le llega al correo de su cuenta un enlace para verificarla, que vale 7 días (el mismo que llega al darse de alta). Devuelve el correo al que se ha mandado. Como mucho uno cada 2 minutos y 5 al día por cuenta (409 si no); 409 también si ya está verificada; 503 si el envío de correo no está configurado.")
            .Produces<VerificationEmailDto>()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        group.MapPost("/verify", (VerifyAccountCommand command, IAuthRepository auth, CancellationToken ct) => auth.VerifyAccountAsync(command, ct))
            .AllowAnonymous()
            .RequireRateLimiting(PasswordResetRateLimits.Reset)
            .WithName("VerifyAccount")
            .WithSummary("Verificar la cuenta con el enlace del correo")
            .WithDescription("Sin sesión (el enlace se abre desde el programa de correo). token: lo que va detrás de # en el enlace, en el cuerpo (nunca en la dirección, que acaba en los registros). La cuenta queda verificada desde ahora y su nombre sale con la insignia de verificado en el buscador, en Equipos y en las fichas; si ya lo estaba, conserva su fecha. Devuelve el tipo de cuenta, su nombre y desde cuándo está verificada. 409 si el enlace ha caducado (7 días), la contraseña ha cambiado después de mandarlo o no es un enlace de la app. 20 intentos cada 15 minutos por dirección IP.")
            .Produces<AccountVerifiedDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        return app;
    }
}

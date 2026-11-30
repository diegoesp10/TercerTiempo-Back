using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Common;
using TercerTiempo.Domain.Common.Errors;

namespace TercerTiempo.Application.Auth.Sessions;

// Renovar la sesión sin volver a entrar: con el token de la cookie, un token de acceso nuevo (y la cuenta al día). El de
// la cookie se cambia en cada renovación. Si ya no vale, auth.session_expired (la ruta responde 204) y hay que volver a entrar.
public sealed record RefreshSessionCommand(string? RefreshToken) : ICommand<AuthResponse>;

internal sealed class RefreshSessionHandler(
    IAuthSessions sessions,
    IIdentityService identity,
    AccountStores stores,
    ITokenService tokens) : ICommandHandler<RefreshSessionCommand, AuthResponse>
{
    public async Task<AuthResponse> Handle(RefreshSessionCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.RefreshToken))
            throw new InvalidCredentialsException(ErrorCode.AuthSessionExpired);

        var renewed = await sessions.RenewAsync(command.RefreshToken, cancellationToken)
            ?? throw new InvalidCredentialsException(ErrorCode.AuthSessionExpired);

        (AccountType Type, Guid ProfileId) who;
        try
        {
            who = await AccountResolver.IdentifyAsync(renewed.UserId, stores.Players, stores.Coaches, stores.Clubs, cancellationToken);
        }
        catch (NotFoundException)
        {
            // La cuenta ya no tiene perfil: la sesión no lleva a ningún sitio.
            await sessions.CloseAsync(null, renewed.SessionId, cancellationToken);
            throw new InvalidCredentialsException(ErrorCode.AuthSessionExpired);
        }

        var stamp = await identity.GetSessionStampAsync(renewed.UserId, cancellationToken);
        var token = tokens.CreateToken(renewed.UserId, renewed.Email, who.Type, who.ProfileId, stamp, renewed.SessionId);
        var account = await AccountResolver.ForUserAsync(renewed.UserId, stores, cancellationToken);
        return new AuthResponse(token.AccessToken, token.ExpiresAt, account, renewed.Refresh);
    }
}

// «Salir»: la sesión se cierra en el servidor (la cookie deja de valer aunque alguien la hubiera copiado). Sin cookie, la
// del token de acceso con el que se pide, si llega.
public sealed record LogoutCommand(string? RefreshToken) : ICommand<bool>;

internal sealed class LogoutHandler(IAuthSessions sessions, ICurrentUser currentUser) : ICommandHandler<LogoutCommand, bool>
{
    public async Task<bool> Handle(LogoutCommand command, CancellationToken cancellationToken)
    {
        var sessionId = !currentUser.IsAdmin && Guid.TryParse(currentUser.SessionId, out var id) ? id : (Guid?)null;
        if (string.IsNullOrWhiteSpace(command.RefreshToken) && sessionId is null) return false;
        await sessions.CloseAsync(command.RefreshToken, sessionId, cancellationToken);
        return true;
    }
}

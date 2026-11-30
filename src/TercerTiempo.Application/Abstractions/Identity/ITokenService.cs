namespace TercerTiempo.Application.Abstractions.Identity;

public sealed record AuthToken(string AccessToken, DateTimeOffset ExpiresAt);

public interface ITokenService
{
    // sessionId: la sesión renovable a la que pertenece el token (claim sid); sigue igual en todas sus renovaciones.
    AuthToken CreateToken(Guid userId, string email, AccountType accountType, Guid profileId, string sessionStamp, Guid? sessionId = null);

    AuthToken CreateAdminToken(Guid userId, string userName, string sessionStamp);
}

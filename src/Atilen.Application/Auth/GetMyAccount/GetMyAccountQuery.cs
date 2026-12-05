using Atilen.Application.Abstractions.Identity;
using Atilen.Application.Abstractions.Messaging;
using Atilen.Application.Common;
using Atilen.Domain.Common.Errors;

namespace Atilen.Application.Auth.GetMyAccount;

// Es también la comprobación de la sesión guardada en el navegador: sin una sesión de cuenta que valga (sin token, con
// uno caducado o de antes de cambiar la contraseña, o el del administrador) no hay cuenta, y no es un error.
public sealed record GetMyAccountQuery : IQuery<AccountDto?>;

internal sealed class GetMyAccountHandler(ICurrentUser currentUser, AccountStores stores) : IQueryHandler<GetMyAccountQuery, AccountDto?>
{
    public async Task<AccountDto?> Handle(GetMyAccountQuery query, CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || currentUser.IsAdmin || currentUser.UserId is not { } userId)
            return null;

        try
        {
            return await AccountResolver.ForUserAsync(userId, stores, cancellationToken);
        }
        catch (NotFoundException ex) when (ex.Code == ErrorCode.AccountNotFound)
        {
            // El token es válido pero su usuario ya no existe (base de datos recreada, cuenta borrada): tampoco hay sesión,
            // y el cliente descarta la que tenía guardada.
            return null;
        }
    }
}

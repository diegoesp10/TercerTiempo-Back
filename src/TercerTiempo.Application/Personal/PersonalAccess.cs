using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Licensing;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Follows;

namespace TercerTiempo.Application.Personal;

// Las herramientas propias (seguimiento, biblioteca y planificación) son de la cuenta de jugador o de entrenador que las
// usa, con la licencia de su club o con la individual. Nunca abren nada de un club: todo se busca por su dueño y lo de
// otra cuenta no existe para quien pregunta.
internal static class PersonalAccess
{
    // Quién sigue: la cuenta de jugador o la de entrenador; un club o el administrador, nadie.
    public static FollowOwner? OwnerOf(ICurrentUser user) => user switch
    {
        { PlayerId: { } playerId } => FollowOwner.ForPlayer(playerId),
        { CoachId: { } coachId } => FollowOwner.ForCoach(coachId),
        _ => null,
    };

    public static async Task<FollowOwner> FollowerAsync(ICurrentUser user, ILicenseGate gate, CancellationToken cancellationToken)
    {
        if (!user.IsAuthenticated) throw new UnauthenticatedException();
        var owner = OwnerOf(user) ?? throw new ForbiddenException(ErrorCode.FollowAccountOnly);
        await gate.EnsureAccountLicenseAsync(user, cancellationToken);
        return owner;
    }

    public static async Task<Guid> CoachAsync(ICurrentUser user, ILicenseGate gate, CancellationToken cancellationToken)
    {
        if (!user.IsAuthenticated) throw new UnauthenticatedException();
        if (user.CoachId is not { } coachId) throw new ForbiddenException(ErrorCode.PersonalToolsCoachOnly);
        await gate.EnsureAccountLicenseAsync(user, cancellationToken);
        return coachId;
    }
}

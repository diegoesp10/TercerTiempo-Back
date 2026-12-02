using System.Reflection;
using TercerTiempo.Domain.Passes;

namespace TercerTiempo.Application.Tests;

// Hasta el 02-12-2026 un pase gratis se podía revocar ya canjeado, y los que se revocaron así siguen en la base. La app ya
// no deja hacerlo (MatchPass.Revoke), así que los tests que comprueban que no abren nada los dejan en ese estado a mano.
internal static class LegacyPasses
{
    private static readonly PropertyInfo RevokedAt = typeof(MatchPass).GetProperty(nameof(MatchPass.RevokedAt))!;

    public static MatchPass RevokedAfterRedeeming(this MatchPass pass, DateTimeOffset at)
    {
        if (!pass.IsRedeemed) throw new InvalidOperationException("Solo para pases ya canjeados: los demás se revocan con Revoke.");
        RevokedAt.SetValue(pass, at);
        return pass;
    }
}

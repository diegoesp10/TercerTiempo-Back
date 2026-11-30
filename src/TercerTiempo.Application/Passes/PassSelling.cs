using TercerTiempo.Application.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Passes;

namespace TercerTiempo.Application.Passes;

// Solo cobra pases el club que puede recibir su parte: sin la cuenta de cobro activa, la pasarela no tendría adónde
// mandársela, así que mientras tanto sus pases solo pueden ser gratis (poner precio, generar, aprobar y canjear).
internal static class PassSelling
{
    public static async Task<bool> CanChargeAsync(Guid clubId, IClubPayoutAccountStore accounts, CancellationToken cancellationToken) =>
        await accounts.GetByClubAsync(clubId, cancellationToken) is { CanReceivePayouts: true };

    public static async Task EnsurePricesAllowedAsync(Guid clubId, IEnumerable<int?> prices, IClubPayoutAccountStore accounts, CancellationToken cancellationToken)
    {
        if (!prices.Any(p => p > 0)) return;

        var account = await accounts.GetByClubAsync(clubId, cancellationToken);
        if (account is { CanReceivePayouts: true }) return;

        throw new ConflictException(account switch
        {
            null => ErrorCode.PassPriceNeedsPayoutAccount,
            { Status: PayoutAccountStatus.Restricted } => ErrorCode.PassPricePayoutAccountRestricted,
            _ => ErrorCode.PassPricePayoutAccountPending,
        });
    }
}

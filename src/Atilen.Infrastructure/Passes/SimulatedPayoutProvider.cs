using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Atilen.Application.Passes;
using Atilen.Domain.Passes;

namespace Atilen.Infrastructure.Passes;

// Pasarela de cobros simulada: hace de Stripe Connect sin mover dinero, igual que el pago simulado de los pases. El alta de
// la cuenta de cobro sale bien al momento (con una cuenta bancaria de prueba que acaba en 0000) y cada cobro «llega» al
// banco a los Passes:SimulatedPayoutMinutes minutos. Stripe ocupará su sitio sin tocar el resto. Con Passes:SimulatedPayments
// apagado (Production) no abre cuentas (lo corta StartPayoutOnboardingHandler) y rechaza cualquier cobro: el importe vuelve
// al saldo y no se da por pagado nada que no ha salido.
internal sealed class SimulatedPayoutProvider(
    IOptions<PassOptions> options,
    TimeProvider clock,
    ILogger<SimulatedPayoutProvider> logger) : IClubPayoutProvider
{
    public const string ProviderName = "fake";
    private const string TestBankLast4 = "0000";

    public string Name => ProviderName;

    public bool Simulated => true;

    public Task<PayoutOnboardingLink> StartOnboardingAsync(Guid clubId, string? accountId, string returnPath, CancellationToken cancellationToken) =>
        Task.FromResult(new PayoutOnboardingLink(accountId ?? $"acct_sim_{clubId:N}", returnPath));

    public Task<PayoutAccountState> GetAccountAsync(string accountId, CancellationToken cancellationToken) =>
        Task.FromResult(new PayoutAccountState(PayoutAccountStatus.Active, TestBankLast4));

    public Task<PayoutSendResult> SendAsync(PayoutOrder order, CancellationToken cancellationToken)
    {
        if (!options.Value.SimulatedPayments)
            return Task.FromResult(PayoutSendResult.Rejected("la pasarela de cobros simulada está desactivada en este entorno"));

        var reference = $"po_sim_{order.PayoutId:N}";
        logger.LogInformation("Cobro simulado de {Amount} {Currency} a la cuenta {Account} («{Description}»): {Reference}",
            order.AmountCents / 100m, order.Currency, order.AccountId, order.Description, reference);
        var arrival = clock.GetUtcNow().AddMinutes(Math.Max(0, options.Value.SimulatedPayoutMinutes));
        return Task.FromResult(PayoutSendResult.Sent(reference, arrival));
    }

    public Task<PayoutState> GetPayoutAsync(string accountId, string reference, DateTimeOffset? expectedArrivalAt, CancellationToken cancellationToken)
    {
        var arrived = expectedArrivalAt is null || expectedArrivalAt <= clock.GetUtcNow();
        return Task.FromResult(new PayoutState(arrived ? PayoutProgress.Paid : PayoutProgress.InTransit, null));
    }
}

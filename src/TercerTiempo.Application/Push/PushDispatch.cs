using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Abstractions.Push;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Push;

namespace TercerTiempo.Application.Push;

// Manda como notificación push cada aviso nuevo de la campanita a los dispositivos de su destinatario. Cada aviso sale una
// sola vez aunque haya varios procesos: el primero que lo marca se queda con él. Lo que ya se ha visto o resuelto en la
// app, lo silenciado por la cuenta y lo demasiado viejo no sale.
internal sealed class DispatchPushesHandler(
    IPushQueue queue,
    IPushDeviceStore devices,
    IPushSettingsStore settings,
    IPushSender sender,
    IUnitOfWork unitOfWork,
    IOptions<PushOptions> options,
    TimeProvider clock,
    ILogger<DispatchPushesHandler> logger) : ICommandHandler<DispatchPushesCommand, PushDispatchResult>
{
    private const int Batch = 50;

    public async Task<PushDispatchResult> Handle(DispatchPushesCommand command, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        // Sin claves no sale nada: lo pendiente se da por despachado para que no salga de golpe al configurarlas. Con un
        // minuto de margen entra también lo de este mismo instante y lo de otro proceso con el reloj algo adelantado.
        if (!sender.IsConfigured)
            return new PushDispatchResult(0, 0, 0, await queue.SkipStaleAsync(now.AddMinutes(1), now, cancellationToken));

        var since = now.AddHours(-Math.Max(1, options.Value.MaxAgeHours));
        var skipped = await queue.SkipStaleAsync(since, now, cancellationToken);
        var pending = await queue.GetPendingAsync(since, Batch, cancellationToken);

        int handled = 0, delivered = 0, removed = 0;
        foreach (var alert in pending)
        {
            if (!await queue.ClaimAsync(alert.Id, clock.GetUtcNow(), cancellationToken)) continue;
            handled++;

            var targets = await devices.GetForRecipientAsync(alert.ClubId, alert.PlayerId, alert.CoachId, cancellationToken);
            if (targets.Count == 0) continue;
            var mine = await settings.GetByUserAsync(targets[0].UserId, cancellationToken);
            if (mine is not null && !mine.Wants(alert.Kind)) continue;

            var message = PushContent.For(alert);
            foreach (var device in targets)
            {
                var outcome = await PushAccess.SendAsync(sender, device, message, clock, logger, cancellationToken);
                if (outcome == PushDelivery.Delivered) delivered++;
                if (PushAccess.Apply(device, outcome, devices, clock.GetUtcNow())) removed++;
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return new PushDispatchResult(handled, delivered, removed, skipped, pending.Count == Batch);
    }
}

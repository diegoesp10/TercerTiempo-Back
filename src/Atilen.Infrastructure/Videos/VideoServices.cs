using System.Security.Cryptography;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Atilen.Application.Abstractions.Videos;
using Atilen.Application.Passes;

namespace Atilen.Infrastructure.Videos;

// Pago simulado de los pases: da por cobrado cualquier importe sin mover dinero. Con Passes:SimulatedPayments apagado
// (Production hasta conectar Stripe) lo rechaza todo, por si quedara algún club con la cuenta de cobro activa de antes.
internal sealed class FakePaymentGateway(IOptions<PassOptions> options, ILogger<FakePaymentGateway> logger) : IPaymentGateway
{
    public string ProviderName => "fake";

    public Task<PaymentResult> ChargeAsync(PaymentRequest request, CancellationToken cancellationToken)
    {
        if (!options.Value.SimulatedPayments)
            return Task.FromResult(new PaymentResult(false, string.Empty, "la venta de pases todavía no está disponible"));

        var reference = $"fake_{Guid.CreateVersion7():N}";
        logger.LogInformation("Pago simulado de {Amount} {Currency} por «{Description}» (usuario {User}): {Reference}",
            request.AmountCents / 100m, request.Currency, request.Description, request.PayerUserId, reference);

        return Task.FromResult(new PaymentResult(true, reference, null));
    }
}

// Caducidad deslizante: cada petición por rangos del reproductor renueva el ticket, así no se corta a mitad de un
// partido; el tope absoluto evita que un ticket filtrado sirva para siempre.
internal sealed class MemoryVideoTickets(IMemoryCache cache, IOptions<VideoOptions> options, TimeProvider clock) : IVideoTickets
{
    public (string Ticket, DateTimeOffset ExpiresAt) Issue(Guid videoId, Guid userId, bool download = false)
    {
        var ticket = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
        var settings = options.Value;
        var now = clock.GetUtcNow();
        // El de descarga solo tiene que servir para empezarla (y reanudarla poco después): un enlace de descarga que
        // circule caduca enseguida.
        var expiresAt = download
            ? now.AddMinutes(Math.Max(1, settings.DownloadTicketMinutes))
            : now.AddHours(Math.Max(1, settings.TicketMaxHours));

        cache.Set(Key(ticket), new VideoPlaybackGrant(videoId, download, userId, now), new MemoryCacheEntryOptions
        {
            SlidingExpiration = TimeSpan.FromMinutes(settings.TicketMinutes),
            AbsoluteExpiration = expiresAt,
        });
        return (ticket, expiresAt);
    }

    public VideoPlaybackGrant? Resolve(string ticket) =>
        ticket.Length is > 16 and < 100 && cache.TryGetValue(Key(ticket), out VideoPlaybackGrant? grant) ? grant : null;

    private static string Key(string ticket) => $"video-ticket:{ticket}";
}

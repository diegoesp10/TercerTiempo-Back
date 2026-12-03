namespace TercerTiempo.Application.Auth;

// Lo más que se manda a una misma cuenta, lo pida quien lo pida: un enlace cada 2 minutos y 5 al día. Lo que pasa de ahí
// no se manda y la respuesta es la misma (no dice si la cuenta existe); así nadie llena el buzón de otro ni quema la
// reputación del remitente. Lo que puede pedir cada dirección IP lo limita aparte la API. Vive en memoria: tras un
// reinicio empieza de cero.
internal sealed class PasswordResetLimiter(TimeProvider clock) : AccountEmailLimiter(clock);

// Lo mismo para el correo que verifica la cuenta, con su propia cuenta de envíos: pedir uno no gasta los del otro.
internal sealed class VerificationLinkLimiter(TimeProvider clock) : AccountEmailLimiter(clock);

internal abstract class AccountEmailLimiter(TimeProvider clock)
{
    public static readonly TimeSpan MinInterval = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan Window = TimeSpan.FromDays(1);
    public const int MaxPerWindow = 5;

    private const int CleanupEvery = 200;

    private readonly Lock _lock = new();
    private readonly Dictionary<Guid, List<DateTimeOffset>> _sent = [];
    private int _calls;

    public bool TryAcquire(Guid userId)
    {
        var now = clock.GetUtcNow();
        lock (_lock)
        {
            if (++_calls % CleanupEvery == 0) Cleanup(now);

            if (!_sent.TryGetValue(userId, out var times)) _sent[userId] = times = [];
            times.RemoveAll(at => now - at >= Window);
            if (times.Count >= MaxPerWindow || (times.Count > 0 && now - times[^1] < MinInterval)) return false;

            times.Add(now);
            return true;
        }
    }

    private void Cleanup(DateTimeOffset now)
    {
        foreach (var userId in _sent.Where(e => e.Value.All(at => now - at >= Window)).Select(e => e.Key).ToList())
            _sent.Remove(userId);
    }
}

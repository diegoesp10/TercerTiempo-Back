using TercerTiempo.Application.Abstractions.Identity;

namespace TercerTiempo.Application.Tests;

// Sesiones en memoria para los handlers de entrada, alta y cambio de contraseña: lo que abren, renuevan y cierran.
internal sealed class TestAuthSessions : IAuthSessions
{
    private readonly Dictionary<Guid, (Guid UserId, string Token, bool Persistent, bool Open)> sessions = [];

    public List<Guid> ClosedAll { get; } = [];

    public IReadOnlyDictionary<Guid, (Guid UserId, string Token, bool Persistent, bool Open)> All => sessions;

    public Task<OpenedSession> OpenAsync(Guid userId, bool persistent, CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid();
        var token = $"refresh-{id:N}";
        sessions[id] = (userId, token, persistent, true);
        return Task.FromResult(new OpenedSession(id, new RefreshCredential(token, DateTimeOffset.UtcNow.AddDays(30), persistent)));
    }

    public Task<RenewedSession?> RenewAsync(string refreshToken, CancellationToken cancellationToken)
    {
        var match = sessions.FirstOrDefault(s => s.Value.Token == refreshToken && s.Value.Open);
        if (match.Key == Guid.Empty) return Task.FromResult<RenewedSession?>(null);
        var next = $"refresh-{Guid.NewGuid():N}";
        sessions[match.Key] = match.Value with { Token = next };
        return Task.FromResult<RenewedSession?>(new RenewedSession(match.Value.UserId, "user@example.com", match.Key,
            new RefreshCredential(next, DateTimeOffset.UtcNow.AddDays(30), match.Value.Persistent)));
    }

    public Task<bool?> IsPersistentAsync(Guid sessionId, CancellationToken cancellationToken) =>
        Task.FromResult(sessions.TryGetValue(sessionId, out var s) ? s.Persistent : (bool?)null);

    public Task CloseAsync(string? refreshToken, Guid? sessionId, CancellationToken cancellationToken)
    {
        foreach (var (id, s) in sessions.ToList())
            if (s.Token == refreshToken || id == sessionId) sessions[id] = s with { Open = false };
        return Task.CompletedTask;
    }

    public List<SessionsClosedBy> ClosedAllReasons { get; } = [];

    public Task CloseAllAsync(Guid userId, SessionsClosedBy reason, CancellationToken cancellationToken)
    {
        ClosedAll.Add(userId);
        ClosedAllReasons.Add(reason);
        foreach (var (id, s) in sessions.ToList())
            if (s.UserId == userId) sessions[id] = s with { Open = false };
        return Task.CompletedTask;
    }
}

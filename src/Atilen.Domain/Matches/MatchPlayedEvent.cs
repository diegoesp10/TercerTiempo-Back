using Atilen.Domain.Common;

namespace Atilen.Domain.Matches;

public sealed record MatchPlayedEvent(Guid MatchId, DateTimeOffset OccurredAt) : IDomainEvent;

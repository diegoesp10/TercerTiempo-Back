using Atilen.Domain.Common;

namespace Atilen.Domain.Players;

public sealed record PlayerRegisteredEvent(Guid PlayerId, DateTimeOffset OccurredAt) : IDomainEvent;

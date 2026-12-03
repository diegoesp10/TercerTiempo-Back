namespace Atilen.Domain.Common;

public interface IDomainEvent
{
    DateTimeOffset OccurredAt { get; }
}

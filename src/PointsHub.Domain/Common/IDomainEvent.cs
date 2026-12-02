namespace PointsHub.Domain.Common;

public interface IDomainEvent
{
    DateTimeOffset OccurredAt { get; }
}

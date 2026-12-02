using System.Collections.Concurrent;
using PointsHub.Application.Abstractions;
using PointsHub.Domain.Common;
using PointsHub.Domain.Members;
using PointsHub.Domain.Purchases;

namespace PointsHub.IntegrationTests.Infrastructure;

/// <summary>Stands in for the future event subscribers and remembers what was dispatched.</summary>
public sealed class RecordingEventHandler :
    IDomainEventHandler<PointsEarned>,
    IDomainEventHandler<PointsExpiring>,
    IDomainEventHandler<TierChanged>
{
    private readonly ConcurrentQueue<IDomainEvent> _events = new();

    public IReadOnlyList<T> Received<T>()
        where T : IDomainEvent =>
        _events.OfType<T>().ToList();

    public Task HandleAsync(PointsEarned domainEvent, CancellationToken cancellationToken) => Record(domainEvent);

    public Task HandleAsync(PointsExpiring domainEvent, CancellationToken cancellationToken) => Record(domainEvent);

    public Task HandleAsync(TierChanged domainEvent, CancellationToken cancellationToken) => Record(domainEvent);

    private Task Record(IDomainEvent domainEvent)
    {
        _events.Enqueue(domainEvent);
        return Task.CompletedTask;
    }
}

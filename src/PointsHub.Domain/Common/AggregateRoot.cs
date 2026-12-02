namespace PointsHub.Domain.Common;

public abstract class AggregateRoot : Entity
{
    private readonly List<Func<IDomainEvent>> _pendingEvents = [];

    /// <summary>Optimistic concurrency token. The persistence layer increments it on every update.</summary>
    public int Version { get; private set; }

    public bool HasDomainEvents => _pendingEvents.Count > 0;

    /// <summary>
    /// Builds and removes the raised events. Events are built at this point, after the aggregate has
    /// been saved, so that a new aggregate reports the id the database gave it.
    /// </summary>
    public IReadOnlyList<IDomainEvent> DequeueDomainEvents()
    {
        var events = _pendingEvents.Select(create => create()).ToList();
        _pendingEvents.Clear();
        return events;
    }

    public void ClearDomainEvents() => _pendingEvents.Clear();

    /// <summary>Raises an event. Copy any value that may still change into a local before raising.</summary>
    protected void Raise(Func<IDomainEvent> createEvent) => _pendingEvents.Add(createEvent);
}

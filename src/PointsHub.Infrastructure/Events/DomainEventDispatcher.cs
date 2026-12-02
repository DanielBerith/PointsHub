using System.Reflection;
using PointsHub.Application.Abstractions;
using PointsHub.Domain.Common;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace PointsHub.Infrastructure.Events;

/// <summary>Sends each saved domain event to every registered <see cref="IDomainEventHandler{TEvent}"/>.</summary>
public sealed partial class DomainEventDispatcher(IServiceProvider services, ILogger<DomainEventDispatcher> logger)
    : IDomainEventDispatcher
{
    private static readonly MethodInfo DispatchOneMethod = typeof(DomainEventDispatcher)
        .GetMethod(nameof(DispatchOneAsync), BindingFlags.NonPublic | BindingFlags.Instance)!;

    public async Task DispatchAsync(IReadOnlyCollection<IDomainEvent> domainEvents, CancellationToken cancellationToken)
    {
        foreach (var domainEvent in domainEvents)
        {
            LogDispatching(domainEvent.GetType().Name);
            var dispatch = (Task)DispatchOneMethod
                .MakeGenericMethod(domainEvent.GetType())
                .Invoke(this, [domainEvent, cancellationToken])!;
            await dispatch;
        }
    }

    private async Task DispatchOneAsync<TEvent>(TEvent domainEvent, CancellationToken cancellationToken)
        where TEvent : IDomainEvent
    {
        foreach (var handler in services.GetServices<IDomainEventHandler<TEvent>>())
        {
            await handler.HandleAsync(domainEvent, cancellationToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Dispatching domain event {EventName}")]
    private partial void LogDispatching(string eventName);
}

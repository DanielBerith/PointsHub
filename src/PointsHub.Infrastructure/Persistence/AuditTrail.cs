using System.Text.Json;
using System.Text.Json.Serialization;
using PointsHub.Domain.Auditing;
using PointsHub.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace PointsHub.Infrastructure.Persistence;

/// <summary>Turns tracked entity changes into audit entries.</summary>
internal static class AuditTrail
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>The version changes on every update and is not worth recording.</summary>
    private static readonly HashSet<string> IgnoredProperties = [nameof(AggregateRoot.Version)];

    public static List<PendingAuditEntry> Capture(ChangeTracker changeTracker, string actor, DateTimeOffset occurredAt)
    {
        var pending = new List<PendingAuditEntry>();
        // Owned items, such as the lines of a purchase, are recorded as entries of their own.
        foreach (var entry in changeTracker.Entries().Where(e => e.Entity is Entity || e.Metadata.IsOwned()))
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    // Keys and foreign keys are only final after the insert, so changes are read later.
                    pending.Add(new PendingAuditEntry(entry, AuditAction.Created, null, null, actor, occurredAt));
                    break;
                case EntityState.Modified:
                    var changes = CollectChanges(entry, AuditAction.Updated);
                    if (changes.Count > 0)
                    {
                        pending.Add(new PendingAuditEntry(entry, AuditAction.Updated, KeyOf(entry), changes, actor, occurredAt));
                    }

                    break;
                case EntityState.Deleted:
                    pending.Add(new PendingAuditEntry(entry, AuditAction.Deleted, KeyOf(entry), CollectChanges(entry, AuditAction.Deleted), actor, occurredAt));
                    break;
            }
        }

        return pending;
    }

    internal static Dictionary<string, object?> CollectChanges(EntityEntry entry, AuditAction action)
    {
        var changes = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (name, property) in Properties(entry))
        {
            if (IgnoredProperties.Contains(name) || property.Metadata.IsPrimaryKey())
            {
                continue;
            }

            switch (action)
            {
                case AuditAction.Created:
                    changes[name] = property.CurrentValue;
                    break;
                case AuditAction.Deleted:
                    changes[name] = property.OriginalValue;
                    break;
                case AuditAction.Updated when property.IsModified && !Equals(property.OriginalValue, property.CurrentValue):
                    changes[name] = new ValueChange(property.OriginalValue, property.CurrentValue);
                    break;
            }
        }

        return changes;
    }

    internal static string Summarize(string entityType, AuditAction action, IReadOnlyDictionary<string, object?> changes)
    {
        if (action != AuditAction.Updated)
        {
            return $"{entityType} {action.ToString().ToLowerInvariant()}";
        }

        if (changes.TryGetValue("Status", out var status) && status is ValueChange statusChange)
        {
            return $"Status changed from {statusChange.From} to {statusChange.To}";
        }

        if (changes.TryGetValue("IsActive", out var active) && active is ValueChange activeChange)
        {
            return activeChange.To is true ? $"{entityType} activated" : $"{entityType} deactivated";
        }

        return $"Changed {string.Join(", ", changes.Keys)}";
    }

    internal static string Serialize(IReadOnlyDictionary<string, object?> changes) => JsonSerializer.Serialize(changes, JsonOptions);

    internal static string KeyOf(EntityEntry entry) =>
        entry.Properties.First(p => p.Metadata.IsPrimaryKey()).CurrentValue?.ToString() ?? string.Empty;

    private static IEnumerable<(string Name, PropertyEntry Property)> Properties(EntityEntry entry)
    {
        foreach (var property in entry.Properties)
        {
            yield return (property.Metadata.Name, property);
        }

        foreach (var complex in entry.ComplexProperties)
        {
            foreach (var property in complex.Properties)
            {
                yield return ($"{complex.Metadata.Name}.{property.Metadata.Name}", property);
            }
        }
    }
}

internal sealed record ValueChange(object? From, object? To);

internal sealed class PendingAuditEntry(
    EntityEntry entry,
    AuditAction action,
    string? entityId,
    Dictionary<string, object?>? changes,
    string actor,
    DateTimeOffset occurredAt)
{
    public AuditEntry ToAuditEntry()
    {
        var entityType = entry.Metadata.ClrType.Name;
        var recorded = changes ?? AuditTrail.CollectChanges(entry, action);
        return new AuditEntry(
            entityType,
            entityId ?? AuditTrail.KeyOf(entry),
            action,
            AuditTrail.Summarize(entityType, action, recorded),
            AuditTrail.Serialize(recorded),
            actor,
            occurredAt);
    }
}

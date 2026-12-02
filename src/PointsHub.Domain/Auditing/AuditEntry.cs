namespace PointsHub.Domain.Auditing;

public enum AuditAction
{
    Created,
    Updated,
    Deleted,
}

/// <summary>One recorded change to an entity. Written by the persistence layer for every insert, update and delete.</summary>
public sealed class AuditEntry
{
    public const int EntityTypeMaxLength = 100;
    public const int ActorMaxLength = 100;
    public const int SummaryMaxLength = 500;

    private AuditEntry()
    {
    }

    public AuditEntry(
        string entityType,
        string entityId,
        AuditAction action,
        string summary,
        string changes,
        string actor,
        DateTimeOffset occurredAt)
    {
        EntityType = entityType;
        EntityId = entityId;
        Action = action;
        Summary = summary.Length > SummaryMaxLength ? summary[..SummaryMaxLength] : summary;
        Changes = changes;
        Actor = actor;
        OccurredAt = occurredAt;
    }

    public long Id { get; private set; }

    public string EntityType { get; private set; } = string.Empty;

    public string EntityId { get; private set; } = string.Empty;

    public AuditAction Action { get; private set; }

    public string Summary { get; private set; } = string.Empty;

    /// <summary>JSON object of the changed values.</summary>
    public string Changes { get; private set; } = "{}";

    public string Actor { get; private set; } = string.Empty;

    public DateTimeOffset OccurredAt { get; private set; }
}

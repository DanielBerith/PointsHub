using System.Text.Json;
using PointsHub.Application.Abstractions;
using PointsHub.Application.Common;
using PointsHub.Domain.Auditing;
using Microsoft.EntityFrameworkCore;

namespace PointsHub.Application.Audit;

public sealed record AuditEntryDto(
    long Id,
    string EntityType,
    string EntityId,
    AuditAction Action,
    string Summary,
    JsonElement Changes,
    string Actor,
    DateTimeOffset OccurredAt)
{
    public static AuditEntryDto From(AuditEntry entry)
    {
        using var changes = JsonDocument.Parse(entry.Changes);
        return new AuditEntryDto(
            entry.Id,
            entry.EntityType,
            entry.EntityId,
            entry.Action,
            entry.Summary,
            changes.RootElement.Clone(),
            entry.Actor,
            entry.OccurredAt);
    }
}

public sealed record AuditQuery(
    string? EntityType = null,
    string? EntityId = null,
    AuditAction? Action = null,
    string? Actor = null,
    DateOnly? From = null,
    DateOnly? To = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;

public sealed class AuditService(IAppDbContext db)
{
    public static ValidationResult Validate(AuditQuery query) => new ValidationBuilder()
        .Optional(query.EntityType, "entityType", AuditEntry.EntityTypeMaxLength)
        .Optional(query.EntityId, "entityId", 50)
        .Defined(query.Action, "action")
        .Optional(query.Actor, "actor", AuditEntry.ActorMaxLength)
        .DateRange(query.From, query.To, "to", "from")
        .Paging(query)
        .Build();

    public async Task<PagedResult<AuditEntryDto>> ListAsync(AuditQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var entries = db.AuditEntries.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.EntityType))
        {
            var entityType = SearchPattern.Exact(query.EntityType);
            entries = entries.Where(e => EF.Functions.Like(e.EntityType, entityType, SearchPattern.EscapeCharacter));
        }

        if (!string.IsNullOrWhiteSpace(query.EntityId))
        {
            var entityId = query.EntityId.Trim();
            entries = entries.Where(e => e.EntityId == entityId);
        }

        if (query.Action is { } action)
        {
            entries = entries.Where(e => e.Action == action);
        }

        if (!string.IsNullOrWhiteSpace(query.Actor))
        {
            var actor = SearchPattern.Exact(query.Actor);
            entries = entries.Where(e => EF.Functions.Like(e.Actor, actor, SearchPattern.EscapeCharacter));
        }

        if (query.From is { } from)
        {
            var start = from.StartOfDayUtc();
            entries = entries.Where(e => e.OccurredAt >= start);
        }

        if (query.To is { } to)
        {
            var end = to.AddDays(1).StartOfDayUtc();
            entries = entries.Where(e => e.OccurredAt < end);
        }

        return await entries
            .OrderByDescending(e => e.OccurredAt)
            .ThenByDescending(e => e.Id)
            .ToPagedResultAsync(query, AuditEntryDto.From, cancellationToken);
    }
}

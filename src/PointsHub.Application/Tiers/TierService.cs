using PointsHub.Application.Abstractions;
using PointsHub.Application.Common;
using PointsHub.Application.Points;
using PointsHub.Domain.Common;
using PointsHub.Domain.Members;
using PointsHub.Domain.Tiers;
using Microsoft.EntityFrameworkCore;

namespace PointsHub.Application.Tiers;

public sealed record TierDto(int Id, string Code, string Name, int MinPoints, bool IsBase, int MemberCount);

/// <summary>A tier after a change, with how many members the change moved between tiers.</summary>
public sealed record TierChangeDto(TierDto Tier, int MembersMoved);

public sealed record CreateTierRequest(string? Code, string? Name, int? MinPoints);

public sealed record UpdateTierRequest(string? Name, int? MinPoints);

public sealed record TierQuery(string? Search = null, int? Page = null, int? PageSize = null) : IPagedQuery;

/// <summary>
/// The tiers. A change to the set of tiers moves members at once: every membership that is not closed is put in
/// the tier its last 12 months of points now reach.
/// </summary>
public sealed class TierService(IAppDbContext db, TimeProvider timeProvider)
{
    public static ValidationResult Validate(CreateTierRequest request) => new ValidationBuilder()
        .Code(request.Code, "code", TierLevel.CodeMaxLength)
        .Required(request.Name, "name", TierLevel.NameMaxLength)
        .Required(request.MinPoints, "minPoints")
        .Range(request.MinPoints, "minPoints", 0, TierLevel.MaxThreshold)
        .Build();

    public static ValidationResult Validate(UpdateTierRequest request) => new ValidationBuilder()
        .Required(request.Name, "name", TierLevel.NameMaxLength)
        .Required(request.MinPoints, "minPoints")
        .Range(request.MinPoints, "minPoints", 0, TierLevel.MaxThreshold)
        .Build();

    public static ValidationResult Validate(TierQuery query) => new ValidationBuilder()
        .Optional(query.Search, "search", Codes.SearchMaxLength)
        .Paging(query)
        .Build();

    public async Task<PagedResult<TierDto>> ListAsync(TierQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var tiers = db.Tiers.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = SearchPattern.Contains(query.Search);
            tiers = tiers.Where(t =>
                EF.Functions.Like(t.Code, pattern, SearchPattern.EscapeCharacter)
                || EF.Functions.Like(t.Name, pattern, SearchPattern.EscapeCharacter));
        }

        var page = await tiers.OrderBy(t => t.MinPoints).ToPagedResultAsync(query, cancellationToken);
        var counts = await MemberCountsAsync(cancellationToken);
        return new PagedResult<TierDto>(page.Items.Select(t => ToDto(t, counts)).ToList(), page.Page, page.PageSize, page.TotalCount);
    }

    public async Task<TierDto> GetAsync(int id, CancellationToken cancellationToken)
    {
        var tier = await db.Tiers.AsNoTracking().FindRequiredAsync(id, TierLevel.EntityName, cancellationToken);
        return ToDto(tier, await MemberCountsAsync(cancellationToken));
    }

    public async Task<TierChangeDto> CreateAsync(CreateTierRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        return await db.RunExclusiveAsync(
            async () =>
            {
                var tier = new TierLevel(request.Code!, request.Name!, request.MinPoints!.Value);
                var tiers = await db.TiersAsync(cancellationToken);
                if (tiers.Any(t => t.Code == tier.Code))
                {
                    throw new ConflictException($"Tier code {tier.Code} is already in use.");
                }

                TierLadder.Validate([.. tiers, tier]);
                db.Tiers.Add(tier);
                await db.SaveChangesAsync(cancellationToken);
                return await ResettleAsync(tier, [.. tiers, tier], cancellationToken);
            },
            cancellationToken);
    }

    public async Task<TierChangeDto> UpdateAsync(int id, UpdateTierRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        return await db.RunExclusiveAsync(
            async () =>
            {
                var tiers = await db.TiersAsync(cancellationToken);
                var tier = tiers.FirstOrDefault(t => t.Id == id) ?? throw new NotFoundException(TierLevel.EntityName, id);
                tier.Change(request.Name!, request.MinPoints!.Value);
                TierLadder.Validate(tiers);
                return await ResettleAsync(tier, tiers, cancellationToken);
            },
            cancellationToken);
    }

    /// <summary>Removes a tier; its members move to the tier their points now reach. The base tier stays.</summary>
    public async Task<int> DeleteAsync(int id, CancellationToken cancellationToken) =>
        await db.RunExclusiveAsync(
            async () =>
            {
                var tiers = await db.TiersAsync(cancellationToken);
                var tier = tiers.FirstOrDefault(t => t.Id == id) ?? throw new NotFoundException(TierLevel.EntityName, id);
                var remaining = tiers.Where(t => t.Id != id).ToList();
                TierLadder.Validate(remaining);
                var today = timeProvider.Today();
                var moved = await db.SettleAllTiersAsync(remaining, today, timeProvider.GetUtcNow(), cancellationToken);
                var closed = await db.Members.Where(m => m.Status == MemberStatus.Closed && m.TierId == id).ToListAsync(cancellationToken);
                var earned = await db.EarnedLast12MonthsAsync(closed.Select(m => m.Id).ToList(), today, cancellationToken);
                closed.ForEach(m => m.ReassignClosed(TierLadder.TierFor(earned.GetValueOrDefault(m.Id), remaining), today));
                await db.SaveChangesAsync(cancellationToken);
                db.Tiers.Remove(tier);
                await db.SaveChangesAsync(cancellationToken);
                return moved;
            },
            cancellationToken);

    private async Task<TierChangeDto> ResettleAsync(TierLevel tier, IReadOnlyCollection<TierLevel> tiers, CancellationToken cancellationToken)
    {
        var moved = await db.SettleAllTiersAsync(tiers, timeProvider.Today(), timeProvider.GetUtcNow(), cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return new TierChangeDto(ToDto(tier, await MemberCountsAsync(cancellationToken)), moved);
    }

    private async Task<Dictionary<int, int>> MemberCountsAsync(CancellationToken cancellationToken) =>
        await db.Members.AsNoTracking()
            .Where(m => m.Status != MemberStatus.Closed)
            .GroupBy(m => m.TierId)
            .Select(g => new { TierId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.TierId, x => x.Count, cancellationToken);

    private static TierDto ToDto(TierLevel tier, Dictionary<int, int> counts) =>
        new(tier.Id, tier.Code, tier.Name, tier.MinPoints, tier.IsBase, counts.GetValueOrDefault(tier.Id));
}

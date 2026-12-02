using PointsHub.Application.Abstractions;
using PointsHub.Application.Common;
using PointsHub.Application.Points;
using PointsHub.Domain.Members;
using PointsHub.Domain.Points;
using PointsHub.Domain.Redemptions;
using PointsHub.Domain.Settings;
using Microsoft.EntityFrameworkCore;

namespace PointsHub.Application.Redemptions;

public sealed record RedemptionDto(
    int Id,
    int MemberId,
    string MemberNumber,
    int Points,
    string Description,
    string? Reference,
    DateOnly RedeemedOn,
    int BalanceAfter,
    IReadOnlyList<LotAllocation> Allocations,
    string RecordedBy,
    DateTimeOffset CreatedAt);

public sealed record CreateRedemptionRequest(int? MemberId, int? Points, string? Description, string? Reference);

public sealed record RedemptionQuery(
    int? MemberId = null,
    string? Search = null,
    DateOnly? From = null,
    DateOnly? To = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;

/// <summary>Spending points. The oldest points are always used first, so the points closest to expiry go first.</summary>
public sealed class RedemptionService(IAppDbContext db, TimeProvider timeProvider, ICurrentUser currentUser)
{
    public static ValidationResult Validate(CreateRedemptionRequest request) => new ValidationBuilder()
        .Id(request.MemberId, "memberId")
        .Points(request.Points, "points", ProgramSettings.MaxRedemption)
        .Required(request.Description, "description", Redemption.DescriptionMaxLength)
        .Optional(request.Reference, "reference", Redemption.ReferenceMaxLength)
        .Build();

    public static ValidationResult Validate(RedemptionQuery query) => new ValidationBuilder()
        .Id(query.MemberId, "memberId", required: false)
        .Optional(query.Search, "search", Codes.SearchMaxLength)
        .Date(query.From, "from")
        .Date(query.To, "to")
        .DateRange(query.From, query.To, "to", "from")
        .Paging(query)
        .Build();

    public async Task<PagedResult<RedemptionDto>> ListAsync(RedemptionQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var redemptions = db.Redemptions.AsNoTracking();
        if (query.MemberId is { } memberId)
        {
            redemptions = redemptions.Where(r => r.MemberId == memberId);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = SearchPattern.Contains(query.Search);
            redemptions = redemptions.Where(r =>
                EF.Functions.Like(r.Description, pattern, SearchPattern.EscapeCharacter)
                || EF.Functions.Like(r.Reference!, pattern, SearchPattern.EscapeCharacter)
                || EF.Functions.Like(r.MemberNumber, pattern, SearchPattern.EscapeCharacter));
        }

        if (query.From is { } from)
        {
            redemptions = redemptions.Where(r => r.RedeemedOn >= from);
        }

        if (query.To is { } to)
        {
            redemptions = redemptions.Where(r => r.RedeemedOn <= to);
        }

        return await redemptions.OrderByDescending(r => r.Id).ToPagedResultAsync(query, ToDto, cancellationToken);
    }

    public async Task<RedemptionDto> GetAsync(int id, CancellationToken cancellationToken) =>
        ToDto(await db.Redemptions.AsNoTracking().FindRequiredAsync(id, Redemption.EntityName, cancellationToken));

    /// <summary>
    /// Spends points under the write lock, so two redemptions at the same moment cannot both spend the same points.
    /// </summary>
    public async Task<RedemptionDto> RedeemAsync(CreateRedemptionRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var redemption = await db.RunExclusiveAsync(
            async () =>
            {
                var member = await db.Members.FindRequiredAsync(request.MemberId!.Value, Member.EntityName, cancellationToken);
                var settings = await db.SettingsAsync(cancellationToken);
                var account = await db.AccountAsync(member, timeProvider.Today(), timeProvider.GetUtcNow(), cancellationToken);
                var redemption = Redemption.Redeem(
                    member,
                    account,
                    settings,
                    request.Points!.Value,
                    request.Description!,
                    string.IsNullOrWhiteSpace(request.Reference) ? null : request.Reference,
                    timeProvider.Today(),
                    currentUser.Name,
                    timeProvider.GetUtcNow());
                if (redemption.Reference is { } reference && await db.Redemptions.AnyAsync(r => r.Reference == reference, cancellationToken))
                {
                    throw new ConflictException($"Redemption reference {reference} is already recorded.");
                }

                db.Redemptions.Add(redemption);
                db.LedgerEntries.AddRange(account.Entries);
                await db.SaveChangesAsync(cancellationToken);
                return redemption;
            },
            cancellationToken);
        return ToDto(redemption);
    }

    private static RedemptionDto ToDto(Redemption redemption) => new(
        redemption.Id,
        redemption.MemberId,
        redemption.MemberNumber,
        redemption.Points,
        redemption.Description,
        redemption.Reference,
        redemption.RedeemedOn,
        redemption.BalanceAfter,
        redemption.Allocations,
        redemption.RecordedBy,
        redemption.CreatedAt);
}

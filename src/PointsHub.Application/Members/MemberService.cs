using PointsHub.Application.Abstractions;
using PointsHub.Application.Common;
using PointsHub.Application.Points;
using PointsHub.Domain.Common;
using PointsHub.Domain.Members;
using PointsHub.Domain.Points;
using PointsHub.Domain.Tiers;
using Microsoft.EntityFrameworkCore;

namespace PointsHub.Application.Members;

/// <summary>Members, their status, and read views of their balance, ledger and points lots.</summary>
public sealed class MemberService(IAppDbContext db, TimeProvider timeProvider)
{
    public const string ClosedReason = "membership closed";

    public static ValidationResult Validate(CreateMemberRequest request) => new ValidationBuilder()
        .Code(request.Number, "number", Member.NumberMaxLength)
        .Required(request.Name, "name", Member.NameMaxLength)
        .Build();

    public static ValidationResult Validate(RenameMemberRequest request) => new ValidationBuilder()
        .Required(request.Name, "name", Member.NameMaxLength)
        .Build();

    public static ValidationResult Validate(MemberStatusRequest request) => new ValidationBuilder()
        .Optional(request.Reason, "reason", Member.ReasonMaxLength)
        .Build();

    public static ValidationResult Validate(MemberQuery query) => new ValidationBuilder()
        .Optional(query.Search, "search", Codes.SearchMaxLength)
        .Defined(query.Status, "status")
        .Id(query.TierId, "tierId", required: false)
        .Range(query.MinPoints, "minPoints", 0, int.MaxValue)
        .Paging(query)
        .Build();

    public static ValidationResult Validate(LedgerQuery query) => new ValidationBuilder()
        .Defined(query.Type, "type")
        .Date(query.From, "from")
        .Date(query.To, "to")
        .DateRange(query.From, query.To, "to", "from")
        .Optional(query.Reference, "reference", LedgerEntry.ReferenceMaxLength)
        .Paging(query)
        .Build();

    public static ValidationResult Validate(LotQuery query) => new ValidationBuilder()
        .Date(query.ExpiresBy, "expiresBy")
        .Paging(query)
        .Build();

    public async Task<PagedResult<MemberDto>> ListAsync(MemberQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var members = db.Members.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = SearchPattern.Contains(query.Search);
            members = members.Where(m =>
                EF.Functions.Like(m.Number, pattern, SearchPattern.EscapeCharacter)
                || EF.Functions.Like(m.Name, pattern, SearchPattern.EscapeCharacter));
        }

        if (query.Status is { } status)
        {
            members = members.Where(m => m.Status == status);
        }

        if (query.TierId is { } tierId)
        {
            members = members.Where(m => m.TierId == tierId);
        }

        if (query.MinPoints is { } minPoints)
        {
            members = members.Where(m => m.AvailablePoints >= minPoints);
        }

        if (query.HasOwedPoints is { } owes)
        {
            members = members.Where(m => (m.OwedPoints > 0) == owes);
        }

        var page = await members.OrderBy(m => m.Number).ToPagedResultAsync(query, cancellationToken);
        var items = await db.ToDtosAsync(page.Items, timeProvider.Today(), cancellationToken);
        return new PagedResult<MemberDto>(items, page.Page, page.PageSize, page.TotalCount);
    }

    public async Task<MemberDto> GetAsync(int id, CancellationToken cancellationToken)
    {
        var member = await db.Members.AsNoTracking().FindRequiredAsync(id, Member.EntityName, cancellationToken);
        return await db.ToDtoAsync(member, timeProvider.Today(), cancellationToken);
    }

    /// <summary>Enrols a member, who starts in the base tier with no points.</summary>
    public async Task<MemberDto> CreateAsync(CreateMemberRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var baseTier = await db.Tiers.SingleAsync(t => t.MinPoints == 0, cancellationToken);
        var member = new Member(request.Number!, request.Name!, timeProvider.Today(), baseTier, timeProvider.GetUtcNow());
        if (await db.Members.AnyAsync(m => m.Number == member.Number, cancellationToken))
        {
            throw new ConflictException($"Member number {member.Number} is already in use.");
        }

        db.Members.Add(member);
        await db.SaveChangesAsync(cancellationToken);
        return await db.ToDtoAsync(member, timeProvider.Today(), cancellationToken);
    }

    public Task<MemberDto> RenameAsync(int id, RenameMemberRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();
        return ChangeAsync(id, member => member.Rename(request.Name!), cancellationToken);
    }

    /// <summary>Stops a member earning and redeeming until reactivated. Their points keep running down to expiry.</summary>
    public Task<MemberDto> SuspendAsync(int id, MemberStatusRequest? request, CancellationToken cancellationToken)
    {
        request ??= new MemberStatusRequest(null);
        Validate(request).ThrowIfInvalid();
        return ChangeAsync(id, member => member.Suspend(request.Reason, timeProvider.Today()), cancellationToken);
    }

    public Task<MemberDto> ReactivateAsync(int id, CancellationToken cancellationToken) =>
        ChangeAsync(id, member => member.Reactivate(timeProvider.Today()), cancellationToken);

    /// <summary>Ends the membership for good. Every point left is forfeited and anything owed is written off.</summary>
    public async Task<CloseResultDto> CloseAsync(int id, MemberStatusRequest? request, CancellationToken cancellationToken)
    {
        request ??= new MemberStatusRequest(null);
        Validate(request).ThrowIfInvalid();

        var (member, forfeited, owed) = await db.RunExclusiveAsync(
            async () =>
            {
                var member = await db.Members.FindRequiredAsync(id, Member.EntityName, cancellationToken);
                var today = timeProvider.Today();
                var account = await db.AccountAsync(member, today, timeProvider.GetUtcNow(), cancellationToken);
                var owed = member.OwedPoints;
                member.Close(request.Reason, today);
                var forfeited = account.ForfeitAll(today, request.Reason is null ? ClosedReason : $"{ClosedReason} ({request.Reason.Trim()})", timeProvider.GetUtcNow());
                db.LedgerEntries.AddRange(account.Entries);
                await db.SaveChangesAsync(cancellationToken);
                return (member, forfeited, owed);
            },
            cancellationToken);
        return new CloseResultDto(await db.ToDtoAsync(member, timeProvider.Today(), cancellationToken), forfeited, owed);
    }

    public async Task<BalanceDto> BalanceAsync(int id, CancellationToken cancellationToken)
    {
        var member = await db.Members.AsNoTracking().FindRequiredAsync(id, Member.EntityName, cancellationToken);
        var totals = await db.LedgerEntries.AsNoTracking()
            .Where(e => e.MemberId == id)
            .GroupBy(e => e.Type)
            .Select(g => new { Type = g.Key, Points = g.Sum(e => e.Points) })
            .ToDictionaryAsync(x => x.Type, x => Math.Abs(x.Points), cancellationToken);
        var reversed = await db.PointsLots.AsNoTracking().Where(l => l.MemberId == id).SumAsync(l => l.ReversedPoints, cancellationToken);
        var expiring = await db.PointsLots.AsNoTracking()
            .Where(l => l.MemberId == id && l.Remaining > 0)
            .GroupBy(l => l.ExpiresOn)
            .Select(g => new ExpiringPointsDto(g.Key, g.Sum(l => l.Remaining)))
            .ToListAsync(cancellationToken);
        return new BalanceDto(
            member.Id,
            member.Number,
            member.TierCode,
            member.AvailablePoints,
            member.OwedPoints,
            await db.EarnedLast12MonthsAsync(id, timeProvider.Today(), cancellationToken),
            totals.GetValueOrDefault(LedgerEntryType.Earned),
            totals.GetValueOrDefault(LedgerEntryType.Redeemed),
            totals.GetValueOrDefault(LedgerEntryType.Expired),
            reversed,
            totals.GetValueOrDefault(LedgerEntryType.Settled),
            totals.GetValueOrDefault(LedgerEntryType.Forfeited),
            expiring.OrderBy(e => e.ExpiresOn).ToList());
    }

    /// <summary>Every movement on the member's points, newest first, each with the balance after it.</summary>
    public async Task<PagedResult<LedgerEntryDto>> LedgerAsync(int id, LedgerQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();
        await EnsureExistsAsync(id, cancellationToken);

        var entries = db.LedgerEntries.AsNoTracking().Where(e => e.MemberId == id);
        if (query.Type is { } type)
        {
            entries = entries.Where(e => e.Type == type);
        }

        if (query.From is { } from)
        {
            entries = entries.Where(e => e.OccurredOn >= from);
        }

        if (query.To is { } to)
        {
            entries = entries.Where(e => e.OccurredOn <= to);
        }

        if (!string.IsNullOrWhiteSpace(query.Reference))
        {
            var reference = SearchPattern.Exact(query.Reference.ToUpperInvariant());
            entries = entries.Where(e => EF.Functions.Like(e.Reference!, reference, SearchPattern.EscapeCharacter));
        }

        return await entries.OrderByDescending(e => e.Id).ToPagedResultAsync(query, ToDto, cancellationToken);
    }

    /// <summary>The member's points lots, oldest first: the order points are used and expire in.</summary>
    public async Task<PagedResult<PointsLotDto>> LotsAsync(int id, LotQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();
        await EnsureExistsAsync(id, cancellationToken);

        var lots = db.PointsLots.AsNoTracking().Where(l => l.MemberId == id);
        if (query.Open is { } open)
        {
            lots = lots.Where(l => (l.Remaining > 0) == open);
        }

        if (query.ExpiresBy is { } by)
        {
            lots = lots.Where(l => l.ExpiresOn <= by);
        }

        return await lots.OrderBy(l => l.EarnedOn).ThenBy(l => l.Id).ToPagedResultAsync(query, ToDto, cancellationToken);
    }

    internal static LedgerEntryDto ToDto(LedgerEntry entry) => new(
        entry.Id,
        entry.Type,
        entry.Points,
        entry.BalanceAfter,
        entry.OwedAfter,
        entry.OccurredOn,
        entry.Reference,
        entry.Description,
        entry.RecordedAt);

    private static PointsLotDto ToDto(PointsLot lot) => new(
        lot.Id,
        lot.PurchaseId,
        lot.EarnedOn,
        lot.ExpiresOn,
        lot.Points,
        lot.Remaining,
        lot.ExpiredPoints,
        lot.ReversedPoints,
        lot.WrittenOffPoints,
        lot.NoticeSentOn);

    private async Task EnsureExistsAsync(int id, CancellationToken cancellationToken)
    {
        if (!await db.Members.AnyAsync(m => m.Id == id, cancellationToken))
        {
            throw new NotFoundException(Member.EntityName, id);
        }
    }

    private async Task<MemberDto> ChangeAsync(int id, Action<Member> change, CancellationToken cancellationToken)
    {
        var member = await db.Members.FindRequiredAsync(id, Member.EntityName, cancellationToken);
        change(member);
        await db.SaveChangesAsync(cancellationToken);
        return await db.ToDtoAsync(member, timeProvider.Today(), cancellationToken);
    }
}

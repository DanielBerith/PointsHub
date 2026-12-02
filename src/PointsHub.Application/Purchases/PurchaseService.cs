using PointsHub.Application.Abstractions;
using PointsHub.Application.Common;
using PointsHub.Application.Points;
using PointsHub.Domain.Catalogue;
using PointsHub.Domain.Common;
using PointsHub.Domain.Earning;
using PointsHub.Domain.Members;
using PointsHub.Domain.Points;
using PointsHub.Domain.Purchases;
using Microsoft.EntityFrameworkCore;

namespace PointsHub.Application.Purchases;

/// <summary>
/// Purchases earn points under the earning rules on their date, and returns take them back. Both run under the
/// database write lock, so the member's balance, lots and ledger change together and cannot interleave with a
/// redemption.
/// </summary>
public sealed class PurchaseService(IAppDbContext db, TimeProvider timeProvider, ICurrentUser currentUser)
{
    public static ValidationResult Validate(CreatePurchaseRequest request) => new ValidationBuilder()
        .Id(request.MemberId, "memberId")
        .Code(request.Reference, "reference", Purchase.ReferenceMaxLength)
        .Required(request.PurchaseDate, "purchaseDate")
        .Date(request.PurchaseDate, "purchaseDate")
        .Lines(request.Lines)
        .Build();

    public static ValidationResult Validate(QuoteRequest request) => new ValidationBuilder()
        .Date(request.PurchaseDate, "purchaseDate")
        .Lines(request.Lines)
        .Build();

    public static ValidationResult Validate(CreateReturnRequest request)
    {
        var builder = new ValidationBuilder()
            .Required(request.ReturnDate, "returnDate")
            .Date(request.ReturnDate, "returnDate")
            .Optional(request.Reason, "reason", PurchaseReturn.ReasonMaxLength);
        if (request.Lines is { } lines)
        {
            builder.Must(lines.Count <= Purchase.MaxLines, "lines", $"Can have at most {Purchase.MaxLines} items.");
            for (var i = 0; i < lines.Count; i++)
            {
                builder.Range(lines[i].LineNumber, $"lines[{i}].lineNumber", 1, Purchase.MaxLines)
                    .Required(lines[i].LineNumber, $"lines[{i}].lineNumber")
                    .Amount(lines[i].Amount, $"lines[{i}].amount");
            }

            builder.Must(
                lines.Where(l => l.LineNumber is not null).GroupBy(l => l.LineNumber).All(g => g.Count() == 1),
                "lines",
                "Must not repeat a line.");
        }

        return builder.Build();
    }

    public static ValidationResult Validate(PurchaseQuery query) => new ValidationBuilder()
        .Id(query.MemberId, "memberId", required: false)
        .Optional(query.Search, "search", Codes.SearchMaxLength)
        .Date(query.From, "from")
        .Date(query.To, "to")
        .DateRange(query.From, query.To, "to", "from")
        .Defined(query.Status, "status")
        .Id(query.CategoryId, "categoryId", required: false)
        .Paging(query)
        .Build();

    public async Task<PagedResult<PurchaseDto>> ListAsync(PurchaseQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var purchases = db.Purchases.AsNoTracking();
        if (query.MemberId is { } memberId)
        {
            purchases = purchases.Where(p => p.MemberId == memberId);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = SearchPattern.Contains(query.Search);
            purchases = purchases.Where(p =>
                EF.Functions.Like(p.Reference, pattern, SearchPattern.EscapeCharacter)
                || EF.Functions.Like(p.MemberNumber, pattern, SearchPattern.EscapeCharacter));
        }

        if (query.From is { } from)
        {
            purchases = purchases.Where(p => p.PurchaseDate >= from);
        }

        if (query.To is { } to)
        {
            purchases = purchases.Where(p => p.PurchaseDate <= to);
        }

        if (query.Status is { } status)
        {
            purchases = purchases.Where(p => p.Status == status);
        }

        if (query.CategoryId is { } categoryId)
        {
            purchases = purchases.Where(p => p.Lines.Any(l => l.CategoryId == categoryId));
        }

        if (query.HasReturns is { } hasReturns)
        {
            purchases = purchases.Where(p => p.Returns.Any() == hasReturns);
        }

        return await purchases.OrderByDescending(p => p.PurchaseDate).ThenByDescending(p => p.Id).ToPagedResultAsync(query, ToDto, cancellationToken);
    }

    public async Task<PurchaseDto> GetAsync(int id, CancellationToken cancellationToken) =>
        ToDto(await db.Purchases.AsNoTracking().FindRequiredAsync(id, Purchase.EntityName, cancellationToken));

    /// <summary>Works out what a purchase would earn, without recording it. The date defaults to today.</summary>
    public async Task<QuoteDto> QuoteAsync(QuoteRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var date = request.PurchaseDate ?? timeProvider.Today();
        var (lines, codes) = await SpendAsync(request.Lines!, cancellationToken);
        var earnings = EarningCalculator.Calculate(lines, date, await RulesAsync(cancellationToken), codes);
        var settings = await db.SettingsAsync(cancellationToken);
        return new QuoteDto(
            date,
            earnings.Select(e => new QuoteLineDto(e.LineNumber, e.CategoryId, codes[e.CategoryId], e.Amount, e.Rule?.Code, e.Points, e.Explanation)).ToList(),
            earnings.Sum(e => e.Points),
            settings.ExpiryFor(date));
    }

    /// <summary>
    /// Records a purchase within the claim window. Its points go into a new lot that expires the set number of
    /// months after the purchase date; points owed from earlier returns are settled from it first, and the member
    /// moves up a tier if the points take them there.
    /// </summary>
    public async Task<PurchaseDto> RecordAsync(CreatePurchaseRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var purchase = await db.RunExclusiveAsync(
            async () =>
            {
                var (today, now) = (timeProvider.Today(), timeProvider.GetUtcNow());
                var member = await db.Members.FindRequiredAsync(request.MemberId!.Value, Member.EntityName, cancellationToken);
                var settings = await db.SettingsAsync(cancellationToken);
                var date = request.PurchaseDate!.Value;
                settings.EnsureClaimable(date, today);
                var (lines, codes) = await SpendAsync(request.Lines!, cancellationToken);
                var earnings = EarningCalculator.Calculate(lines, date, await RulesAsync(cancellationToken), codes);
                var purchase = new Purchase(member, request.Reference!, date, earnings, codes, settings.ExpiryFor(date), currentUser.Name, now);
                if (await db.Purchases.AnyAsync(p => p.Reference == purchase.Reference, cancellationToken))
                {
                    throw new ConflictException($"Purchase reference {purchase.Reference} is already recorded.");
                }

                db.Purchases.Add(purchase);
                await db.SaveChangesAsync(cancellationToken);
                var account = await db.AccountAsync(member, today, now, cancellationToken);
                if (purchase.PointsEarned > 0)
                {
                    db.PointsLots.Add(account.Earn(purchase.PointsEarned, purchase.Id, date, purchase.ExpiresOn, purchase.Reference, now));
                }

                db.LedgerEntries.AddRange(account.Entries);

                await db.SettleTierAsync(member, today, now, cancellationToken);
                return purchase;
            },
            cancellationToken);
        return ToDto(purchase);
    }

    /// <summary>
    /// Records goods taken back and reverses the points they earned: from what is left of the purchase's points,
    /// then the member's other points, and as points owed once those run out. The member's tier is settled again.
    /// </summary>
    public async Task<ReturnResultDto> ReturnAsync(int id, CreateReturnRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var (purchase, purchaseReturn, member) = await db.RunExclusiveAsync(
            async () =>
            {
                var (today, now) = (timeProvider.Today(), timeProvider.GetUtcNow());
                var purchase = await db.Purchases.FindRequiredAsync(id, Purchase.EntityName, cancellationToken);
                var member = await db.Members.SingleAsync(m => m.Id == purchase.MemberId, cancellationToken);
                var lines = request.Lines?.Select(l => new ReturnLineRequest(l.LineNumber!.Value, l.Amount!.Value)).ToList();
                var purchaseReturn = purchase.RecordReturn(lines, request.ReturnDate!.Value, request.Reason, today, currentUser.Name, now);
                var lot = await db.PointsLots.FirstOrDefaultAsync(l => l.PurchaseId == purchase.Id, cancellationToken);
                var account = await db.AccountAsync(member, today, now, cancellationToken);
                purchaseReturn.Settle(account.Reverse(purchaseReturn.PointsReversed, lot, today, purchase.Reference, now));
                db.LedgerEntries.AddRange(account.Entries);
                await db.SettleTierAsync(member, today, now, cancellationToken);
                return (purchase, purchaseReturn, member);
            },
            cancellationToken);
        return new ReturnResultDto(
            ToDto(purchase),
            ToDto(purchaseReturn),
            member.AvailablePoints,
            member.OwedPoints,
            member.TierCode,
            ReturnOutcome.Describe(purchase, purchaseReturn, member));
    }

    private static PurchaseDto ToDto(Purchase purchase) => new(
        purchase.Id,
        purchase.MemberId,
        purchase.MemberNumber,
        purchase.Reference,
        purchase.PurchaseDate,
        purchase.Status,
        purchase.AllowedTransitions,
        purchase.TotalAmount,
        purchase.ReturnedAmount,
        purchase.PointsEarned,
        purchase.PointsReversed,
        purchase.NetPoints,
        purchase.ExpiresOn,
        purchase.Lines.OrderBy(l => l.LineNumber).Select(l => new PurchaseLineDto(
            l.LineNumber,
            l.CategoryId,
            l.CategoryCode,
            l.Amount,
            l.ReturnedAmount,
            l.RuleCode,
            l.SpendPerPoint,
            l.Multiplier,
            l.Points,
            l.ReversedPoints,
            l.Explanation)).ToList(),
        purchase.Returns.OrderBy(r => r.Id).Select(ToDto).ToList(),
        purchase.RecordedBy,
        purchase.CreatedAt);

    private static PurchaseReturnDto ToDto(PurchaseReturn purchaseReturn) => new(
        purchaseReturn.Id,
        purchaseReturn.ReturnDate,
        purchaseReturn.Reason,
        purchaseReturn.Amount,
        purchaseReturn.Lines.Select(l => new ReturnedLineDto(l.LineNumber, l.CategoryCode, l.Amount, l.Points)).ToList(),
        purchaseReturn.PointsReversed,
        purchaseReturn.PointsFromPurchase,
        purchaseReturn.PointsWrittenOff,
        purchaseReturn.PointsFromOtherPoints,
        purchaseReturn.PointsOwed,
        purchaseReturn.RecordedBy,
        purchaseReturn.RecordedAt);

    /// <summary>The rules that can apply to a purchase: active ones, and retired ones for dates before they retired.</summary>
    private Task<List<EarningRule>> RulesAsync(CancellationToken cancellationToken) =>
        db.EarningRules.AsNoTracking().Where(r => r.Status != RuleStatus.Draft).ToListAsync(cancellationToken);

    private async Task<(List<SpendLine> Lines, Dictionary<int, string> Codes)> SpendAsync(
        IReadOnlyList<PurchaseLineRequest> requested,
        CancellationToken cancellationToken)
    {
        var lines = requested.Select(l => new SpendLine(l.CategoryId!.Value, l.Amount!.Value)).ToList();
        var ids = lines.Select(l => l.CategoryId).Distinct().ToList();
        var codes = await db.Categories.AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Code, cancellationToken);
        if (ids.FirstOrDefault(id => !codes.ContainsKey(id)) is var missing and > 0)
        {
            throw new NotFoundException(Category.EntityName, missing);
        }

        return (lines, codes);
    }
}

internal static class PurchaseValidation
{
    public static ValidationBuilder Lines(this ValidationBuilder builder, IReadOnlyList<PurchaseLineRequest>? lines)
    {
        if (lines is null || lines.Count == 0)
        {
            return builder.AddError("lines", "Must have at least one line.");
        }

        builder.Must(lines.Count <= Purchase.MaxLines, "lines", $"Can have at most {Purchase.MaxLines} items.");
        for (var i = 0; i < lines.Count; i++)
        {
            builder.Id(lines[i].CategoryId, $"lines[{i}].categoryId").Amount(lines[i].Amount, $"lines[{i}].amount");
        }

        return builder;
    }
}

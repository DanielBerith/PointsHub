using PointsHub.Application.Abstractions;
using PointsHub.Application.Common;
using PointsHub.Domain.Catalogue;
using PointsHub.Domain.Common;
using PointsHub.Domain.Earning;
using Microsoft.EntityFrameworkCore;

namespace PointsHub.Application.Earning;

public sealed record EarningRuleDto(
    int Id,
    string Code,
    string Name,
    int? CategoryId,
    string? CategoryCode,
    decimal SpendPerPoint,
    decimal Multiplier,
    string Rate,
    DateOnly ValidFrom,
    DateOnly? ValidTo,
    RuleStatus Status,
    IReadOnlyList<RuleStatus> AllowedTransitions,
    DateTimeOffset? ActivatedAt,
    DateOnly? RetiredOn,
    DateTimeOffset CreatedAt);

public sealed record CreateEarningRuleRequest(
    string? Code,
    string? Name,
    int? CategoryId,
    decimal? SpendPerPoint,
    decimal? Multiplier,
    DateOnly? ValidFrom,
    DateOnly? ValidTo);

public sealed record UpdateEarningRuleRequest(
    string? Name,
    int? CategoryId,
    decimal? SpendPerPoint,
    decimal? Multiplier,
    DateOnly? ValidFrom,
    DateOnly? ValidTo);

public sealed record EarningRuleQuery(
    string? Search = null,
    RuleStatus? Status = null,
    int? CategoryId = null,
    bool? AllCategories = null,
    DateOnly? AppliesOn = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;

/// <summary>
/// The rules that turn spending into points. A rule is drafted, activated and finally retired; only a draft can
/// change, so the points a purchase earned can always be traced to the rule as it was.
/// </summary>
public sealed class EarningRuleService(IAppDbContext db, TimeProvider timeProvider)
{
    public static ValidationResult Validate(CreateEarningRuleRequest request) => new ValidationBuilder()
        .Code(request.Code, "code", EarningRule.CodeMaxLength)
        .Terms(request.Name, request.CategoryId, request.SpendPerPoint, request.Multiplier, request.ValidFrom, request.ValidTo)
        .Build();

    public static ValidationResult Validate(UpdateEarningRuleRequest request) => new ValidationBuilder()
        .Terms(request.Name, request.CategoryId, request.SpendPerPoint, request.Multiplier, request.ValidFrom, request.ValidTo)
        .Build();

    public static ValidationResult Validate(EarningRuleQuery query) => new ValidationBuilder()
        .Optional(query.Search, "search", Codes.SearchMaxLength)
        .Defined(query.Status, "status")
        .Id(query.CategoryId, "categoryId", required: false)
        .Must(query.CategoryId is null || query.AllCategories != true, "allCategories", "Cannot be true together with categoryId.")
        .Date(query.AppliesOn, "appliesOn")
        .Paging(query)
        .Build();

    public async Task<PagedResult<EarningRuleDto>> ListAsync(EarningRuleQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var rules = db.EarningRules.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = SearchPattern.Contains(query.Search);
            rules = rules.Where(r =>
                EF.Functions.Like(r.Code, pattern, SearchPattern.EscapeCharacter)
                || EF.Functions.Like(r.Name, pattern, SearchPattern.EscapeCharacter));
        }

        if (query.Status is { } status)
        {
            rules = rules.Where(r => r.Status == status);
        }

        if (query.CategoryId is { } categoryId)
        {
            rules = rules.Where(r => r.CategoryId == categoryId);
        }

        if (query.AllCategories is { } all)
        {
            rules = rules.Where(r => (r.CategoryId == null) == all);
        }

        if (query.AppliesOn is { } date)
        {
            rules = rules.Where(r =>
                r.ValidFrom <= date
                && (r.ValidTo == null || r.ValidTo >= date)
                && (r.Status == RuleStatus.Active || (r.Status == RuleStatus.Retired && r.RetiredOn > date)));
        }

        var page = await rules.OrderBy(r => r.CategoryId == null).ThenBy(r => r.CategoryId).ThenByDescending(r => r.ValidFrom).ThenBy(r => r.Code)
            .ToPagedResultAsync(query, cancellationToken);
        var categories = await CategoryCodesAsync(page.Items.Select(r => r.CategoryId), cancellationToken);
        return new PagedResult<EarningRuleDto>(page.Items.Select(r => ToDto(r, categories)).ToList(), page.Page, page.PageSize, page.TotalCount);
    }

    public async Task<EarningRuleDto> GetAsync(int id, CancellationToken cancellationToken)
    {
        var rule = await db.EarningRules.AsNoTracking().FindRequiredAsync(id, EarningRule.EntityName, cancellationToken);
        return await ToDtoAsync(rule, cancellationToken);
    }

    public async Task<EarningRuleDto> CreateAsync(CreateEarningRuleRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var terms = await TermsAsync(request.Name, request.CategoryId, request.SpendPerPoint, request.Multiplier, request.ValidFrom, request.ValidTo, cancellationToken);
        var rule = new EarningRule(request.Code!, terms, timeProvider.GetUtcNow());
        if (await db.EarningRules.AnyAsync(r => r.Code == rule.Code, cancellationToken))
        {
            throw new ConflictException($"Earning rule code {rule.Code} is already in use.");
        }

        db.EarningRules.Add(rule);
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(rule, cancellationToken);
    }

    public async Task<EarningRuleDto> UpdateAsync(int id, UpdateEarningRuleRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var rule = await db.EarningRules.FindRequiredAsync(id, EarningRule.EntityName, cancellationToken);
        rule.Update(await TermsAsync(request.Name, request.CategoryId, request.SpendPerPoint, request.Multiplier, request.ValidFrom, request.ValidTo, cancellationToken));
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(rule, cancellationToken);
    }

    /// <summary>Puts a draft in force. Runs under the write lock so two clashing rules cannot both go live.</summary>
    public async Task<EarningRuleDto> ActivateAsync(int id, CancellationToken cancellationToken)
    {
        var rule = await db.RunExclusiveAsync(
            async () =>
            {
                var rule = await db.EarningRules.FindRequiredAsync(id, EarningRule.EntityName, cancellationToken);
                var active = await db.EarningRules.Where(r => r.Status == RuleStatus.Active && r.CategoryId == rule.CategoryId).ToListAsync(cancellationToken);
                rule.Activate(active, timeProvider.Today(), timeProvider.GetUtcNow());
                await db.SaveChangesAsync(cancellationToken);
                return rule;
            },
            cancellationToken);
        return await ToDtoAsync(rule, cancellationToken);
    }

    public async Task<EarningRuleDto> RetireAsync(int id, CancellationToken cancellationToken)
    {
        var rule = await db.EarningRules.FindRequiredAsync(id, EarningRule.EntityName, cancellationToken);
        rule.Retire(timeProvider.Today());
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(rule, cancellationToken);
    }

    private async Task<RuleTerms> TermsAsync(
        string? name,
        int? categoryId,
        decimal? spendPerPoint,
        decimal? multiplier,
        DateOnly? validFrom,
        DateOnly? validTo,
        CancellationToken cancellationToken)
    {
        if (categoryId is { } id && !await db.Categories.AnyAsync(c => c.Id == id, cancellationToken))
        {
            throw new NotFoundException(Category.EntityName, id);
        }

        return new RuleTerms(name!, categoryId, spendPerPoint!.Value, multiplier!.Value, validFrom!.Value, validTo);
    }

    private async Task<Dictionary<int, string>> CategoryCodesAsync(IEnumerable<int?> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.OfType<int>().Distinct().ToList();
        return await db.Categories.AsNoTracking().Where(c => wanted.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Code, cancellationToken);
    }

    private async Task<EarningRuleDto> ToDtoAsync(EarningRule rule, CancellationToken cancellationToken) =>
        ToDto(rule, await CategoryCodesAsync([rule.CategoryId], cancellationToken));

    private static EarningRuleDto ToDto(EarningRule rule, Dictionary<int, string> categories) => new(
        rule.Id,
        rule.Code,
        rule.Name,
        rule.CategoryId,
        rule.CategoryId is { } id ? categories.GetValueOrDefault(id) : null,
        rule.SpendPerPoint,
        rule.Multiplier,
        rule.Describe(),
        rule.ValidFrom,
        rule.ValidTo,
        rule.Status,
        rule.AllowedTransitions,
        rule.ActivatedAt,
        rule.RetiredOn,
        rule.CreatedAt);
}

internal static class EarningRuleValidation
{
    public static ValidationBuilder Terms(
        this ValidationBuilder builder,
        string? name,
        int? categoryId,
        decimal? spendPerPoint,
        decimal? multiplier,
        DateOnly? validFrom,
        DateOnly? validTo) => builder
        .Required(name, "name", EarningRule.NameMaxLength)
        .Id(categoryId, "categoryId", required: false)
        .Required(spendPerPoint, "spendPerPoint")
        .Decimal(spendPerPoint, "spendPerPoint", 0.01m, EarningRule.MaxSpendPerPoint, Money.Decimals, allowMinimum: true)
        .Required(multiplier, "multiplier")
        .Decimal(multiplier, "multiplier", 0m, EarningRule.MaxMultiplier, 2, allowMinimum: true)
        .Required(validFrom, "validFrom")
        .Date(validFrom, "validFrom")
        .Date(validTo, "validTo")
        .DateRange(validFrom, validTo, "validTo", "validFrom");
}

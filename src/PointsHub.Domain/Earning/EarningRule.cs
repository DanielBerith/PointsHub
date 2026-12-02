using System.Globalization;
using PointsHub.Domain.Common;

namespace PointsHub.Domain.Earning;

public enum RuleStatus
{
    Draft,
    Active,
    Retired,
}

/// <summary>The arithmetic of an earning rate, shared by rules and by the purchase lines that keep a copy of it.</summary>
public static class EarningRate
{
    /// <summary>
    /// Whole points for an amount: amount x multiplier / spend per point, rounded down. Multiplying first keeps an
    /// exact result exact, so 100.00 at one point per 3.00 x 3 is 100 points, not 99.
    /// </summary>
    public static int Points(decimal amount, decimal spendPerPoint, decimal multiplier) =>
        amount <= 0 ? 0 : (int)Math.Floor(amount * multiplier / spendPerPoint);
}

public sealed record RuleTerms(string Name, int? CategoryId, decimal SpendPerPoint, decimal Multiplier, DateOnly ValidFrom, DateOnly? ValidTo);

/// <summary>
/// How many points spending earns: one point for every <see cref="SpendPerPoint"/> spent, times the
/// <see cref="Multiplier"/>. A rule is for one category or, without one, for every category. A retired rule still
/// applies to purchases made before the day it was retired, so late claims earn what they would have then.
/// </summary>
public sealed class EarningRule : AggregateRoot
{
    public const string EntityName = "Earning rule";
    public const int CodeMaxLength = 30;
    public const int NameMaxLength = 100;
    public const decimal MaxSpendPerPoint = 1_000m;
    public const decimal MaxMultiplier = 10m;

    public static readonly StatusTransitions<RuleStatus> Transitions = new StatusTransitions<RuleStatus>(EntityName)
        .Allow(RuleStatus.Draft, RuleStatus.Active)
        .Allow(RuleStatus.Active, RuleStatus.Retired);

    private EarningRule()
    {
    }

    public EarningRule(string code, RuleTerms terms, DateTimeOffset now)
    {
        Code = Guard.Code(code, "Code", CodeMaxLength);
        Apply(terms);
        Status = RuleStatus.Draft;
        CreatedAt = now;
    }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public int? CategoryId { get; private set; }

    public decimal SpendPerPoint { get; private set; }

    public decimal Multiplier { get; private set; }

    public DateOnly ValidFrom { get; private set; }

    public DateOnly? ValidTo { get; private set; }

    public RuleStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? ActivatedAt { get; private set; }

    /// <summary>The first day the rule no longer applies, once retired.</summary>
    public DateOnly? RetiredOn { get; private set; }

    public bool IsGeneral => CategoryId is null;

    public IReadOnlyList<RuleStatus> AllowedTransitions => Transitions.AllowedFrom(Status);

    /// <summary>Whether a purchase made on <paramref name="date"/> earns under this rule.</summary>
    public bool AppliesOn(DateOnly date) =>
        date >= ValidFrom
        && (ValidTo is null || date <= ValidTo)
        && (Status == RuleStatus.Active || (Status == RuleStatus.Retired && date < RetiredOn));

    /// <summary>The points an amount earns: whole points, rounded down.</summary>
    public int PointsFor(decimal amount) => EarningRate.Points(amount, SpendPerPoint, Multiplier);

    public string Describe() =>
        Multiplier == 0
            ? "earns no points"
            : string.Create(CultureInfo.InvariantCulture, $"1 point per {Money.Format(SpendPerPoint)} x {Multiplier:0.##}");

    public void Update(RuleTerms terms)
    {
        if (Status != RuleStatus.Draft)
        {
            throw new BusinessRuleException("rule_not_draft", $"Earning rule {Code} is {Status}; only a draft can be changed.");
        }

        Apply(terms);
    }

    /// <summary>
    /// Puts the rule in force for its dates. <paramref name="active"/> are the other active rules; one for the same
    /// categories starting on the same day would leave purchases without a clear rule, so it is refused.
    /// </summary>
    public void Activate(IEnumerable<EarningRule> active, DateOnly today, DateTimeOffset now)
    {
        Transitions.EnsureCanTransition(Status, RuleStatus.Active);
        if (ValidTo is { } end && end < today)
        {
            throw new BusinessRuleException("rule_expired", $"Earning rule {Code} ended on {end:yyyy-MM-dd} and cannot be activated.");
        }

        if (active.FirstOrDefault(r => !r.IsSameAs(this) && r.CategoryId == CategoryId && r.ValidFrom == ValidFrom) is { } clash)
        {
            throw new BusinessRuleException(
                "rule_conflict",
                $"Earning rule {clash.Code} is already active for the same {(IsGeneral ? "categories" : "category")} from {ValidFrom:yyyy-MM-dd}.");
        }

        Status = RuleStatus.Active;
        ActivatedAt = now;
    }

    /// <summary>Stops the rule from today. Purchases made before today still earn under it.</summary>
    public void Retire(DateOnly today)
    {
        Transitions.EnsureCanTransition(Status, RuleStatus.Retired);
        Status = RuleStatus.Retired;
        RetiredOn = today;
    }

    private void Apply(RuleTerms terms)
    {
        if (terms.ValidTo is { } end && end < terms.ValidFrom)
        {
            throw new BusinessRuleException("invalid_validity", "The end date must be on or after the start date.");
        }

        if (terms.SpendPerPoint < 0.01m || terms.SpendPerPoint > MaxSpendPerPoint || Money.Round(terms.SpendPerPoint) != terms.SpendPerPoint)
        {
            throw new BusinessRuleException("invalid_spend_per_point", $"The spend per point must be from 0.01 to {Money.Format(MaxSpendPerPoint)}, in cents.");
        }

        if (terms.Multiplier < 0 || terms.Multiplier > MaxMultiplier || Math.Round(terms.Multiplier, 2) != terms.Multiplier)
        {
            throw new BusinessRuleException("invalid_multiplier", $"The multiplier must be from 0 to {MaxMultiplier:0}, with at most 2 decimals.");
        }

        Name = Guard.Text(terms.Name, "Name", NameMaxLength);
        CategoryId = terms.CategoryId;
        SpendPerPoint = terms.SpendPerPoint;
        Multiplier = terms.Multiplier;
        ValidFrom = terms.ValidFrom;
        ValidTo = terms.ValidTo;
    }
}

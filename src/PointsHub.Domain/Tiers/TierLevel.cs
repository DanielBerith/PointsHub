using PointsHub.Domain.Common;

namespace PointsHub.Domain.Tiers;

/// <summary>A membership tier, reached by earning at least <see cref="MinPoints"/> points in the last 12 months.</summary>
public sealed class TierLevel : AggregateRoot
{
    public const string EntityName = "Tier";
    public const int CodeMaxLength = 20;
    public const int NameMaxLength = 100;
    public const int MaxThreshold = 10_000_000;

    private TierLevel()
    {
    }

    public TierLevel(string code, string name, int minPoints)
    {
        Code = Guard.Code(code, "Code", CodeMaxLength);
        Change(name, minPoints);
    }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public int MinPoints { get; private set; }

    public bool IsBase => MinPoints == 0;

    public void Change(string name, int minPoints)
    {
        Name = Guard.Text(name, "Name", NameMaxLength);
        MinPoints = Guard.Range(minPoints, "Minimum points", 0, MaxThreshold);
    }
}

/// <summary>The rules for the set of tiers as a whole, and how a member's tier is found.</summary>
public static class TierLadder
{
    public const int MaxTiers = 10;

    /// <summary>Checks the tiers together: a single base tier at 0, at most ten tiers, each threshold different.</summary>
    public static void Validate(IReadOnlyCollection<TierLevel> tiers)
    {
        if (tiers.Count > MaxTiers)
        {
            throw new BusinessRuleException("too_many_tiers", $"The programme has at most {MaxTiers} tiers.");
        }

        if (tiers.Count(t => t.IsBase) != 1)
        {
            throw new BusinessRuleException("base_tier_required", "Exactly one tier starts at 0 points; it is the tier every member starts in.");
        }

        if (tiers.GroupBy(t => t.MinPoints).FirstOrDefault(g => g.Count() > 1) is { } shared)
        {
            throw new BusinessRuleException(
                "duplicate_threshold",
                $"Tiers {string.Join(" and ", shared.Select(t => t.Code).Order(StringComparer.Ordinal))} both start at {Money.Points(shared.Key)}.");
        }
    }

    /// <summary>The highest tier whose threshold the points reach.</summary>
    public static TierLevel TierFor(int earnedLast12Months, IReadOnlyCollection<TierLevel> tiers) =>
        tiers.Where(t => t.MinPoints <= earnedLast12Months).MaxBy(t => t.MinPoints)
            ?? throw new InvalidOperationException("The programme has no base tier.");

    /// <summary>The next tier up and how many more points reach it, or none at the top.</summary>
    public static (TierLevel? Next, int PointsNeeded) NextTier(int earnedLast12Months, IReadOnlyCollection<TierLevel> tiers)
    {
        var next = tiers.Where(t => t.MinPoints > earnedLast12Months).MinBy(t => t.MinPoints);
        return (next, next is null ? 0 : next.MinPoints - earnedLast12Months);
    }
}

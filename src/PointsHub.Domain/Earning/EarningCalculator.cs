using PointsHub.Domain.Common;

namespace PointsHub.Domain.Earning;

/// <summary>A purchase line to work points out for.</summary>
public sealed record SpendLine(int CategoryId, decimal Amount);

/// <summary>The points a line earns, the rule that decided it, and why.</summary>
public sealed record LineEarning(int LineNumber, int CategoryId, decimal Amount, EarningRule? Rule, int Points, string Explanation);

/// <summary>
/// Works out the points a purchase earns, line by line. A rule for the line's category takes precedence over a
/// rule for every category. When several rules of the same kind apply on the purchase date, the one that started
/// most recently wins, so a time-limited rule overrides the standing one while it runs.
/// </summary>
public static class EarningCalculator
{
    public static EarningRule? RuleFor(int categoryId, DateOnly date, IEnumerable<EarningRule> rules)
    {
        var applying = rules.Where(r => r.AppliesOn(date) && (r.CategoryId == categoryId || r.IsGeneral)).ToList();
        return applying
            .OrderBy(r => r.IsGeneral)
            .ThenByDescending(r => r.ValidFrom)
            .ThenByDescending(r => r.Id)
            .FirstOrDefault();
    }

    public static IReadOnlyList<LineEarning> Calculate(
        IReadOnlyList<SpendLine> lines,
        DateOnly date,
        IReadOnlyCollection<EarningRule> rules,
        IReadOnlyDictionary<int, string> categoryCodes)
    {
        return lines.Select((line, index) =>
        {
            var category = categoryCodes.GetValueOrDefault(line.CategoryId) ?? line.CategoryId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var spent = $"{category} {Money.Format(line.Amount)}";
            if (RuleFor(line.CategoryId, date, rules) is not { } rule)
            {
                return new LineEarning(index + 1, line.CategoryId, line.Amount, null, 0, $"{spent}: no earning rule applies on {date:yyyy-MM-dd}, so 0 points.");
            }

            var points = rule.PointsFor(line.Amount);
            var scope = rule.IsGeneral ? $"rule {rule.Code} for all categories" : $"rule {rule.Code}";
            return new LineEarning(index + 1, line.CategoryId, line.Amount, rule, points, $"{spent}: {scope}, {rule.Describe()} = {Money.Points(points)}.");
        }).ToList();
    }
}

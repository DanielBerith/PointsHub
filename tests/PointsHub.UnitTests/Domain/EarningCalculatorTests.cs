using PointsHub.Domain.Earning;
using static PointsHub.UnitTests.TestData;

namespace PointsHub.UnitTests.Domain;

public class EarningCalculatorTests
{
    private static readonly EarningRule Standard = Rule(1, "STANDARD", null);
    private static readonly EarningRule DoubleGrocery = Rule(2, "GROCERY-2X", Grocery, multiplier: 2m);
    private static readonly EarningRule NoFuel = Rule(3, "FUEL-NONE", Fuel, multiplier: 0m);

    private static IReadOnlyList<LineEarning> Calculate(DateOnly date, IReadOnlyCollection<EarningRule> rules, params (int Category, decimal Amount)[] lines) =>
        EarningCalculator.Calculate(lines.Select(l => new SpendLine(l.Category, l.Amount)).ToList(), date, rules, CategoryCodes);

    [Fact]
    public void A_rule_for_the_category_takes_precedence_over_one_for_all_categories()
    {
        var lines = Calculate(Today, [Standard, DoubleGrocery, NoFuel], (Grocery, 100m), (Home, 100m), (Fuel, 80m));

        Assert.Equal([200, 100, 0], lines.Select(l => l.Points));
        Assert.Equal(["GROCERY-2X", "STANDARD", "FUEL-NONE"], lines.Select(l => l.Rule!.Code));
        Assert.Equal([1, 2, 3], lines.Select(l => l.LineNumber));
    }

    [Fact]
    public void Each_line_explains_its_points()
    {
        var lines = Calculate(Today, [Standard, DoubleGrocery, NoFuel], (Grocery, 120.50m), (Home, 59.99m), (Fuel, 80m));

        Assert.Equal("GROCERY 120.50: rule GROCERY-2X, 1 point per 1.00 x 2 = 241 points.", lines[0].Explanation);
        Assert.Equal("HOME 59.99: rule STANDARD for all categories, 1 point per 1.00 x 1 = 59 points.", lines[1].Explanation);
        Assert.Equal("FUEL 80.00: rule FUEL-NONE, earns no points = 0 points.", lines[2].Explanation);
    }

    [Fact]
    public void Without_a_rule_a_line_earns_nothing()
    {
        var line = Assert.Single(Calculate(Today, [DoubleGrocery], (Home, 100m)));

        Assert.Null(line.Rule);
        Assert.Equal(0, line.Points);
        Assert.Equal("HOME 100.00: no earning rule applies on 2026-03-16, so 0 points.", line.Explanation);
    }

    [Fact]
    public void The_rule_that_started_most_recently_wins()
    {
        var standing = Rule(4, "HOME-1X", Home, from: Today.AddMonths(-6));
        var newer = Rule(5, "HOME-3X", Home, multiplier: 3m, from: Today.AddDays(-10), to: Today.AddDays(10));

        Assert.Equal(300, Calculate(Today, [standing, newer], (Home, 100m))[0].Points);
        Assert.Equal(100, Calculate(Today.AddDays(-11), [standing, newer], (Home, 100m))[0].Points);
        Assert.Equal(100, Calculate(Today.AddDays(11), [standing, newer], (Home, 100m))[0].Points);
    }

    [Fact]
    public void A_retired_rule_applies_to_purchases_dated_before_it_retired()
    {
        var old = Rule(6, "HOME-OLD", Home, multiplier: 1.5m, from: Today.AddMonths(-6));
        var replacement = Rule(7, "HOME-NEW", Home, multiplier: 2m, from: Today.AddDays(-5));
        old.Retire(Today.AddDays(-5));

        Assert.Equal(150, Calculate(Today.AddDays(-6), [old, replacement], (Home, 100m))[0].Points);
        Assert.Equal(200, Calculate(Today.AddDays(-5), [old, replacement], (Home, 100m))[0].Points);
    }

    [Fact]
    public void Draft_rules_are_ignored()
    {
        var draft = Rule(8, "DRAFT", Grocery, multiplier: 5m, activate: false);

        Assert.Equal(100, Calculate(Today, [Standard, draft], (Grocery, 100m))[0].Points);
    }

    [Fact]
    public void Rules_that_have_not_started_do_not_apply_yet()
    {
        var future = Rule(9, "FUTURE", Grocery, multiplier: 5m, from: Today.AddDays(1));

        Assert.Equal(100, Calculate(Today, [Standard, future], (Grocery, 100m))[0].Points);
        Assert.Equal(500, Calculate(Today.AddDays(1), [Standard, future], (Grocery, 100m))[0].Points);
    }
}

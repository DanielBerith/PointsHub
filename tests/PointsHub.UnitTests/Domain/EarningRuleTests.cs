using PointsHub.Domain.Common;
using PointsHub.Domain.Earning;
using static PointsHub.UnitTests.TestData;

namespace PointsHub.UnitTests.Domain;

public class EarningRuleTests
{
    private static RuleTerms Terms(decimal spend = 1m, decimal multiplier = 1m, DateOnly? from = null, DateOnly? to = null, int? category = Grocery) =>
        new("Groceries", category, spend, multiplier, from ?? Today, to);

    [Theory]
    [InlineData(100, 1, 1, 100)]
    [InlineData(99.99, 1, 1, 99)]
    [InlineData(100, 3, 3, 100)]
    [InlineData(10, 3, 1, 3)]
    [InlineData(333.33, 1, 2, 666)]
    [InlineData(99.99, 2, 1, 49)]
    [InlineData(100, 1, 1.5, 150)]
    [InlineData(0.99, 1, 1, 0)]
    [InlineData(500, 1, 0, 0)]
    [InlineData(0, 1, 2, 0)]
    public void Points_are_whole_and_rounded_down(decimal amount, decimal spend, decimal multiplier, int points)
    {
        Assert.Equal(points, EarningRate.Points(amount, spend, multiplier));
    }

    [Fact]
    public void A_new_rule_is_a_draft_that_describes_its_rate()
    {
        var rule = new EarningRule(" grocery-2x ", Terms(multiplier: 2m), Now);

        Assert.Equal(("GROCERY-2X", RuleStatus.Draft), (rule.Code, rule.Status));
        Assert.Equal("1 point per 1.00 x 2", rule.Describe());
        Assert.Equal("1 point per 2.50 x 1.5", new EarningRule("R", Terms(2.5m, 1.5m), Now).Describe());
        Assert.Equal("earns no points", new EarningRule("R", Terms(multiplier: 0m), Now).Describe());
        Assert.Equal([RuleStatus.Active], rule.AllowedTransitions);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(0.001, 1)]
    [InlineData(1000.01, 1)]
    public void The_spend_per_point_must_be_a_positive_amount_in_cents(decimal spend, decimal multiplier)
    {
        Assert.Equal("invalid_spend_per_point", CodeOf(() => new EarningRule("R", Terms(spend, multiplier), Now)));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(10.01)]
    [InlineData(1.555)]
    public void The_multiplier_is_from_0_to_10_with_two_decimals(decimal multiplier)
    {
        Assert.Equal("invalid_multiplier", CodeOf(() => new EarningRule("R", Terms(multiplier: multiplier), Now)));
    }

    [Fact]
    public void The_end_date_cannot_come_before_the_start()
    {
        Assert.Equal("invalid_validity", CodeOf(() => new EarningRule("R", Terms(from: Today, to: Today.AddDays(-1)), Now)));
    }

    [Fact]
    public void Only_a_draft_can_change()
    {
        var rule = new EarningRule("R", Terms(), Now);
        rule.Update(Terms(multiplier: 3m));
        Assert.Equal(3m, rule.Multiplier);

        rule.Activate([], Today, Now);

        Assert.Equal("rule_not_draft", CodeOf(() => rule.Update(Terms(multiplier: 4m))));
    }

    [Fact]
    public void A_rule_whose_end_has_passed_cannot_be_activated()
    {
        var rule = new EarningRule("R", Terms(from: Today.AddMonths(-2), to: Today.AddDays(-1)), Now);

        Assert.Equal("rule_expired", CodeOf(() => rule.Activate([], Today, Now)));
    }

    [Fact]
    public void Two_active_rules_for_the_same_category_cannot_start_on_the_same_day()
    {
        var existing = Rule(1, "OLD", Grocery, from: Today);
        var clash = WithId(new EarningRule("NEW", Terms(from: Today), Now), 2);
        var later = WithId(new EarningRule("LATER", Terms(from: Today.AddDays(1)), Now), 3);
        var general = WithId(new EarningRule("ALL", Terms(from: Today, category: null), Now), 4);

        Assert.Equal("rule_conflict", CodeOf(() => clash.Activate([existing], Today, Now)));
        later.Activate([existing], Today, Now);
        general.Activate([existing], Today, Now);
        Assert.Equal(RuleStatus.Active, later.Status);
        Assert.Equal(RuleStatus.Active, general.Status);
    }

    [Fact]
    public void Status_changes_follow_draft_active_retired()
    {
        var rule = new EarningRule("R", Terms(), Now);

        Assert.Throws<InvalidStatusTransitionException>(() => rule.Retire(Today));
        rule.Activate([], Today, Now);
        rule.Retire(Today.AddDays(5));

        Assert.Equal((RuleStatus.Retired, Today.AddDays(5)), (rule.Status, rule.RetiredOn));
        Assert.Throws<InvalidStatusTransitionException>(() => rule.Activate([], Today, Now));
        Assert.Empty(rule.AllowedTransitions);
    }

    [Fact]
    public void A_rule_applies_within_its_dates_while_active()
    {
        var rule = new EarningRule("R", Terms(from: Today, to: Today.AddDays(9)), Now);
        Assert.False(rule.AppliesOn(Today));

        rule.Activate([], Today, Now);

        Assert.False(rule.AppliesOn(Today.AddDays(-1)));
        Assert.True(rule.AppliesOn(Today));
        Assert.True(rule.AppliesOn(Today.AddDays(9)));
        Assert.False(rule.AppliesOn(Today.AddDays(10)));
    }

    [Fact]
    public void A_retired_rule_still_applies_to_purchases_made_before_it_retired()
    {
        var rule = Rule(1, "R", Grocery, from: Today.AddMonths(-6));

        rule.Retire(Today);

        Assert.True(rule.AppliesOn(Today.AddDays(-1)));
        Assert.False(rule.AppliesOn(Today));
    }
}

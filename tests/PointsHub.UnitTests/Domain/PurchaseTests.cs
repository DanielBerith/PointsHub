using PointsHub.Domain.Common;
using PointsHub.Domain.Earning;
using PointsHub.Domain.Members;
using PointsHub.Domain.Purchases;
using static PointsHub.UnitTests.TestData;

namespace PointsHub.UnitTests.Domain;

public class PurchaseTests
{
    private static readonly EarningRule[] Rules =
    [
        Rule(1, "STANDARD", null),
        Rule(2, "GROCERY-2X", Grocery, multiplier: 2m),
        Rule(3, "FUEL-NONE", Fuel, multiplier: 0m),
    ];

    private static Purchase Buy(Member? member = null, params (int Category, decimal Amount)[] lines)
    {
        var earnings = EarningCalculator.Calculate(lines.Select(l => new SpendLine(l.Category, l.Amount)).ToList(), Today, Rules, CategoryCodes);
        return WithId(new Purchase(member ?? Member(), "p-1", Today, earnings, CategoryCodes, Today.AddMonths(12), "user1", Now), 10);
    }

    private static PurchaseReturn Return(Purchase purchase, params (int Line, decimal Amount)[] lines) =>
        purchase.RecordReturn(lines.Length == 0 ? null : lines.Select(l => new ReturnLineRequest(l.Line, l.Amount)).ToList(), Today, "Changed mind", Today, "user1", Now);

    [Fact]
    public void A_purchase_keeps_each_lines_points_and_the_rate_that_earned_them()
    {
        var purchase = Buy(null, (Grocery, 120.50m), (Home, 80m), (Fuel, 60m));

        Assert.Equal(("P-1", PurchaseStatus.Recorded, 260.50m, 321), (purchase.Reference, purchase.Status, purchase.TotalAmount, purchase.PointsEarned));
        Assert.Equal(["GROCERY-2X", "STANDARD", "FUEL-NONE"], purchase.Lines.Select(l => l.RuleCode));
        Assert.Equal([2m, 1m, 0m], purchase.Lines.Select(l => l.Multiplier!.Value));
        Assert.Equal([241, 80, 0], purchase.Lines.Select(l => l.Points));
        Assert.Equal(Today.AddMonths(12), purchase.ExpiresOn);
    }

    [Fact]
    public void Earning_points_raises_points_earned_with_the_saved_id()
    {
        var purchase = Buy(null, (Grocery, 100m));

        var earned = Assert.IsType<PointsEarned>(Assert.Single(purchase.DequeueDomainEvents()));

        Assert.Equal(new PointsEarned(10, 1, "M-0001", "P-1", 200, Today.AddMonths(12), Now), earned);
    }

    [Fact]
    public void A_purchase_that_earns_nothing_raises_no_event()
    {
        Assert.False(Buy(null, (Fuel, 50m)).HasDomainEvents);
    }

    [Fact]
    public void Only_an_active_member_can_record_purchases()
    {
        var member = Member();
        member.Suspend(null, Today);

        Assert.Equal("member_suspended", CodeOf(() => Buy(member, (Grocery, 10m))));
    }

    [Fact]
    public void A_purchase_has_from_one_to_fifty_lines_with_valid_amounts()
    {
        Assert.Equal("invalid_lines", CodeOf(() => Buy(null)));
        Assert.Equal("invalid_lines", CodeOf(() => Buy(null, Enumerable.Repeat((Grocery, 1m), 51).ToArray())));
        Assert.Equal("invalid_amount", CodeOf(() => Buy(null, (Grocery, 0.005m))));
        Assert.Equal("invalid_amount", CodeOf(() => Buy(null, (Grocery, 1_000_000.01m))));
    }

    [Fact]
    public void A_line_in_an_unknown_category_is_refused()
    {
        var earnings = EarningCalculator.Calculate([new SpendLine(99, 10m)], Today, Rules, CategoryCodes);

        Assert.Throws<NotFoundException>(() => new Purchase(Member(), "P-1", Today, earnings, CategoryCodes, Today, "user1", Now));
    }

    [Fact]
    public void Returning_without_lines_returns_everything_left()
    {
        var purchase = Buy(null, (Grocery, 100m), (Home, 50m));

        var purchaseReturn = Return(purchase);

        Assert.Equal((150m, 250), (purchaseReturn.Amount, purchaseReturn.PointsReversed));
        Assert.Equal((PurchaseStatus.Returned, 150m, 250, 0), (purchase.Status, purchase.ReturnedAmount, purchase.PointsReversed, purchase.NetPoints));
        Assert.Empty(purchase.AllowedTransitions);
        Assert.Equal("nothing_to_return", CodeOf(() => ReturnCalculator.Calculate(purchase.Lines, purchase.Reference, null)));
    }

    [Fact]
    public void A_partial_return_reverses_what_the_rest_of_the_line_would_not_have_earned()
    {
        var purchase = Buy(null, (Grocery, 333.33m));

        var first = Return(purchase, (1, 33.33m));

        Assert.Equal(66, first.PointsReversed);
        Assert.Equal((PurchaseStatus.PartlyReturned, 300m, 600), (purchase.Status, purchase.Lines[0].RemainingAmount, purchase.Lines[0].NetPoints));
        Assert.Equal([new ReturnedLine(1, "GROCERY", 33.33m, 66)], first.Lines);
    }

    [Fact]
    public void Returning_a_line_in_parts_reverses_exactly_what_it_earned()
    {
        var purchase = Buy(null, (Grocery, 100.01m));

        var reversed = new[] { Return(purchase, (1, 0.33m)), Return(purchase, (1, 0.33m)), Return(purchase) }.Select(r => r.PointsReversed).ToList();

        Assert.Equal(200, purchase.PointsEarned);
        Assert.Equal([1, 1, 198], reversed);
        Assert.Equal(PurchaseStatus.Returned, purchase.Status);
        Assert.Equal(3, purchase.Returns.Count);
    }

    [Fact]
    public void A_line_that_earned_nothing_reverses_nothing()
    {
        var purchase = Buy(null, (Fuel, 40m), (Grocery, 10m));

        Assert.Equal(0, Return(purchase, (1, 40m)).PointsReversed);
        Assert.Equal(PurchaseStatus.PartlyReturned, purchase.Status);
    }

    [Theory]
    [InlineData(1, 120, "return_exceeds_line")]
    [InlineData(3, 1, "unknown_line")]
    [InlineData(1, 0.001, "invalid_amount")]
    public void Returned_amounts_must_fit_the_lines(int line, decimal amount, string code)
    {
        var purchase = Buy(null, (Grocery, 100m), (Home, 50m));

        Assert.Equal(code, CodeOf(() => Return(purchase, (line, amount))));
        Assert.Equal(PurchaseStatus.Recorded, purchase.Status);
    }

    [Fact]
    public void A_line_can_only_be_listed_once()
    {
        var purchase = Buy(null, (Grocery, 100m));

        Assert.Equal("duplicate_return_line", CodeOf(() => Return(purchase, (1, 10m), (1, 10m))));
    }

    [Fact]
    public void A_return_is_dated_between_the_purchase_and_today()
    {
        var purchase = Buy(null, (Grocery, 100m));

        Assert.Equal("return_before_purchase", CodeOf(() => purchase.RecordReturn(null, Today.AddDays(-1), null, Today, "user1", Now)));
        Assert.Equal("return_in_future", CodeOf(() => purchase.RecordReturn(null, Today.AddDays(1), null, Today, "user1", Now)));
    }

    [Fact]
    public void A_fully_returned_purchase_cannot_be_returned_again()
    {
        var purchase = Buy(null, (Grocery, 100m));
        Return(purchase);

        Assert.Throws<InvalidStatusTransitionException>(() => Return(purchase));
    }

    [Fact]
    public void A_return_is_settled_with_the_reversal_of_its_own_points()
    {
        var purchase = Buy(null, (Grocery, 100m));
        var purchaseReturn = Return(purchase, (1, 50m));

        Assert.Throws<ArgumentException>(() => purchaseReturn.Settle(new PointsHub.Domain.Points.ReversalResult(10, 10, 0, 0, 0)));
        purchaseReturn.Settle(new PointsHub.Domain.Points.ReversalResult(100, 20, 30, 40, 10));

        Assert.Equal((20, 30, 40, 10), (purchaseReturn.PointsFromPurchase, purchaseReturn.PointsWrittenOff, purchaseReturn.PointsFromOtherPoints, purchaseReturn.PointsOwed));
    }
}

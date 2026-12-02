using PointsHub.Domain.Redemptions;
using static PointsHub.UnitTests.TestData;

namespace PointsHub.UnitTests.Domain;

public class RedemptionTests
{
    [Fact]
    public void A_redemption_records_the_lots_it_used_and_the_balance_after()
    {
        var (member, account, _) = AccountWith((new DateOnly(2026, 1, 5), 120), (new DateOnly(2026, 2, 5), 500));

        var redemption = Redemption.Redeem(member, account, Settings(), 200, " Reward: Sample Gift 1 ", " till-7 ", Today, "user2", Now);

        Assert.Equal((200, "Reward: Sample Gift 1", "TILL-7", 420, "user2"), (redemption.Points, redemption.Description, redemption.Reference, redemption.BalanceAfter, redemption.RecordedBy));
        Assert.Equal([(1, 120), (2, 80)], redemption.Allocations.Select(a => (a.LotId, a.Points)));
        Assert.Equal("Redeemed: Reward: Sample Gift 1", account.Entries[^1].Description);
    }

    [Theory]
    [InlineData(50, "redemption_below_minimum")]
    [InlineData(155, "redemption_not_in_steps")]
    [InlineData(700, "insufficient_points")]
    public void The_programme_rules_and_the_balance_limit_a_redemption(int points, string code)
    {
        var (member, account, _) = AccountWith((new DateOnly(2026, 1, 5), 620));

        Assert.Equal(code, CodeOf(() => Redemption.Redeem(member, account, Settings(), points, "Gift", null, Today, "user2", Now)));
        Assert.Equal(620, member.AvailablePoints);
    }

    [Fact]
    public void A_redemption_needs_a_description_and_an_active_member()
    {
        var (member, account, _) = AccountWith((new DateOnly(2026, 1, 5), 620));

        Assert.Equal("required", CodeOf(() => Redemption.Redeem(member, account, Settings(), 100, " ", null, Today, "user2", Now)));
        member.Suspend(null, Today);
        Assert.Equal("member_suspended", CodeOf(() => Redemption.Redeem(member, account, Settings(), 100, "Gift", null, Today, "user2", Now)));
    }
}

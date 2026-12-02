using PointsHub.Domain.Tiers;
using static PointsHub.UnitTests.TestData;

namespace PointsHub.UnitTests.Domain;

public class TierTests
{
    [Theory]
    [InlineData(0, "MEMBER")]
    [InlineData(999, "MEMBER")]
    [InlineData(1_000, "SILVER")]
    [InlineData(2_499, "SILVER")]
    [InlineData(2_500, "GOLD")]
    [InlineData(1_000_000, "GOLD")]
    public void A_member_is_in_the_highest_tier_their_points_reach(int points, string tier)
    {
        Assert.Equal(tier, TierLadder.TierFor(points, Tiers()).Code);
    }

    [Theory]
    [InlineData(0, "SILVER", 1_000)]
    [InlineData(1_200, "GOLD", 1_300)]
    [InlineData(2_500, null, 0)]
    public void The_next_tier_is_the_lowest_one_not_yet_reached(int points, string? next, int needed)
    {
        var (tier, pointsNeeded) = TierLadder.NextTier(points, Tiers());

        Assert.Equal((next, needed), (tier?.Code, pointsNeeded));
    }

    [Fact]
    public void Exactly_one_tier_starts_at_zero()
    {
        Assert.Equal("base_tier_required", CodeOf(() => TierLadder.Validate([Tier(1, "SILVER", 1_000)])));
        Assert.Equal("base_tier_required", CodeOf(() => TierLadder.Validate([Tier(1, "A", 0), Tier(2, "B", 0)])));
        TierLadder.Validate(Tiers());
    }

    [Fact]
    public void Tiers_cannot_share_a_threshold()
    {
        var problem = Assert.Throws<PointsHub.Domain.Common.BusinessRuleException>(() => TierLadder.Validate([.. Tiers(), Tier(4, "BRONZE", 1_000)]));

        Assert.Equal("duplicate_threshold", problem.Code);
        Assert.Equal("Tiers BRONZE and SILVER both start at 1,000 points.", problem.Message);
    }

    [Fact]
    public void There_are_at_most_ten_tiers()
    {
        var tiers = Enumerable.Range(0, 11).Select(i => Tier(i + 1, $"T{i}", i * 100)).ToList();

        Assert.Equal("too_many_tiers", CodeOf(() => TierLadder.Validate(tiers)));
        TierLadder.Validate(tiers.Take(10).ToList());
    }

    [Fact]
    public void A_tier_has_a_code_a_name_and_a_threshold_in_range()
    {
        var tier = new TierLevel(" gold ", " Gold ", 2_500);
        tier.Change("Gold plus", 3_000);

        Assert.Equal(("GOLD", "Gold plus", 3_000, false), (tier.Code, tier.Name, tier.MinPoints, tier.IsBase));
        Assert.Equal("out_of_range", CodeOf(() => tier.Change("Gold", -1)));
        Assert.Equal("required", CodeOf(() => tier.Change(" ", 10)));
        Assert.Equal("invalid_code", CodeOf(() => new TierLevel("GOLD 1", "Gold", 10)));
    }
}

using PointsHub.Domain.Settings;
using static PointsHub.UnitTests.TestData;

namespace PointsHub.UnitTests.Domain;

public class SettingsTests
{
    [Fact]
    public void The_defaults_are_a_year_to_use_points_with_a_month_of_notice()
    {
        var settings = ProgramSettings.Default();

        Assert.Equal((12, 30, 100, 10, 90), (settings.ExpiryMonths, settings.ExpiryNoticeDays, settings.MinimumRedemption, settings.RedemptionStep, settings.ClaimWindowDays));
    }

    [Theory]
    [InlineData(0, 30, 100, 10, 20)]
    [InlineData(61, 30, 100, 10, 20)]
    [InlineData(12, -1, 100, 10, 20)]
    [InlineData(12, 91, 100, 10, 20)]
    [InlineData(12, 30, 0, 10, 20)]
    [InlineData(12, 30, 100, 0, 20)]
    [InlineData(12, 30, 100, 10, -1)]
    [InlineData(12, 30, 100, 10, 366)]
    public void Values_out_of_range_are_refused(int months, int notice, int minimum, int step, int window)
    {
        Assert.Equal("out_of_range", CodeOf(() => new ProgramSettings(months, notice, minimum, step, window)));
    }

    [Fact]
    public void The_minimum_redemption_must_be_a_whole_number_of_steps()
    {
        Assert.Equal("minimum_not_in_steps", CodeOf(() => new ProgramSettings(12, 30, 105, 10, 90)));
        Assert.Equal(150, new ProgramSettings(12, 30, 150, 50, 90).MinimumRedemption);
    }

    [Theory]
    [InlineData(1, 28, false)]
    [InlineData(1, 27, true)]
    [InlineData(3, 83, true)]
    [InlineData(3, 84, false)]
    public void The_claim_window_must_end_before_points_could_have_expired(int months, int window, bool allowed)
    {
        if (allowed)
        {
            Assert.Equal(window, new ProgramSettings(months, 10, 100, 10, window).ClaimWindowDays);
        }
        else
        {
            Assert.Equal("claim_window_too_long", CodeOf(() => new ProgramSettings(months, 10, 100, 10, window)));
        }
    }

    [Theory]
    [InlineData("2026-03-16", "2027-03-16")]
    [InlineData("2024-02-29", "2025-02-28")]
    [InlineData("2026-01-31", "2027-01-31")]
    public void Points_expire_the_set_number_of_months_after_they_are_earned(string earned, string expires)
    {
        Assert.Equal(DateOnly.Parse(expires), Settings().ExpiryFor(DateOnly.Parse(earned)));
    }

    [Fact]
    public void A_purchase_can_be_claimed_from_the_last_day_of_the_window_up_to_today()
    {
        var settings = Settings();

        settings.EnsureClaimable(Today, Today);
        settings.EnsureClaimable(Today.AddDays(-90), Today);
        Assert.Equal("purchase_too_old", CodeOf(() => settings.EnsureClaimable(Today.AddDays(-91), Today)));
        Assert.Equal("purchase_in_future", CodeOf(() => settings.EnsureClaimable(Today.AddDays(1), Today)));
    }

    [Theory]
    [InlineData(90, "redemption_below_minimum")]
    [InlineData(105, "redemption_not_in_steps")]
    [InlineData(1_001, "redemption_not_in_steps")]
    public void Redemptions_must_reach_the_minimum_in_whole_steps(int points, string code)
    {
        Assert.Equal(code, CodeOf(() => Settings().EnsureRedeemable(points)));
    }

    [Theory]
    [InlineData(100)]
    [InlineData(110)]
    [InlineData(5_000)]
    public void Redemptions_in_steps_from_the_minimum_are_allowed(int points)
    {
        Settings().EnsureRedeemable(points);
    }
}

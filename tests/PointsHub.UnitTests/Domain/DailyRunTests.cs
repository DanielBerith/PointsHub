using PointsHub.Domain.Jobs;
using PointsHub.Domain.Points;
using static PointsHub.UnitTests.TestData;

namespace PointsHub.UnitTests.Domain;

public class DailyRunTests
{
    [Fact]
    public void The_daily_work_expires_gives_notice_and_then_settles_the_tier()
    {
        var (member, account, _) = AccountWith((Today.AddYears(-1), 400), (Today.AddYears(-1).AddDays(20), 300), (Today.AddMonths(-2), 1_200));

        var result = DailyMaintenance.Apply(member, account, 1_500, Tiers(), Settings(), Today, Now);

        Assert.Equal((1, 400), (result.LotsExpired, result.PointsExpired));
        Assert.Equal([new ExpiryNotice(Today.AddDays(20), 300)], result.Notices);
        Assert.Equal(("MEMBER", "SILVER", true), (result.TierFrom, result.TierTo, result.IsUpgrade));
        Assert.Equal((1_500, "SILVER"), (member.AvailablePoints, member.TierCode));
        Assert.True(result.HasChanges);
    }

    [Fact]
    public void Without_an_account_only_the_tier_is_settled()
    {
        var member = Member();

        var result = DailyMaintenance.Apply(member, null, 0, Tiers(), Settings(), Today, Now);

        Assert.Equal((0, 0, 0, null, null, null), (result.LotsExpired, result.PointsExpired, result.Notices.Count, result.TierFrom, result.TierTo, result.IsUpgrade));
        Assert.False(result.HasChanges);
    }

    [Fact]
    public void A_closed_membership_is_not_maintained()
    {
        var member = Member();
        member.Close(null, Today);

        Assert.Throws<ArgumentException>(() => DailyMaintenance.Apply(member, null, 0, Tiers(), Settings(), Today, Now));
    }

    [Fact]
    public void A_run_adds_up_the_changes_and_keeps_only_members_with_changes()
    {
        var run = new DailyRun(Today, "system", Now);

        run.Add(new MemberDailyResult(1, "M-0001", 2, 300, [new ExpiryNotice(Today.AddDays(5), 40)], "GOLD", "SILVER", false));
        run.Add(new MemberDailyResult(2, "M-0002", 0, 0, [], null, null, null));
        run.Add(new MemberDailyResult(3, "M-0003", 0, 0, [], "MEMBER", "SILVER", true));
        run.Complete(Now.AddSeconds(2));

        Assert.Equal((3, 2, 300, 1, 1, 40, 1, 1), (run.MembersChecked, run.LotsExpired, run.PointsExpired, run.MembersWithExpiry, run.NoticesGiven, run.PointsNoticed, run.Upgrades, run.Downgrades));
        Assert.Equal(["M-0001", "M-0003"], run.Changes.Select(c => c.MemberNumber));
        Assert.Equal(
            "2026-03-16: 3 members checked; 300 points expired from 2 lots of 1 member; 1 expiry notice for 40 points; 1 tier upgrade and 1 downgrade.",
            run.Summary);
        Assert.Throws<InvalidOperationException>(() => run.Add(new MemberDailyResult(4, "M-0004", 0, 0, [], null, null, null)));
    }

    [Theory]
    [InlineData("2026-03-16T01:00:00Z", "02:00", 1)]
    [InlineData("2026-03-16T02:00:00Z", "02:00", 24)]
    [InlineData("2026-03-16T09:00:00Z", "02:00", 17)]
    [InlineData("2026-03-16T23:30:00Z", "00:00", 0.5)]
    public void The_job_runs_next_at_the_set_time_today_or_tomorrow(string now, string runAt, double hours)
    {
        var delay = DailySchedule.DelayUntilNext(DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture), TimeOnly.Parse(runAt, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(TimeSpan.FromHours(hours), delay);
    }
}

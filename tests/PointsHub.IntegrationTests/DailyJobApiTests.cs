using System.Net;
using PointsHub.Application.Jobs;
using PointsHub.Application.Members;
using PointsHub.Application.Tiers;
using PointsHub.Domain.Members;
using PointsHub.Domain.Points;
using PointsHub.IntegrationTests.Infrastructure;
using static PointsHub.IntegrationTests.Infrastructure.TestApi;

namespace PointsHub.IntegrationTests;

public class DailyJobApiTests : IsolatedApiTests<ApiFactory>
{
    private void MoveTo(DateOnly date) => Factory.Time.SetUtcNow(new DateTimeOffset(date.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero));

    [Fact]
    public async Task Points_expire_twelve_months_after_they_were_earned()
    {
        var category = await Api.EarningCategoryAsync();
        var member = await Api.MemberAsync();
        await Api.PurchaseAsync(member.Id, Today.AddDays(-10), (category, 300m));
        await Api.PurchaseAsync(member.Id, Today, (category, 200m));
        await Api.RedeemAsync(member.Id, 100);

        MoveTo(Today.AddDays(-10).AddYears(1).AddDays(-1));
        Assert.Equal(0, (await Api.RunJobAsync()).PointsExpired);

        MoveTo(Today.AddDays(-10).AddYears(1));
        var run = await Api.RunJobAsync();

        Assert.Equal((1, 200, 1), (run.LotsExpired, run.PointsExpired, run.MembersWithExpiry));
        Assert.Equal(200, (await Api.GetMemberAsync(member.Id)).AvailablePoints);
        var expired = (await Api.ListAsync<LedgerEntryDto>($"/api/members/{member.Id}/ledger?type=Expired")).Items.Single();
        Assert.Equal((-200, 200, Today.AddDays(-10).AddYears(1)), (expired.Points, expired.BalanceAfter, expired.OccurredOn));
        Assert.Equal(0, (await Api.RunJobAsync()).PointsExpired);
    }

    [Fact]
    public async Task Notice_is_given_once_when_points_come_within_the_notice_period()
    {
        var category = await Api.EarningCategoryAsync();
        var member = await Api.MemberAsync();
        await Api.PurchaseAsync(member.Id, Today, (category, 300m));

        MoveTo(Today.AddYears(1).AddDays(-31));
        Assert.Equal(0, (await Api.RunJobAsync()).NoticesGiven);
        MoveTo(Today.AddYears(1).AddDays(-30));
        var run = await Api.RunJobAsync();
        MoveTo(Today.AddYears(1).AddDays(-29));
        var next = await Api.RunJobAsync();

        Assert.Equal((1, 300), (run.NoticesGiven, run.PointsNoticed));
        Assert.Equal(0, next.NoticesGiven);
        var notice = Assert.Single(Factory.Events.Received<PointsExpiring>());
        Assert.Equal((member.Id, 300, Today.AddYears(1)), (notice.MemberId, notice.Points, notice.ExpiresOn));
        Assert.Equal(Today.AddYears(1).AddDays(-30), (await Api.ListAsync<PointsLotDto>($"/api/members/{member.Id}/lots")).Items.Single().NoticeSentOn);
    }

    [Fact]
    public async Task Members_drop_a_tier_as_their_points_age_out_of_the_last_twelve_months()
    {
        await Api.Client.PostJsonAsync("/api/tiers", new CreateTierRequest("SILVER", "Silver", 1_000));
        var category = await Api.EarningCategoryAsync();
        var member = await Api.MemberAsync();
        await Api.PurchaseAsync(member.Id, Today.AddDays(-60), (category, 700m));
        await Api.PurchaseAsync(member.Id, Today, (category, 400m));
        Assert.Equal("SILVER", (await Api.GetMemberAsync(member.Id)).TierCode);

        MoveTo(Today.AddDays(-60).AddYears(1).AddDays(-1));
        Assert.Equal(0, (await Api.RunJobAsync()).Downgrades);
        MoveTo(Today.AddDays(-60).AddYears(1));
        var run = await Api.RunJobAsync();

        Assert.Equal(1, run.Downgrades);
        var change = Assert.Single(run.Changes, c => c.MemberId == member.Id);
        Assert.Equal(("SILVER", "MEMBER", false), (change.TierFrom, change.TierTo, change.IsUpgrade));
        var read = await Api.GetMemberAsync(member.Id);
        Assert.Equal(("MEMBER", 400, 600), (read.TierCode, read.EarnedLast12Months, read.PointsToNextTier));
        Assert.Equal(2, Factory.Events.Received<TierChanged>().Count);
    }

    [Fact]
    public async Task Points_past_their_date_are_never_spent_even_before_the_job_runs()
    {
        var category = await Api.EarningCategoryAsync();
        var member = await Api.MemberAsync();
        await Api.PurchaseAsync(member.Id, Today.AddDays(-10), (category, 300m));
        await Api.PurchaseAsync(member.Id, Today, (category, 150m));

        MoveTo(Today.AddDays(-10).AddYears(1));
        var problem = await (await Api.PostRedeemAsync(member.Id, 400)).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("Member " + member.Number + " has 150 points available; 400 points cannot be redeemed.", problem.GetProperty("detail").GetString());
        await Api.RedeemAsync(member.Id, 150);
        var ledger = await Api.ListAsync<LedgerEntryDto>($"/api/members/{member.Id}/ledger");
        Assert.Equal([LedgerEntryType.Redeemed, LedgerEntryType.Expired, LedgerEntryType.Earned, LedgerEntryType.Earned], ledger.Items.Select(e => e.Type));
    }

    [Fact]
    public async Task A_return_after_the_points_expired_writes_them_off()
    {
        var category = await Api.EarningCategoryAsync();
        var member = await Api.MemberAsync();
        var purchase = await Api.PurchaseAsync(member.Id, Today, (category, 300m));
        await Api.RedeemAsync(member.Id, 100);
        MoveTo(Today.AddYears(1).AddDays(3));
        await Api.RunJobAsync();

        var result = await Api.ReturnAsync(purchase.Id, Today.AddYears(1).AddDays(3));

        Assert.Equal((300, 0, 200, 0, 100), (result.Return.PointsReversed, result.Return.PointsFromPurchase, result.Return.PointsWrittenOff, result.Return.PointsFromOtherPoints, result.Return.PointsOwed));
        Assert.Contains("200 points that had already expired", result.Outcome, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Closed_members_are_left_alone_and_suspended_ones_still_expire()
    {
        var category = await Api.EarningCategoryAsync();
        var suspended = await Api.MemberAsync();
        var closed = await Api.MemberAsync();
        await Api.PurchaseAsync(suspended.Id, Today, (category, 100m));
        await Api.Client.PostAsync($"/api/members/{suspended.Id}/suspend", null);
        await Api.Client.PostAsync($"/api/members/{closed.Id}/close", null);
        MoveTo(Today.AddYears(1));

        var run = await Api.RunJobAsync();

        Assert.Equal((1, 100), (run.MembersChecked, run.PointsExpired));
        Assert.Equal((0, MemberStatus.Suspended), ((await Api.GetMemberAsync(suspended.Id)).AvailablePoints, (await Api.GetMemberAsync(suspended.Id)).Status));
    }

    [Fact]
    public async Task Runs_are_recorded_with_who_ran_them_and_can_be_listed()
    {
        var first = await Api.RunJobAsync();
        MoveTo(Today.AddDays(1));
        var second = await Api.As("user9").RunJobAsync();

        var all = await Api.ListAsync<DailyRunDto>("/api/jobs/daily-runs");
        var later = await Api.ListAsync<DailyRunDto>($"/api/jobs/daily-runs?from={Today.AddDays(1):yyyy-MM-dd}");
        var quiet = await Api.ListAsync<DailyRunDto>("/api/jobs/daily-runs?hasChanges=false");
        var read = await Api.Client.GetOkAsync<DailyRunDto>($"/api/jobs/daily-runs/{first.Id}");

        Assert.Equal([second.Id, first.Id], all.Items.Select(r => r.Id));
        Assert.Equal(("user9", Today.AddDays(1)), (second.RunBy, second.RunDate));
        Assert.Equal([second.Id], later.Items.Select(r => r.Id));
        Assert.Equal(2, quiet.TotalCount);
        Assert.Equal(first.Summary, read.Summary);
        Assert.Equal("2026-03-16: 0 members checked; 0 points expired from 0 lots of 0 members; 0 expiry notices for 0 points; 0 tier upgrades and 0 downgrades.", first.Summary);
    }
}

public class ScheduledJobTests : IsolatedApiTests<ScheduledJobApiFactory>
{
    private async Task<IReadOnlyList<DailyRunDto>> WaitForRunsAsync(int count)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var runs = await Api.ListAsync<DailyRunDto>("/api/jobs/daily-runs");
            if (runs.TotalCount >= count)
            {
                return runs.Items;
            }

            await Task.Delay(50);
        }

        throw new TimeoutException($"The job did not run {count} times.");
    }

    [Fact]
    public async Task The_job_runs_on_start_up_and_then_daily_at_the_set_time()
    {
        var startUp = Assert.Single(await WaitForRunsAsync(1));
        Assert.Equal((Today, "system"), (startUp.RunDate, startUp.RunBy));

        // Give the job a moment to start waiting for its next run before the clock moves.
        await Task.Delay(300);
        Factory.Time.Advance(TimeSpan.FromHours(17));
        var runs = await WaitForRunsAsync(2);

        Assert.Equal(Today.AddDays(1), runs[0].RunDate);
        Assert.Equal(new DateTimeOffset(2026, 3, 17, 2, 0, 0, TimeSpan.Zero), runs[0].StartedAt);
    }
}

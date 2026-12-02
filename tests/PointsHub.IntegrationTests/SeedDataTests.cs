using PointsHub.Application.Earning;
using PointsHub.Application.Jobs;
using PointsHub.Application.Members;
using PointsHub.Application.Purchases;
using PointsHub.Application.Redemptions;
using PointsHub.Application.Tiers;
using PointsHub.Domain.Earning;
using PointsHub.Domain.Members;
using PointsHub.Domain.Points;
using PointsHub.Domain.Purchases;
using PointsHub.IntegrationTests.Infrastructure;
using static PointsHub.IntegrationTests.Infrastructure.TestApi;

namespace PointsHub.IntegrationTests;

/// <summary>
/// The sample data, replayed up to the test clock's date of 16 March 2026. Read only, so the tests share one
/// seeded database.
/// </summary>
public class SeedDataTests(SeededApiFactory factory) : IClassFixture<SeededApiFactory>
{
    private readonly TestApi _api = factory.Api();

    private async Task<MemberDto> MemberAsync(string number) =>
        Assert.Single((await _api.ListAsync<MemberDto>($"/api/members?search={number}")).Items);

    [Fact]
    public async Task Members_cover_every_tier_and_status()
    {
        var members = (await _api.ListAsync<MemberDto>("/api/members")).Items;

        Assert.Equal(
            [
                ("M-0001", MemberStatus.Active, "GOLD", 2_430, 3_430),
                ("M-0002", MemberStatus.Active, "MEMBER", 0, 0),
                ("M-0003", MemberStatus.Active, "MEMBER", 420, 420),
                ("M-0004", MemberStatus.Active, "SILVER", 190, 1_490),
                ("M-0005", MemberStatus.Suspended, "MEMBER", 481, 481),
                ("M-0006", MemberStatus.Closed, "MEMBER", 0, 610),
                ("M-0007", MemberStatus.Active, "MEMBER", 0, 0),
                ("M-0008", MemberStatus.Active, "PLATINUM", 5_430, 6_230),
            ],
            members.Select(m => (m.Number, m.Status, m.TierCode, m.AvailablePoints, m.EarnedLast12Months)));
        Assert.All(members, m => Assert.Equal(0, m.OwedPoints));
        Assert.Equal(new DateOnly(2026, 3, 11), members.Single(m => m.Number == "M-0007").JoinedOn);
    }

    [Fact]
    public async Task Every_balance_matches_its_lots_and_its_ledger()
    {
        foreach (var member in (await _api.ListAsync<MemberDto>("/api/members")).Items)
        {
            var lots = await _api.ListAsync<PointsLotDto>($"/api/members/{member.Id}/lots?pageSize=100");
            var ledger = await _api.ListAsync<LedgerEntryDto>($"/api/members/{member.Id}/ledger?pageSize=100");
            Assert.Equal(member.AvailablePoints, lots.Items.Sum(l => l.Remaining));

            var running = 0;
            foreach (var entry in ledger.Items.Reverse())
            {
                running += entry.Points;
                Assert.Equal(running, entry.BalanceAfter);
            }

            Assert.Equal(member.AvailablePoints, running);
        }
    }

    [Fact]
    public async Task Old_points_were_redeemed_first_and_part_of_a_lot_expired()
    {
        var member = await MemberAsync("M-0001");

        var lots = (await _api.ListAsync<PointsLotDto>($"/api/members/{member.Id}/lots")).Items;
        var balance = await _api.BalanceAsync(member.Id);

        Assert.Equal([(450, 0, 150), (420, 0, 0), (600, 20, 0)], lots.Take(3).Select(l => (l.Points, l.Remaining, l.ExpiredPoints)));
        Assert.Equal((1_300, 150), (balance.TotalRedeemed, balance.TotalExpired));
        Assert.Equal((new DateOnly(2026, 6, 8), 20), (member.NextExpiryOn!.Value, member.NextExpiryPoints));
    }

    [Fact]
    public async Task Points_aged_out_and_expired_and_a_late_return_was_written_off()
    {
        var member = await MemberAsync("M-0002");

        var ledger = (await _api.ListAsync<LedgerEntryDto>($"/api/members/{member.Id}/ledger")).Items;
        var returned = Assert.Single((await _api.ListAsync<PurchaseDto>($"/api/purchases?memberId={member.Id}&hasReturns=true")).Items);

        Assert.Equal(
            [(LedgerEntryType.Reversed, 0), (LedgerEntryType.Expired, -200), (LedgerEntryType.Expired, -950), (LedgerEntryType.Earned, 200), (LedgerEntryType.Earned, 950)],
            ledger.Select(e => (e.Type, e.Points)));
        Assert.Equal((450, 450, PurchaseStatus.PartlyReturned), (returned.Returns[0].PointsReversed, returned.Returns[0].PointsWrittenOff, returned.Status));
    }

    [Fact]
    public async Task Points_owed_after_a_return_were_settled_by_later_purchases()
    {
        var member = await MemberAsync("M-0004");

        var balance = await _api.BalanceAsync(member.Id);
        var returns = (await _api.ListAsync<PurchaseDto>($"/api/purchases?memberId={member.Id}&hasReturns=true")).Items.SelectMany(p => p.Returns).OrderBy(r => r.Id).ToList();

        Assert.Equal((860, 950, 190), (balance.TotalSettled, balance.TotalReversed, balance.AvailablePoints));
        Assert.Equal([(900, 40, 860), (50, 50, 0)], returns.Select(r => (r.PointsReversed, r.PointsFromPurchase, r.PointsOwed)));
    }

    [Fact]
    public async Task Points_due_to_expire_soon_were_given_notice_today()
    {
        var member = await MemberAsync("M-0003");

        var lots = (await _api.ListAsync<PointsLotDto>($"/api/members/{member.Id}/lots?expiresBy=2026-04-15")).Items;

        Assert.Equal((new DateOnly(2026, 4, 5), 300), (member.NextExpiryOn!.Value, member.NextExpiryPoints));
        Assert.Equal(Today, Assert.Single(lots).NoticeSentOn);
    }

    [Fact]
    public async Task Fuel_earns_nothing_and_a_late_claim_kept_the_old_home_rate()
    {
        var member = await MemberAsync("M-0008");

        var purchases = (await _api.ListAsync<PurchaseDto>($"/api/purchases?memberId={member.Id}")).Items;
        var late = purchases.Single(p => p.PurchaseDate == new DateOnly(2025, 12, 26));

        Assert.Equal(("HOME-BASE", 900, new DateOnly(2026, 1, 10)), (late.Lines[0].RuleCode, late.PointsEarned, DateOnly.FromDateTime(late.CreatedAt.UtcDateTime)));
        Assert.All(purchases.SelectMany(p => p.Lines).Where(l => l.RuleCode == "FUEL-NONE"), l => Assert.Equal(0, l.Points));
        Assert.Equal(2, purchases.SelectMany(p => p.Lines).Count(l => l.RuleCode == "FUEL-NONE"));
    }

    [Fact]
    public async Task Rules_cover_every_status_and_a_rate_change()
    {
        var rules = (await _api.ListAsync<EarningRuleDto>("/api/earning-rules")).Items;

        Assert.Equal(7, rules.Count);
        Assert.Equal(
            [("FASHION-2X", RuleStatus.Draft), ("HOME-2X", RuleStatus.Active), ("HOME-BASE", RuleStatus.Retired)],
            rules.Where(r => r.Code is "FASHION-2X" or "HOME-2X" or "HOME-BASE").OrderBy(r => r.Code).Select(r => (r.Code, r.Status)));
        Assert.Equal(new DateOnly(2026, 1, 1), rules.Single(r => r.Code == "HOME-BASE").RetiredOn);
        Assert.Null(rules.Single(r => r.Code == "STANDARD").CategoryId);
    }

    [Fact]
    public async Task Tiers_purchases_and_redemptions_are_in_place()
    {
        var tiers = (await _api.ListAsync<TierDto>("/api/tiers")).Items;
        var purchases = await _api.ListAsync<PurchaseDto>("/api/purchases");
        var redemptions = await _api.ListAsync<RedemptionDto>("/api/redemptions");

        Assert.Equal([("MEMBER", 4), ("SILVER", 1), ("GOLD", 1), ("PLATINUM", 1)], tiers.Select(t => (t.Code, t.MemberCount)));
        Assert.Equal(25, purchases.TotalCount);
        Assert.Equal(4, redemptions.TotalCount);
    }

    [Fact]
    public async Task The_daily_job_ran_each_month_and_today()
    {
        var runs = (await _api.ListAsync<DailyRunDto>("/api/jobs/daily-runs?pageSize=50")).Items;

        Assert.Equal(15, runs.Count);
        Assert.Equal((Today, new DateOnly(2025, 2, 1)), (runs[0].RunDate, runs[^1].RunDate));
        Assert.All(runs, r => Assert.Equal("system", r.RunBy));
        Assert.Equal(1, runs.Single(r => r.RunDate == new DateOnly(2026, 2, 1)).Downgrades);
        Assert.Equal((1, 300), (runs[0].NoticesGiven, runs[0].PointsNoticed));
    }
}

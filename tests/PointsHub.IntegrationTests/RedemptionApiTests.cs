using System.Net;
using PointsHub.Application.Members;
using PointsHub.Application.Redemptions;
using PointsHub.Domain.Points;
using PointsHub.IntegrationTests.Infrastructure;
using static PointsHub.IntegrationTests.Infrastructure.TestApi;

namespace PointsHub.IntegrationTests;

public class RedemptionApiTests(ApiFactory factory) : IClassFixture<ApiFactory>, IAsyncLifetime
{
    private readonly TestApi _api = factory.Api("user2");

    public Task InitializeAsync() => _api.EnsureStandardTiersAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<(int Member, List<int> Lots)> MemberWithLotsAsync(params (int DaysAgo, decimal Amount)[] purchases)
    {
        var category = await _api.EarningCategoryAsync();
        var member = await _api.MemberAsync();
        foreach (var (daysAgo, amount) in purchases)
        {
            await _api.PurchaseAsync(member.Id, Today.AddDays(-daysAgo), (category, amount));
        }

        var lots = await _api.ListAsync<PointsLotDto>($"/api/members/{member.Id}/lots");
        return (member.Id, lots.Items.Select(l => l.Id).ToList());
    }

    [Fact]
    public async Task A_redemption_uses_the_oldest_points_first()
    {
        var (member, lots) = await MemberWithLotsAsync((10, 200m), (40, 150m), (5, 300m));

        var redemption = await _api.RedeemAsync(member, 400, UniqueCode("till-"));

        Assert.Equal([(lots[0], 150), (lots[1], 200), (lots[2], 50)], redemption.Allocations.Select(a => (a.LotId, a.Points)));
        Assert.Equal((400, 250, "user2", Today), (redemption.Points, redemption.BalanceAfter, redemption.RecordedBy, redemption.RedeemedOn));
        Assert.Equal(redemption.Reference, redemption.Reference!.ToUpperInvariant());
        var entry = (await _api.ListAsync<LedgerEntryDto>($"/api/members/{member}/ledger?type=Redeemed")).Items.Single();
        Assert.Equal((-400, 250, "Redeemed: Reward: Sample Gift 1"), (entry.Points, entry.BalanceAfter, entry.Description));
    }

    [Fact]
    public async Task Redeeming_does_not_change_the_tier()
    {
        var (member, _) = await MemberWithLotsAsync((3, 1_200m));

        await _api.RedeemAsync(member, 1_200);

        var read = await _api.GetMemberAsync(member);
        Assert.Equal(("SILVER", 0, 1_200), (read.TierCode, read.AvailablePoints, read.EarnedLast12Months));
    }

    [Theory]
    [InlineData(510, "insufficient_points")]
    [InlineData(90, "redemption_below_minimum")]
    [InlineData(125, "redemption_not_in_steps")]
    public async Task Redemptions_follow_the_programme_rules_and_the_balance(int points, string code)
    {
        var (member, _) = await MemberWithLotsAsync((3, 500m));

        var problem = await (await _api.PostRedeemAsync(member, points)).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal(code, problem.Code());
        Assert.Equal(500, (await _api.GetMemberAsync(member)).AvailablePoints);
    }

    [Fact]
    public async Task A_suspended_member_cannot_redeem()
    {
        var (member, _) = await MemberWithLotsAsync((3, 500m));
        await _api.Client.PostAsync($"/api/members/{member}/suspend", null);

        var problem = await (await _api.PostRedeemAsync(member, 100)).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("member_suspended", problem.Code());
    }

    [Fact]
    public async Task A_reference_is_redeemed_once()
    {
        var (member, _) = await MemberWithLotsAsync((3, 500m));
        var reference = UniqueCode("TILL-");
        await _api.RedeemAsync(member, 100, reference);

        await (await _api.PostRedeemAsync(member, 100, reference)).ProblemAsync(HttpStatusCode.Conflict);

        Assert.Equal(400, (await _api.GetMemberAsync(member)).AvailablePoints);
    }

    [Fact]
    public async Task Redemptions_are_listed_newest_first_and_filtered()
    {
        var (member, _) = await MemberWithLotsAsync((3, 900m));
        var first = await _api.RedeemAsync(member, 100);
        var second = await _api.RedeemAsync(member, 200, UniqueCode("TILL-"));

        var all = await _api.ListAsync<RedemptionDto>($"/api/redemptions?memberId={member}");
        var searched = await _api.ListAsync<RedemptionDto>($"/api/redemptions?search={second.Reference}");
        var none = await _api.ListAsync<RedemptionDto>($"/api/redemptions?memberId={member}&to={Today.AddDays(-1):yyyy-MM-dd}");

        Assert.Equal([second.Id, first.Id], all.Items.Select(r => r.Id));
        Assert.Equal([second.Id], searched.Items.Select(r => r.Id));
        Assert.Empty(none.Items);
        Assert.Equal(first.Id, (await _api.Client.GetOkAsync<RedemptionDto>($"/api/redemptions/{first.Id}")).Id);
    }

    [Fact]
    public async Task Unknown_members_are_not_found_and_invalid_requests_are_field_errors()
    {
        await (await _api.PostRedeemAsync(99_999, 100)).ProblemAsync(HttpStatusCode.NotFound);

        var problem = await (await _api.Client.PostJsonAsync("/api/redemptions", new CreateRedemptionRequest(null, -5, null, null))).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal(["Required."], problem.FieldErrors("memberId"));
        Assert.Equal(["Must be between 1 and 1000000."], problem.FieldErrors("points"));
        Assert.Equal(["Required."], problem.FieldErrors("description"));
    }

    [Fact]
    public async Task Balances_and_ledgers_agree_after_mixed_activity()
    {
        var (member, _) = await MemberWithLotsAsync((30, 250m), (20, 400m), (2, 120m));
        await _api.RedeemAsync(member, 300);
        await _api.RedeemAsync(member, 200);

        var ledger = await _api.ListAsync<LedgerEntryDto>($"/api/members/{member}/ledger");
        var lots = await _api.ListAsync<PointsLotDto>($"/api/members/{member}/lots");

        var running = 0;
        foreach (var entry in ledger.Items.Reverse())
        {
            running += entry.Points;
            Assert.Equal(running, entry.BalanceAfter);
        }

        Assert.Equal(270, running);
        Assert.Equal(270, lots.Items.Sum(l => l.Remaining));
        Assert.Equal(LedgerEntryType.Redeemed, ledger.Items[0].Type);
    }
}

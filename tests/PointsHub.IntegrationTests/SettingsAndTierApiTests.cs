using System.Net;
using PointsHub.Application.Members;
using PointsHub.Application.Settings;
using PointsHub.Application.Tiers;
using PointsHub.Domain.Members;
using PointsHub.IntegrationTests.Infrastructure;
using static PointsHub.IntegrationTests.Infrastructure.TestApi;

namespace PointsHub.IntegrationTests;

public class SettingsApiTests : IsolatedApiTests<ApiFactory>
{
    [Fact]
    public async Task Changed_settings_apply_to_points_earned_and_redeemed_from_then_on()
    {
        var category = await Api.EarningCategoryAsync();
        var member = await Api.MemberAsync();
        var before = await Api.PurchaseAsync(member.Id, Today, (category, 500m));

        var settings = await (await Api.Client.PutJsonAsync("/api/settings", new UpdateSettingsRequest(6, 14, 200, 50, 30))).ReadAsync<SettingsDto>();
        var after = await Api.PurchaseAsync(member.Id, Today, (category, 500m));

        Assert.Equal((Today.AddMonths(6), Today.AddDays(-30)), (settings.PointsEarnedTodayExpireOn, settings.OldestClaimableDate));
        Assert.Equal((Today.AddMonths(12), Today.AddMonths(6)), (before.ExpiresOn, after.ExpiresOn));
        Assert.Equal("redemption_below_minimum", (await (await Api.PostRedeemAsync(member.Id, 150)).ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        Assert.Equal("redemption_not_in_steps", (await (await Api.PostRedeemAsync(member.Id, 220)).ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        Assert.Equal("purchase_too_old", (await (await Api.PostPurchaseAsync(member.Id, Today.AddDays(-31), (category, 5m))).ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        await Api.RedeemAsync(member.Id, 250);
    }

    [Theory]
    [InlineData(12, 30, 105, 10, 90, "minimum_not_in_steps")]
    [InlineData(2, 30, 100, 10, 56, "claim_window_too_long")]
    public async Task Inconsistent_settings_are_refused(int months, int notice, int minimum, int step, int window, string code)
    {
        var problem = await (await Api.Client.PutJsonAsync("/api/settings", new UpdateSettingsRequest(months, notice, minimum, step, window)))
            .ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal(code, problem.Code());
        Assert.Equal(12, (await Api.Client.GetOkAsync<SettingsDto>("/api/settings")).ExpiryMonths);
    }

    [Fact]
    public async Task Missing_or_out_of_range_settings_are_field_errors()
    {
        var problem = await (await Api.Client.PutJsonAsync("/api/settings", new UpdateSettingsRequest(null, 120, 100, 10, 90))).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal(["Required."], problem.FieldErrors("expiryMonths"));
        Assert.Equal(["Must be between 0 and 90."], problem.FieldErrors("expiryNoticeDays"));
    }
}

public class TierApiTests : IsolatedApiTests<ApiFactory>
{
    private async Task<(MemberDto Member, int Points)> MemberWithPointsAsync(int category, decimal amount)
    {
        var member = await Api.MemberAsync();
        await Api.PurchaseAsync(member.Id, Today, (category, amount));
        return (await Api.GetMemberAsync(member.Id), (int)amount);
    }

    [Fact]
    public async Task Only_the_base_tier_exists_at_the_start()
    {
        var tiers = await Api.ListAsync<TierDto>("/api/tiers");

        Assert.Equal([new TierDto(1, "MEMBER", "Member", 0, true, 0)], tiers.Items);
    }

    [Fact]
    public async Task A_new_tier_moves_members_who_reach_it_at_once()
    {
        var category = await Api.EarningCategoryAsync();
        var (rich, _) = await MemberWithPointsAsync(category, 1_500m);
        await MemberWithPointsAsync(category, 400m);

        var created = await (await Api.Client.PostJsonAsync("/api/tiers", new CreateTierRequest("silver", "Silver", 1_000))).ReadAsync<TierChangeDto>(HttpStatusCode.Created);

        Assert.Equal((1, "SILVER", 1, false), (created.MembersMoved, created.Tier.Code, created.Tier.MemberCount, created.Tier.IsBase));
        Assert.Equal("SILVER", (await Api.GetMemberAsync(rich.Id)).TierCode);
        Assert.Single(Factory.Events.Received<TierChanged>());
    }

    [Fact]
    public async Task Raising_a_threshold_moves_members_down()
    {
        var category = await Api.EarningCategoryAsync();
        var silver = await (await Api.Client.PostJsonAsync("/api/tiers", new CreateTierRequest("SILVER", "Silver", 1_000))).ReadAsync<TierChangeDto>(HttpStatusCode.Created);
        var (member, _) = await MemberWithPointsAsync(category, 1_500m);
        Assert.Equal("SILVER", member.TierCode);

        var changed = await (await Api.Client.PutJsonAsync($"/api/tiers/{silver.Tier.Id}", new UpdateTierRequest("Silver", 2_000))).ReadAsync<TierChangeDto>();

        Assert.Equal((1, 0, 2_000), (changed.MembersMoved, changed.Tier.MemberCount, changed.Tier.MinPoints));
        var read = await Api.GetMemberAsync(member.Id);
        Assert.Equal(("MEMBER", "SILVER", 500), (read.TierCode, read.NextTierCode, read.PointsToNextTier));
        Assert.False(Factory.Events.Received<TierChanged>()[^1].IsUpgrade);
    }

    [Fact]
    public async Task Deleting_a_tier_moves_its_members_including_closed_ones()
    {
        var category = await Api.EarningCategoryAsync();
        var silver = await (await Api.Client.PostJsonAsync("/api/tiers", new CreateTierRequest("SILVER", "Silver", 1_000))).ReadAsync<TierChangeDto>(HttpStatusCode.Created);
        await Api.Client.PostJsonAsync("/api/tiers", new CreateTierRequest("GOLD", "Gold", 2_000));
        var (active, _) = await MemberWithPointsAsync(category, 1_200m);
        var (closed, _) = await MemberWithPointsAsync(category, 1_300m);
        await Api.Client.PostAsync($"/api/members/{closed.Id}/close", null);

        var response = await Api.Client.DeleteAsync($"/api/tiers/{silver.Tier.Id}");

        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
        Assert.Equal("MEMBER", (await Api.GetMemberAsync(active.Id)).TierCode);
        var closedNow = await Api.GetMemberAsync(closed.Id);
        Assert.Equal(("MEMBER", MemberStatus.Closed), (closedNow.TierCode, closedNow.Status));
        Assert.DoesNotContain(Factory.Events.Received<TierChanged>(), e => e.MemberId == closed.Id && e.ToTier == "MEMBER");
        await (await Api.Client.GetAsync($"/api/tiers/{silver.Tier.Id}")).ProblemAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_base_tier_stays_and_thresholds_are_unique()
    {
        Assert.Equal("base_tier_required", (await (await Api.Client.DeleteAsync("/api/tiers/1")).ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        Assert.Equal("base_tier_required", (await (await Api.Client.PutJsonAsync("/api/tiers/1", new UpdateTierRequest("Member", 10))).ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        await Api.Client.PostJsonAsync("/api/tiers", new CreateTierRequest("SILVER", "Silver", 1_000));
        Assert.Equal("duplicate_threshold", (await (await Api.Client.PostJsonAsync("/api/tiers", new CreateTierRequest("BRONZE", "Bronze", 1_000))).ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        await (await Api.Client.PostJsonAsync("/api/tiers", new CreateTierRequest("SILVER", "Silver again", 1_500))).ProblemAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Tiers_are_listed_by_threshold_with_their_member_counts()
    {
        var category = await Api.EarningCategoryAsync();
        await Api.Client.PostJsonAsync("/api/tiers", new CreateTierRequest("GOLD", "Gold", 2_500));
        await Api.Client.PostJsonAsync("/api/tiers", new CreateTierRequest("SILVER", "Silver", 1_000));
        await MemberWithPointsAsync(category, 3_000m);
        await MemberWithPointsAsync(category, 10m);
        await MemberWithPointsAsync(category, 20m);

        var tiers = await Api.ListAsync<TierDto>("/api/tiers");
        var searched = await Api.ListAsync<TierDto>("/api/tiers?search=gol");

        Assert.Equal([("MEMBER", 2), ("SILVER", 0), ("GOLD", 1)], tiers.Items.Select(t => (t.Code, t.MemberCount)));
        Assert.Equal("GOLD", Assert.Single(searched.Items).Code);
    }
}

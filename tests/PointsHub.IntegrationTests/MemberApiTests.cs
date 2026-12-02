using System.Net;
using PointsHub.Application.Members;
using PointsHub.Domain.Members;
using PointsHub.Domain.Points;
using PointsHub.IntegrationTests.Infrastructure;
using static PointsHub.IntegrationTests.Infrastructure.TestApi;

namespace PointsHub.IntegrationTests;

public class MemberApiTests(ApiFactory factory) : IClassFixture<ApiFactory>, IAsyncLifetime
{
    private readonly TestApi _api = factory.Api();

    public Task InitializeAsync() => _api.EnsureStandardTiersAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task A_new_member_starts_in_the_base_tier_with_no_points()
    {
        var number = UniqueCode("m-");

        var member = await (await _api.PostMemberAsync(number)).ReadAsync<MemberDto>(HttpStatusCode.Created);

        Assert.Equal((number.ToUpperInvariant(), MemberStatus.Active, "MEMBER", "Member", Today), (member.Number, member.Status, member.TierCode, member.TierName, member.JoinedOn));
        Assert.Equal((0, 0, 0, "SILVER", 1_000), (member.AvailablePoints, member.OwedPoints, member.EarnedLast12Months, member.NextTierCode, member.PointsToNextTier));
        Assert.Null(member.NextExpiryOn);
    }

    [Fact]
    public async Task A_member_number_is_used_once()
    {
        var member = await _api.MemberAsync();

        await (await _api.PostMemberAsync(member.Number)).ProblemAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task A_member_can_be_renamed()
    {
        var member = await _api.MemberAsync();

        var renamed = await (await _api.Client.PutJsonAsync($"/api/members/{member.Id}", new RenameMemberRequest("Member 002"))).ReadAsync<MemberDto>();

        Assert.Equal("Member 002", renamed.Name);
    }

    [Fact]
    public async Task A_suspended_member_can_be_reactivated()
    {
        var member = await _api.MemberAsync();

        var suspended = await (await _api.Client.PostJsonAsync($"/api/members/{member.Id}/suspend", new MemberStatusRequest("Card reported lost"))).ReadAsync<MemberDto>();
        Assert.Equal((MemberStatus.Suspended, "Card reported lost", Today), (suspended.Status, suspended.StatusReason, suspended.StatusChangedOn));

        var reactivated = await (await _api.Client.PostAsync($"/api/members/{member.Id}/reactivate", null)).ReadAsync<MemberDto>();
        Assert.Equal((MemberStatus.Active, null), (reactivated.Status, reactivated.StatusReason));
    }

    [Fact]
    public async Task Closing_forfeits_the_points_left_and_is_final()
    {
        var member = await _api.MemberAsync();
        var category = await _api.EarningCategoryAsync();
        await _api.PurchaseAsync(member.Id, Today, (category, 250m));

        var closed = await (await _api.Client.PostJsonAsync($"/api/members/{member.Id}/close", new MemberStatusRequest("Moved away"))).ReadAsync<CloseResultDto>();

        Assert.Equal((MemberStatus.Closed, 0, 250, 0), (closed.Member.Status, closed.Member.AvailablePoints, closed.PointsForfeited, closed.OwedPointsWrittenOff));
        Assert.Null(closed.Member.NextTierCode);
        var forfeit = (await _api.ListAsync<LedgerEntryDto>($"/api/members/{member.Id}/ledger?type=Forfeited")).Items.Single();
        Assert.Equal((-250, "250 points forfeited: membership closed (Moved away)"), (forfeit.Points, forfeit.Description));
        var problem = await (await _api.Client.PostAsync($"/api/members/{member.Id}/reactivate", null)).ProblemAsync(HttpStatusCode.Conflict);
        Assert.Equal("invalid_status_transition", problem.Code());
    }

    [Fact]
    public async Task Reactivating_an_active_member_is_a_conflict()
    {
        var member = await _api.MemberAsync();

        var problem = await (await _api.Client.PostAsync($"/api/members/{member.Id}/reactivate", null)).ProblemAsync(HttpStatusCode.Conflict);

        Assert.Equal("Member cannot move from Active to Active.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Members_are_filtered_by_status_points_and_owed_points()
    {
        var category = await _api.EarningCategoryAsync();
        var rich = await _api.MemberAsync();
        await _api.PurchaseAsync(rich.Id, Today, (category, 987_654m));
        var suspended = await _api.MemberAsync();
        await _api.Client.PostAsync($"/api/members/{suspended.Id}/suspend", null);

        var wealthy = await _api.ListAsync<MemberDto>("/api/members?minPoints=987654");
        var suspendedOnes = await _api.ListAsync<MemberDto>("/api/members?status=Suspended&pageSize=100");
        var owing = await _api.ListAsync<MemberDto>("/api/members?hasOwedPoints=true&pageSize=100");
        var byNumber = await _api.ListAsync<MemberDto>($"/api/members?search={rich.Number}");

        Assert.Equal([rich.Id], wealthy.Items.Select(m => m.Id));
        Assert.Contains(suspendedOnes.Items, m => m.Id == suspended.Id);
        Assert.All(suspendedOnes.Items, m => Assert.Equal(MemberStatus.Suspended, m.Status));
        Assert.All(owing.Items, m => Assert.True(m.OwedPoints > 0));
        Assert.Equal([rich.Id], byNumber.Items.Select(m => m.Id));
    }

    [Fact]
    public async Task Members_are_filtered_by_tier_and_listed_in_pages()
    {
        var category = await _api.EarningCategoryAsync();
        var gold = await _api.MemberAsync();
        await _api.PurchaseAsync(gold.Id, Today, (category, 2_500m));

        var golds = await _api.ListAsync<MemberDto>($"/api/members?tierId={(await _api.GetMemberAsync(gold.Id)).TierId}&pageSize=100");
        var page = await _api.ListAsync<MemberDto>("/api/members?page=1&pageSize=1");

        Assert.Contains(golds.Items, m => m.Id == gold.Id);
        Assert.All(golds.Items, m => Assert.Equal("GOLD", m.TierCode));
        Assert.Single(page.Items);
        Assert.True(page.TotalCount >= 1);
    }

    [Fact]
    public async Task The_balance_shows_totals_and_points_due_to_expire_by_date()
    {
        var category = await _api.EarningCategoryAsync();
        var member = await _api.MemberAsync();
        await _api.PurchaseAsync(member.Id, Today.AddDays(-20), (category, 300m));
        await _api.PurchaseAsync(member.Id, Today.AddDays(-5), (category, 200m));
        await _api.RedeemAsync(member.Id, 350);

        var balance = await _api.BalanceAsync(member.Id);

        Assert.Equal((150, 0, 500, 500, 350), (balance.AvailablePoints, balance.OwedPoints, balance.EarnedLast12Months, balance.TotalEarned, balance.TotalRedeemed));
        Assert.Equal([new ExpiringPointsDto(Today.AddDays(-5).AddYears(1), 150)], balance.Expiring);
        var read = await _api.GetMemberAsync(member.Id);
        Assert.Equal((Today.AddDays(-5).AddYears(1), 150), (read.NextExpiryOn!.Value, read.NextExpiryPoints));
    }

    [Fact]
    public async Task The_ledger_lists_every_movement_newest_first_with_filters()
    {
        var category = await _api.EarningCategoryAsync();
        var member = await _api.MemberAsync();
        var purchase = await _api.PurchaseAsync(member.Id, Today.AddDays(-3), (category, 400m));
        await _api.RedeemAsync(member.Id, 100, UniqueCode("TILL-"));

        var ledger = await _api.ListAsync<LedgerEntryDto>($"/api/members/{member.Id}/ledger");
        var earned = await _api.ListAsync<LedgerEntryDto>($"/api/members/{member.Id}/ledger?type=Earned");
        var dated = await _api.ListAsync<LedgerEntryDto>($"/api/members/{member.Id}/ledger?from={Today:yyyy-MM-dd}");
        var byReference = await _api.ListAsync<LedgerEntryDto>($"/api/members/{member.Id}/ledger?reference={purchase.Reference.ToLowerInvariant()}");

        Assert.Equal([(LedgerEntryType.Redeemed, -100, 300), (LedgerEntryType.Earned, 400, 400)], ledger.Items.Select(e => (e.Type, e.Points, e.BalanceAfter)));
        Assert.Equal(Today.AddDays(-3), Assert.Single(earned.Items).OccurredOn);
        Assert.Equal(LedgerEntryType.Redeemed, Assert.Single(dated.Items).Type);
        Assert.Equal(LedgerEntryType.Earned, Assert.Single(byReference.Items).Type);
    }

    [Fact]
    public async Task Lots_are_listed_oldest_first_and_filtered_by_whether_points_are_left()
    {
        var category = await _api.EarningCategoryAsync();
        var member = await _api.MemberAsync();
        var first = await _api.PurchaseAsync(member.Id, Today.AddDays(-30), (category, 100m));
        var second = await _api.PurchaseAsync(member.Id, Today.AddDays(-10), (category, 200m));
        await _api.RedeemAsync(member.Id, 100);

        var lots = await _api.ListAsync<PointsLotDto>($"/api/members/{member.Id}/lots");
        var open = await _api.ListAsync<PointsLotDto>($"/api/members/{member.Id}/lots?open=true");
        var soon = await _api.ListAsync<PointsLotDto>($"/api/members/{member.Id}/lots?expiresBy={Today.AddDays(-30).AddYears(1):yyyy-MM-dd}");

        Assert.Equal([(first.Id, 0), (second.Id, 200)], lots.Items.Select(l => (l.PurchaseId!.Value, l.Remaining)));
        Assert.Equal([second.Id], open.Items.Select(l => l.PurchaseId!.Value));
        Assert.Equal([first.Id], soon.Items.Select(l => l.PurchaseId!.Value));
    }

    [Theory]
    [InlineData("/api/members/99999/ledger")]
    [InlineData("/api/members/99999/lots")]
    [InlineData("/api/members/99999/balance")]
    public async Task The_views_of_an_unknown_member_are_not_found(string url)
    {
        await (await _api.Client.GetAsync(url)).ProblemAsync(HttpStatusCode.NotFound);
    }
}

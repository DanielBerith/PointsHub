using System.Net;
using PointsHub.Application.Members;
using PointsHub.IntegrationTests.Infrastructure;
using static PointsHub.IntegrationTests.Infrastructure.TestApi;

namespace PointsHub.IntegrationTests;

public class ConcurrencyTests : IsolatedApiTests<ApiFactory>
{
    [Fact]
    public async Task Redemptions_at_the_same_moment_cannot_spend_the_same_points()
    {
        var category = await Api.EarningCategoryAsync();
        var member = await Api.MemberAsync();
        await Api.PurchaseAsync(member.Id, Today, (category, 500m));

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Api.As($"user{i}").PostRedeemAsync(member.Id, 200)));

        Assert.Equal(2, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(6, responses.Count(r => r.StatusCode == HttpStatusCode.UnprocessableEntity));
        var balance = await Api.BalanceAsync(member.Id);
        Assert.Equal((100, 400), (balance.AvailablePoints, balance.TotalRedeemed));
    }

    [Fact]
    public async Task The_same_purchase_sent_at_once_is_recorded_once()
    {
        var category = await Api.EarningCategoryAsync();
        var member = await Api.MemberAsync();
        var request = PurchaseRequest(member.Id, Today, (category, 100m));

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => Api.As($"user{i}").Client.PostJsonAsync("/api/purchases", request)));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Equal(5, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.Equal(100, (await Api.GetMemberAsync(member.Id)).AvailablePoints);
    }

    [Fact]
    public async Task Returns_of_the_same_purchase_at_once_cannot_return_more_than_was_bought()
    {
        var category = await Api.EarningCategoryAsync();
        var member = await Api.MemberAsync();
        var purchase = await Api.PurchaseAsync(member.Id, Today, (category, 100m));

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(i => Api.As($"user{i}").PostReturnAsync(purchase.Id, Today, (1, 40m))));

        Assert.Equal(2, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(3, responses.Count(r => r.StatusCode == HttpStatusCode.UnprocessableEntity));
        Assert.Equal(20, (await Api.GetMemberAsync(member.Id)).AvailablePoints);
    }

    [Fact]
    public async Task Purchases_redemptions_and_the_daily_job_together_keep_the_ledger_whole()
    {
        var category = await Api.EarningCategoryAsync();
        var member = await Api.MemberAsync();
        await Api.PurchaseAsync(member.Id, Today.AddDays(-5), (category, 1_000m));

        var work = new List<Task<HttpResponseMessage>>();
        for (var i = 0; i < 4; i++)
        {
            work.Add(Api.As($"user{i}").PostPurchaseAsync(member.Id, Today, (category, 50m)));
            work.Add(Api.As($"user{i}").PostRedeemAsync(member.Id, 100));
            work.Add(Api.As($"user{i}").Client.PostAsync("/api/jobs/daily-runs", null));
        }

        var responses = await Task.WhenAll(work);

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        var ledger = await Api.ListAsync<LedgerEntryDto>($"/api/members/{member.Id}/ledger?pageSize=100");
        var lots = await Api.ListAsync<PointsLotDto>($"/api/members/{member.Id}/lots");
        Assert.Equal(800, ledger.Items[0].BalanceAfter);
        Assert.Equal(800, lots.Items.Sum(l => l.Remaining));
        Assert.Equal(800, (await Api.GetMemberAsync(member.Id)).AvailablePoints);
        Assert.Equal(Enumerable.Range(1, 9).Reverse(), ledger.Items.Select(e => e.Id - ledger.Items[^1].Id + 1));
    }
}

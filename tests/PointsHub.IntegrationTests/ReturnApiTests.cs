using System.Net;
using PointsHub.Application.Members;
using PointsHub.Application.Purchases;
using PointsHub.Domain.Members;
using PointsHub.Domain.Points;
using PointsHub.Domain.Purchases;
using PointsHub.IntegrationTests.Infrastructure;
using static PointsHub.IntegrationTests.Infrastructure.TestApi;

namespace PointsHub.IntegrationTests;

public class ReturnApiTests(ApiFactory factory) : IClassFixture<ApiFactory>, IAsyncLifetime
{
    private readonly TestApi _api = factory.Api();

    public Task InitializeAsync() => _api.EnsureStandardTiersAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task A_partial_return_takes_back_unused_points_from_the_purchase()
    {
        var category = await _api.EarningCategoryAsync(multiplier: 2m);
        var member = await _api.MemberAsync();
        var purchase = await _api.PurchaseAsync(member.Id, Today.AddDays(-3), (category, 333.33m), (category, 50m));

        var result = await _api.ReturnAsync(purchase.Id, Today, (1, 33.33m));

        Assert.Equal((PurchaseStatus.PartlyReturned, 66, 66, 0, 0), (result.Purchase.Status, result.Return.PointsReversed, result.Return.PointsFromPurchase, result.Return.PointsOwed, result.OwedPoints));
        Assert.Equal(700, result.AvailablePoints);
        Assert.Equal("33.33 returned on purchase " + purchase.Reference + " reverses 66 points: 66 points still unused from the purchase. Balance 700 points, tier MEMBER.", result.Outcome);
        Assert.Equal([new ReturnedLineDto(1, result.Purchase.Lines[0].CategoryCode, 33.33m, 66)], result.Return.Lines);
    }

    [Fact]
    public async Task Returning_without_lines_returns_everything_left()
    {
        var category = await _api.EarningCategoryAsync();
        var member = await _api.MemberAsync();
        var purchase = await _api.PurchaseAsync(member.Id, Today.AddDays(-3), (category, 100m), (category, 60m));
        await _api.ReturnAsync(purchase.Id, Today.AddDays(-1), (2, 10m));

        var result = await _api.ReturnAsync(purchase.Id, Today);

        Assert.Equal((PurchaseStatus.Returned, 150m, 150, 160m, 160, 0), (result.Purchase.Status, result.Return.Amount, result.Return.PointsReversed, result.Purchase.ReturnedAmount, result.Purchase.PointsReversed, result.Purchase.NetPoints));
        Assert.Equal(2, result.Purchase.Returns.Count);
        Assert.Empty(result.Purchase.AllowedTransitions);
        Assert.Equal(0, result.AvailablePoints);
    }

    [Fact]
    public async Task Points_already_spent_are_owed_and_settled_from_the_next_purchase()
    {
        var category = await _api.EarningCategoryAsync();
        var member = await _api.MemberAsync();
        var purchase = await _api.PurchaseAsync(member.Id, Today.AddDays(-10), (category, 500m));
        await _api.RedeemAsync(member.Id, 450);

        var result = await _api.ReturnAsync(purchase.Id, Today);

        Assert.Equal((500, 50, 0, 450), (result.Return.PointsReversed, result.Return.PointsFromPurchase, result.Return.PointsFromOtherPoints, result.Return.PointsOwed));
        Assert.Equal((0, 450), (result.AvailablePoints, result.OwedPoints));
        Assert.Contains("450 points had been spent and are owed, to be settled from the next points earned", result.Outcome, StringComparison.Ordinal);

        await _api.PurchaseAsync(member.Id, Today, (category, 600m));

        var balance = await _api.BalanceAsync(member.Id);
        Assert.Equal((150, 0, 450), (balance.AvailablePoints, balance.OwedPoints, balance.TotalSettled));
        var ledger = await _api.ListAsync<LedgerEntryDto>($"/api/members/{member.Id}/ledger");
        Assert.Equal(
            [LedgerEntryType.Settled, LedgerEntryType.Earned, LedgerEntryType.Reversed, LedgerEntryType.Redeemed, LedgerEntryType.Earned],
            ledger.Items.Select(e => e.Type));
    }

    [Fact]
    public async Task Spent_points_come_from_other_points_before_any_are_owed()
    {
        var category = await _api.EarningCategoryAsync();
        var member = await _api.MemberAsync();
        var returned = await _api.PurchaseAsync(member.Id, Today.AddDays(-10), (category, 300m));
        await _api.PurchaseAsync(member.Id, Today.AddDays(-5), (category, 400m));
        await _api.RedeemAsync(member.Id, 300);

        var result = await _api.ReturnAsync(returned.Id, Today);

        Assert.Equal((0, 300, 0), (result.Return.PointsFromPurchase, result.Return.PointsFromOtherPoints, result.Return.PointsOwed));
        Assert.Equal(100, result.AvailablePoints);
    }

    [Fact]
    public async Task A_return_can_move_the_member_down_a_tier()
    {
        var category = await _api.EarningCategoryAsync();
        var member = await _api.MemberAsync();
        var purchase = await _api.PurchaseAsync(member.Id, Today.AddDays(-1), (category, 1_200m));

        var result = await _api.ReturnAsync(purchase.Id, Today, (1, 300m));

        Assert.Equal("MEMBER", result.TierCode);
        var changes = factory.Events.Received<TierChanged>().Where(e => e.MemberId == member.Id).ToList();
        Assert.Equal([("MEMBER", "SILVER", true), ("SILVER", "MEMBER", false)], changes.Select(c => (c.FromTier, c.ToTier, c.IsUpgrade)));
    }

    [Fact]
    public async Task A_suspended_member_can_still_return_goods()
    {
        var category = await _api.EarningCategoryAsync();
        var member = await _api.MemberAsync();
        var purchase = await _api.PurchaseAsync(member.Id, Today.AddDays(-1), (category, 80m));
        await _api.Client.PostAsync($"/api/members/{member.Id}/suspend", null);

        var result = await _api.ReturnAsync(purchase.Id, Today);

        Assert.Equal((80, 0), (result.Return.PointsReversed, result.AvailablePoints));
    }

    [Fact]
    public async Task A_closed_member_owes_nothing_for_a_return()
    {
        var category = await _api.EarningCategoryAsync();
        var member = await _api.MemberAsync();
        var purchase = await _api.PurchaseAsync(member.Id, Today.AddDays(-1), (category, 80m));
        await _api.Client.PostAsync($"/api/members/{member.Id}/close", null);

        var result = await _api.ReturnAsync(purchase.Id, Today);

        Assert.Equal((80, 0, 0), (result.Return.PointsReversed, result.Return.PointsOwed, result.OwedPoints));
        Assert.EndsWith("the membership is closed, so points already spent are not owed. Balance 0 points, tier MEMBER.", result.Outcome, StringComparison.Ordinal);
        Assert.Equal(MemberStatus.Closed, (await _api.GetMemberAsync(member.Id)).Status);
    }

    [Fact]
    public async Task A_return_of_goods_that_earned_nothing_reverses_nothing()
    {
        var category = await _api.CategoryAsync();
        var member = await _api.MemberAsync();
        var purchase = await _api.PurchaseAsync(member.Id, Today, (category.Id, 80m));

        var result = await _api.ReturnAsync(purchase.Id, Today);

        Assert.Equal(0, result.Return.PointsReversed);
        Assert.EndsWith("it had earned no points on what was returned, so nothing is reversed.", result.Outcome, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1, 100.01, "return_exceeds_line")]
    [InlineData(2, 1, "unknown_line")]
    public async Task Returned_amounts_must_fit_the_purchase(int line, decimal amount, string code)
    {
        var category = await _api.EarningCategoryAsync();
        var member = await _api.MemberAsync();
        var purchase = await _api.PurchaseAsync(member.Id, Today, (category, 100m));

        var problem = await (await _api.PostReturnAsync(purchase.Id, Today, (line, amount))).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal(code, problem.Code());
        Assert.Equal(PurchaseStatus.Recorded, (await _api.Client.GetOkAsync<PurchaseDto>($"/api/purchases/{purchase.Id}")).Status);
    }

    [Theory]
    [InlineData(-3, "return_before_purchase")]
    [InlineData(1, "return_in_future")]
    public async Task A_return_is_dated_between_the_purchase_and_today(int days, string code)
    {
        var category = await _api.EarningCategoryAsync();
        var member = await _api.MemberAsync();
        var purchase = await _api.PurchaseAsync(member.Id, Today.AddDays(-2), (category, 100m));

        var problem = await (await _api.PostReturnAsync(purchase.Id, Today.AddDays(days))).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal(code, problem.Code());
    }

    [Fact]
    public async Task A_fully_returned_purchase_cannot_be_returned_again()
    {
        var category = await _api.EarningCategoryAsync();
        var member = await _api.MemberAsync();
        var purchase = await _api.PurchaseAsync(member.Id, Today, (category, 100m));
        await _api.ReturnAsync(purchase.Id, Today);

        var problem = await (await _api.PostReturnAsync(purchase.Id, Today)).ProblemAsync(HttpStatusCode.Conflict);

        Assert.Equal("invalid_status_transition", problem.Code());
    }

    [Fact]
    public async Task A_return_of_an_unknown_purchase_is_not_found()
    {
        await (await _api.PostReturnAsync(99_999, Today)).ProblemAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Invalid_returns_are_field_errors()
    {
        var problem = await (await _api.Client.PostJsonAsync("/api/purchases/1/returns", new CreateReturnRequest(null, null, [new ReturnItemRequest(0, -1m)])))
            .ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal(["Required."], problem.FieldErrors("returnDate"));
        Assert.Equal(["Must be between 1 and 50."], problem.FieldErrors("lines[0].lineNumber"));
        Assert.Equal(["Must be greater than 0."], problem.FieldErrors("lines[0].amount"));
    }
}

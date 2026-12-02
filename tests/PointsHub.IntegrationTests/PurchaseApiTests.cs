using System.Net;
using PointsHub.Application.Purchases;
using PointsHub.Domain.Members;
using PointsHub.Domain.Purchases;
using PointsHub.IntegrationTests.Infrastructure;
using static PointsHub.IntegrationTests.Infrastructure.TestApi;

namespace PointsHub.IntegrationTests;

public class PurchaseApiTests(ApiFactory factory) : IClassFixture<ApiFactory>, IAsyncLifetime
{
    private readonly TestApi _api = factory.Api();

    public Task InitializeAsync() => _api.EnsureStandardTiersAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task A_purchase_earns_points_line_by_line_into_a_new_lot()
    {
        var doubled = await _api.EarningCategoryAsync(multiplier: 2m);
        var halved = await _api.EarningCategoryAsync(spendPerPoint: 2m);
        var member = await _api.MemberAsync();

        var purchase = await _api.PurchaseAsync(member.Id, Today.AddDays(-2), (doubled, 120.50m), (halved, 99.99m));

        Assert.Equal((PurchaseStatus.Recorded, 220.49m, 290, Today.AddDays(-2).AddYears(1)), (purchase.Status, purchase.TotalAmount, purchase.PointsEarned, purchase.ExpiresOn));
        Assert.Equal([241, 49], purchase.Lines.Select(l => l.Points));
        Assert.EndsWith("1 point per 1.00 x 2 = 241 points.", purchase.Lines[0].Explanation, StringComparison.Ordinal);
        Assert.Equal("user1", purchase.RecordedBy);
        var read = await _api.GetMemberAsync(member.Id);
        Assert.Equal((290, 290), (read.AvailablePoints, read.EarnedLast12Months));
    }

    [Fact]
    public async Task Earning_points_raises_points_earned()
    {
        var category = await _api.EarningCategoryAsync();
        var member = await _api.MemberAsync();

        var purchase = await _api.PurchaseAsync(member.Id, Today, (category, 75m));

        var earned = Assert.Single(factory.Events.Received<PointsEarned>(), e => e.PurchaseId == purchase.Id);
        Assert.Equal((member.Id, member.Number, purchase.Reference, 75, Today.AddYears(1)), (earned.MemberId, earned.MemberNumber, earned.Reference, earned.Points, earned.ExpiresOn));
    }

    [Fact]
    public async Task Reaching_a_threshold_moves_the_member_up_at_once()
    {
        var category = await _api.EarningCategoryAsync();
        var member = await _api.MemberAsync();
        await _api.PurchaseAsync(member.Id, Today.AddDays(-1), (category, 900m));

        await _api.PurchaseAsync(member.Id, Today, (category, 150m));

        var read = await _api.GetMemberAsync(member.Id);
        Assert.Equal(("SILVER", Today, "GOLD", 1_450), (read.TierCode, read.TierSince, read.NextTierCode, read.PointsToNextTier));
        var changed = Assert.Single(factory.Events.Received<TierChanged>(), e => e.MemberId == member.Id);
        Assert.Equal(("MEMBER", "SILVER", 1_050, true), (changed.FromTier, changed.ToTier, changed.EarnedLast12Months, changed.IsUpgrade));
    }

    [Fact]
    public async Task A_category_without_a_rule_earns_nothing_but_is_recorded()
    {
        var category = await _api.CategoryAsync();
        var member = await _api.MemberAsync();

        var purchase = await _api.PurchaseAsync(member.Id, Today, (category.Id, 50m));

        Assert.Equal(0, purchase.PointsEarned);
        Assert.Null(purchase.Lines[0].RuleCode);
        Assert.DoesNotContain(factory.Events.Received<PointsEarned>(), e => e.PurchaseId == purchase.Id);
        Assert.Empty((await _api.ListAsync<PointsHub.Application.Members.PointsLotDto>($"/api/members/{member.Id}/lots")).Items);
    }

    [Fact]
    public async Task A_purchase_claimed_late_earns_at_the_rate_on_its_date()
    {
        var category = await _api.CategoryAsync();
        var old = await _api.RuleAsync(RuleRequest(category.Id, multiplier: 1.5m, from: Today.AddMonths(-6)));
        await _api.Client.PostAsync($"/api/earning-rules/{old.Id}/retire", null);
        await _api.RuleAsync(RuleRequest(category.Id, multiplier: 2m, from: Today));
        var member = await _api.MemberAsync();

        var late = await _api.PurchaseAsync(member.Id, Today.AddDays(-20), (category.Id, 100m));
        var current = await _api.PurchaseAsync(member.Id, Today, (category.Id, 100m));

        Assert.Equal((150, old.Code), (late.PointsEarned, late.Lines[0].RuleCode));
        Assert.Equal(200, current.PointsEarned);
    }

    [Fact]
    public async Task A_later_rule_for_the_category_overrides_the_standing_one_while_it_runs()
    {
        var category = await _api.CategoryAsync();
        await _api.RuleAsync(RuleRequest(category.Id, from: Today.AddMonths(-6)));
        await _api.RuleAsync(RuleRequest(category.Id, multiplier: 3m, from: Today.AddDays(-7), to: Today.AddDays(7)));
        var member = await _api.MemberAsync();

        var during = await _api.PurchaseAsync(member.Id, Today, (category.Id, 10m));
        var before = await _api.PurchaseAsync(member.Id, Today.AddDays(-8), (category.Id, 10m));

        Assert.Equal((30, 10), (during.PointsEarned, before.PointsEarned));
    }

    [Fact]
    public async Task A_quote_shows_what_a_purchase_would_earn_without_recording_it()
    {
        var category = await _api.EarningCategoryAsync(multiplier: 2m);

        var quote = await (await _api.Client.PostJsonAsync("/api/purchases/quote", new QuoteRequest(null, [new PurchaseLineRequest(category, 12.34m)]))).ReadAsync<QuoteDto>();

        Assert.Equal((Today, 24, Today.AddYears(1)), (quote.PurchaseDate, quote.Points, quote.ExpiresOn));
        Assert.Equal(24, Assert.Single(quote.Lines).Points);
    }

    [Theory]
    [InlineData(-91, "purchase_too_old")]
    [InlineData(1, "purchase_in_future")]
    public async Task Purchases_are_recorded_within_the_claim_window(int days, string code)
    {
        var category = await _api.EarningCategoryAsync();
        var member = await _api.MemberAsync();

        var problem = await (await _api.PostPurchaseAsync(member.Id, Today.AddDays(days), (category, 10m))).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal(code, problem.Code());
        await _api.PurchaseAsync(member.Id, Today.AddDays(-90), (category, 10m));
    }

    [Theory]
    [InlineData("suspend", "member_suspended")]
    [InlineData("close", "member_closed")]
    public async Task Only_active_members_earn(string action, string code)
    {
        var category = await _api.EarningCategoryAsync();
        var member = await _api.MemberAsync();
        await _api.Client.PostAsync($"/api/members/{member.Id}/{action}", null);

        var problem = await (await _api.PostPurchaseAsync(member.Id, Today, (category, 10m))).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal(code, problem.Code());
        Assert.Empty((await _api.ListAsync<PurchaseDto>($"/api/purchases?memberId={member.Id}")).Items);
    }

    [Fact]
    public async Task A_purchase_reference_is_recorded_once()
    {
        var category = await _api.EarningCategoryAsync();
        var member = await _api.MemberAsync();
        var request = PurchaseRequest(member.Id, Today, (category, 10m));
        await (await _api.Client.PostJsonAsync("/api/purchases", request)).ReadAsync<PurchaseDto>(HttpStatusCode.Created);

        await (await _api.Client.PostJsonAsync("/api/purchases", request)).ProblemAsync(HttpStatusCode.Conflict);

        Assert.Equal(10, (await _api.GetMemberAsync(member.Id)).AvailablePoints);
    }

    [Fact]
    public async Task Unknown_members_and_categories_are_not_found()
    {
        var category = await _api.EarningCategoryAsync();
        var member = await _api.MemberAsync();

        await (await _api.PostPurchaseAsync(99_999, Today, (category, 10m))).ProblemAsync(HttpStatusCode.NotFound);
        await (await _api.PostPurchaseAsync(member.Id, Today, (99_999, 10m))).ProblemAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Purchases_are_filtered_by_member_dates_category_and_returns()
    {
        var category = await _api.EarningCategoryAsync();
        var other = await _api.EarningCategoryAsync();
        var member = await _api.MemberAsync();
        var old = await _api.PurchaseAsync(member.Id, Today.AddDays(-40), (category, 10m));
        var recent = await _api.PurchaseAsync(member.Id, Today.AddDays(-2), (other, 10m));
        await _api.ReturnAsync(recent.Id, Today);

        var all = await _api.ListAsync<PurchaseDto>($"/api/purchases?memberId={member.Id}");
        var lastMonth = await _api.ListAsync<PurchaseDto>($"/api/purchases?memberId={member.Id}&from={Today.AddDays(-30):yyyy-MM-dd}");
        var byCategory = await _api.ListAsync<PurchaseDto>($"/api/purchases?categoryId={category}");
        var returned = await _api.ListAsync<PurchaseDto>($"/api/purchases?memberId={member.Id}&status=Returned");
        var withoutReturns = await _api.ListAsync<PurchaseDto>($"/api/purchases?memberId={member.Id}&hasReturns=false");
        var searched = await _api.ListAsync<PurchaseDto>($"/api/purchases?search={old.Reference}");

        Assert.Equal([recent.Id, old.Id], all.Items.Select(p => p.Id));
        Assert.Equal([recent.Id], lastMonth.Items.Select(p => p.Id));
        Assert.Equal([old.Id], byCategory.Items.Select(p => p.Id));
        Assert.Equal([recent.Id], returned.Items.Select(p => p.Id));
        Assert.Equal([old.Id], withoutReturns.Items.Select(p => p.Id));
        Assert.Equal([old.Id], searched.Items.Select(p => p.Id));
    }

    [Fact]
    public async Task Invalid_purchases_are_field_errors()
    {
        var problem = await (await _api.Client.PostJsonAsync("/api/purchases", new CreatePurchaseRequest(0, "P 1", null, [new PurchaseLineRequest(null, 1.234m)])))
            .ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal(["Must be a positive number."], problem.FieldErrors("memberId"));
        Assert.Equal(["Required."], problem.FieldErrors("purchaseDate"));
        Assert.Equal(["Required."], problem.FieldErrors("lines[0].categoryId"));
        Assert.Equal(["Can have at most 2 decimals."], problem.FieldErrors("lines[0].amount"));
        Assert.NotEmpty(problem.FieldErrors("reference"));
    }
}

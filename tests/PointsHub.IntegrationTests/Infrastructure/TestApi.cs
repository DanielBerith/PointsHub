using System.Net;
using PointsHub.Application.Catalogue;
using PointsHub.Application.Common;
using PointsHub.Application.Earning;
using PointsHub.Application.Jobs;
using PointsHub.Application.Members;
using PointsHub.Application.Purchases;
using PointsHub.Application.Redemptions;
using PointsHub.Application.Tiers;

namespace PointsHub.IntegrationTests.Infrastructure;

/// <summary>
/// Shortcuts for setting up categories, rules and members and for recording purchases, returns and redemptions
/// through the HTTP API. Records get codes of their own, so tests sharing a database do not see each other's.
/// </summary>
public sealed class TestApi(ApiFactory factory, string actor)
{
    public static readonly DateOnly Today = DateOnly.FromDateTime(ApiFactory.StartTime.UtcDateTime);

    public HttpClient Client { get; } = factory.ClientFor(actor);

    public TestApi As(string otherActor) => new(factory, otherActor);

    public static string UniqueCode(string prefix) => $"{prefix}{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";

    /// <summary>Adds SILVER from 1,000 and GOLD from 2,500 points unless they exist; safe to call before every test.</summary>
    public async Task EnsureStandardTiersAsync()
    {
        var tiers = await ListAsync<TierDto>("/api/tiers");
        foreach (var (code, name, minPoints) in new[] { ("SILVER", "Silver", 1_000), ("GOLD", "Gold", 2_500) })
        {
            if (!tiers.Items.Any(t => t.Code == code))
            {
                await (await Client.PostJsonAsync("/api/tiers", new CreateTierRequest(code, name, minPoints))).ShouldHaveStatusAsync(HttpStatusCode.Created);
            }
        }
    }

    public async Task<CategoryDto> CategoryAsync() =>
        await (await Client.PostJsonAsync("/api/categories", new CreateCategoryRequest(UniqueCode("CAT-"), "Category"))).ReadAsync<CategoryDto>(HttpStatusCode.Created);

    public static CreateEarningRuleRequest RuleRequest(int? categoryId, decimal spendPerPoint = 1m, decimal multiplier = 1m, DateOnly? from = null, DateOnly? to = null) =>
        new(UniqueCode("RULE-"), "Rule", categoryId, spendPerPoint, multiplier, from ?? Today.AddYears(-2), to);

    public async Task<EarningRuleDto> RuleAsync(CreateEarningRuleRequest request, bool activate = true)
    {
        var rule = await (await Client.PostJsonAsync("/api/earning-rules", request)).ReadAsync<EarningRuleDto>(HttpStatusCode.Created);
        return activate ? await (await Client.PostAsync($"/api/earning-rules/{rule.Id}/activate", null)).ReadAsync<EarningRuleDto>() : rule;
    }

    /// <summary>A category of its own with an active rule: by default one point per 1.00.</summary>
    public async Task<int> EarningCategoryAsync(decimal multiplier = 1m, decimal spendPerPoint = 1m)
    {
        var category = await CategoryAsync();
        await RuleAsync(RuleRequest(category.Id, spendPerPoint, multiplier));
        return category.Id;
    }

    public Task<HttpResponseMessage> PostMemberAsync(string? number = null) =>
        Client.PostJsonAsync("/api/members", new CreateMemberRequest(number ?? UniqueCode("M-"), "Member 001"));

    public async Task<MemberDto> MemberAsync() => await (await PostMemberAsync()).ReadAsync<MemberDto>(HttpStatusCode.Created);

    public Task<MemberDto> GetMemberAsync(int id) => Client.GetOkAsync<MemberDto>($"/api/members/{id}");

    public Task<BalanceDto> BalanceAsync(int id) => Client.GetOkAsync<BalanceDto>($"/api/members/{id}/balance");

    public static CreatePurchaseRequest PurchaseRequest(int memberId, DateOnly date, params (int Category, decimal Amount)[] lines) =>
        new(memberId, UniqueCode("P-"), date, lines.Select(l => new PurchaseLineRequest(l.Category, l.Amount)).ToList());

    public Task<HttpResponseMessage> PostPurchaseAsync(int memberId, DateOnly date, params (int Category, decimal Amount)[] lines) =>
        Client.PostJsonAsync("/api/purchases", PurchaseRequest(memberId, date, lines));

    public async Task<PurchaseDto> PurchaseAsync(int memberId, DateOnly date, params (int Category, decimal Amount)[] lines) =>
        await (await PostPurchaseAsync(memberId, date, lines)).ReadAsync<PurchaseDto>(HttpStatusCode.Created);

    public Task<HttpResponseMessage> PostReturnAsync(int purchaseId, DateOnly date, params (int Line, decimal Amount)[] lines) =>
        Client.PostJsonAsync(
            $"/api/purchases/{purchaseId}/returns",
            new CreateReturnRequest(date, "Returned", lines.Length == 0 ? null : lines.Select(l => new ReturnItemRequest(l.Line, l.Amount)).ToList()));

    public async Task<ReturnResultDto> ReturnAsync(int purchaseId, DateOnly date, params (int Line, decimal Amount)[] lines) =>
        await (await PostReturnAsync(purchaseId, date, lines)).ReadAsync<ReturnResultDto>(HttpStatusCode.Created);

    public Task<HttpResponseMessage> PostRedeemAsync(int memberId, int points, string? reference = null) =>
        Client.PostJsonAsync("/api/redemptions", new CreateRedemptionRequest(memberId, points, "Reward: Sample Gift 1", reference));

    public async Task<RedemptionDto> RedeemAsync(int memberId, int points, string? reference = null) =>
        await (await PostRedeemAsync(memberId, points, reference)).ReadAsync<RedemptionDto>(HttpStatusCode.Created);

    public async Task<DailyRunDto> RunJobAsync() =>
        await (await Client.PostAsync("/api/jobs/daily-runs", null)).ReadAsync<DailyRunDto>(HttpStatusCode.Created);

    public Task<PagedResult<T>> ListAsync<T>(string url) => Client.GetOkAsync<PagedResult<T>>(url);
}

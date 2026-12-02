using System.Net;
using System.Text;
using PointsHub.IntegrationTests.Infrastructure;

namespace PointsHub.IntegrationTests;

public class ProblemDetailsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client = factory.Api().Client;

    [Theory]
    [InlineData("/api/members/99999")]
    [InlineData("/api/purchases/99999")]
    [InlineData("/api/redemptions/99999")]
    [InlineData("/api/categories/99999")]
    [InlineData("/api/tiers/99999")]
    [InlineData("/api/earning-rules/99999")]
    [InlineData("/api/jobs/daily-runs/99999")]
    public async Task Unknown_records_are_not_found(string url)
    {
        var problem = await (await _client.GetAsync(url)).ProblemAsync(HttpStatusCode.NotFound);

        Assert.EndsWith("was not found.", problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/api/purchases", "{\"memberId\":")]
    [InlineData("/api/members", "[1,2]")]
    [InlineData("/api/redemptions", "{\"points\":\"many\"}")]
    [InlineData("/api/purchases/quote", "{\"purchaseDate\":\"2026-02-30\"}")]
    public async Task Unreadable_bodies_are_bad_requests(string url, string body)
    {
        var response = await _client.PostAsync(url, new StringContent(body, Encoding.UTF8, "application/json"));

        await response.ProblemAsync(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("/api/members?status=Gone")]
    [InlineData("/api/members?minPoints=lots")]
    [InlineData("/api/purchases?from=2026-13-01")]
    [InlineData("/api/earning-rules?allCategories=maybe")]
    [InlineData("/api/members/1/ledger?type=Gift")]
    [InlineData("/api/audit?action=Moved")]
    public async Task Unreadable_query_values_are_bad_requests(string url) =>
        await (await _client.GetAsync(url)).ProblemAsync(HttpStatusCode.BadRequest);

    [Theory]
    [InlineData("/api/members?pageSize=0", "pageSize")]
    [InlineData("/api/purchases?page=0", "page")]
    [InlineData("/api/redemptions?pageSize=101", "pageSize")]
    [InlineData("/api/members?minPoints=-1", "minPoints")]
    [InlineData("/api/purchases?from=2026-03-10&to=2026-03-01", "to")]
    [InlineData("/api/jobs/daily-runs?from=1999-12-31", "from")]
    [InlineData("/api/audit?from=2026-03-10&to=2026-03-01", "to")]
    public async Task Out_of_range_filters_name_their_field(string url, string field)
    {
        var problem = await (await _client.GetAsync(url)).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.NotEmpty(problem.FieldErrors(field));
    }

    [Fact]
    public async Task Broken_rules_carry_a_code_and_a_message()
    {
        var api = factory.Api();
        var member = await api.MemberAsync();

        var problem = await (await api.PostRedeemAsync(member.Id, 100)).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal(("insufficient_points", "A business rule was broken."), (problem.Code(), problem.GetProperty("title").GetString()));
        Assert.Equal($"Member {member.Number} has 0 points available; 100 points cannot be redeemed.", problem.GetProperty("detail").GetString());
    }
}

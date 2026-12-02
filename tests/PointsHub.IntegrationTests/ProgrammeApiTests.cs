using System.Net;
using PointsHub.Application.Catalogue;
using PointsHub.Application.Earning;
using PointsHub.Application.Settings;
using PointsHub.Domain.Earning;
using PointsHub.IntegrationTests.Infrastructure;
using static PointsHub.IntegrationTests.Infrastructure.TestApi;

namespace PointsHub.IntegrationTests;

public class ProgrammeApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    [Fact]
    public async Task The_settings_start_with_the_defaults_and_show_their_effect_today()
    {
        var settings = await _api.Client.GetOkAsync<SettingsDto>("/api/settings");

        Assert.Equal(new SettingsDto(12, 30, 100, 10, 90, new DateOnly(2027, 3, 16), new DateOnly(2025, 12, 16)), settings);
    }

    [Fact]
    public async Task A_category_is_created_renamed_and_found_by_code_or_name()
    {
        var code = UniqueCode("SHOES-");
        var created = await (await _api.Client.PostJsonAsync("/api/categories", new CreateCategoryRequest(code.ToLowerInvariant(), "Shoes"))).ReadAsync<CategoryDto>(HttpStatusCode.Created);

        var renamed = await (await _api.Client.PutJsonAsync($"/api/categories/{created.Id}", new RenameCategoryRequest("Shoes and boots"))).ReadAsync<CategoryDto>();
        var found = await _api.ListAsync<CategoryDto>($"/api/categories?search={code[..10]}");

        Assert.Equal((code, "Shoes and boots"), (renamed.Code, renamed.Name));
        Assert.Contains(found.Items, c => c.Id == created.Id);
        Assert.Equal(created.Id, (await _api.Client.GetOkAsync<CategoryDto>($"/api/categories/{created.Id}")).Id);
    }

    [Fact]
    public async Task A_category_code_is_used_once()
    {
        var category = await _api.CategoryAsync();

        var response = await _api.Client.PostJsonAsync("/api/categories", new CreateCategoryRequest(category.Code, "Again"));

        await response.ProblemAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task A_category_lists_its_active_rules()
    {
        var category = await _api.CategoryAsync();
        var active = await _api.RuleAsync(RuleRequest(category.Id));
        await _api.RuleAsync(RuleRequest(category.Id, from: Today), activate: false);

        var read = await _api.Client.GetOkAsync<CategoryDto>($"/api/categories/{category.Id}");

        Assert.Equal([active.Code], read.ActiveRules);
    }

    [Fact]
    public async Task A_rule_is_drafted_changed_activated_and_retired()
    {
        var category = await _api.CategoryAsync();
        var draft = await _api.RuleAsync(RuleRequest(category.Id, 2m, 1m), activate: false);
        Assert.Equal((RuleStatus.Draft, "1 point per 2.00 x 1", category.Code), (draft.Status, draft.Rate, draft.CategoryCode));

        var changed = await (await _api.Client.PutJsonAsync($"/api/earning-rules/{draft.Id}", new UpdateEarningRuleRequest("Double", category.Id, 1m, 2m, Today, Today.AddMonths(1))))
            .ReadAsync<EarningRuleDto>();
        Assert.Equal(("Double", 2m, Today.AddMonths(1)), (changed.Name, changed.Multiplier, changed.ValidTo));

        var active = await (await _api.Client.PostAsync($"/api/earning-rules/{draft.Id}/activate", null)).ReadAsync<EarningRuleDto>();
        Assert.Equal((RuleStatus.Active, ApiFactory.StartTime), (active.Status, active.ActivatedAt));
        Assert.Equal([RuleStatus.Retired], active.AllowedTransitions);

        var retired = await (await _api.Client.PostAsync($"/api/earning-rules/{draft.Id}/retire", null)).ReadAsync<EarningRuleDto>();
        Assert.Equal((RuleStatus.Retired, Today), (retired.Status, retired.RetiredOn));
    }

    [Fact]
    public async Task An_active_rule_cannot_change()
    {
        var category = await _api.CategoryAsync();
        var rule = await _api.RuleAsync(RuleRequest(category.Id));

        var problem = await (await _api.Client.PutJsonAsync($"/api/earning-rules/{rule.Id}", new UpdateEarningRuleRequest("New", category.Id, 1m, 3m, Today, null)))
            .ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("rule_not_draft", problem.Code());
    }

    [Fact]
    public async Task A_rule_clashing_with_an_active_one_is_refused()
    {
        var category = await _api.CategoryAsync();
        await _api.RuleAsync(RuleRequest(category.Id, from: Today));
        var clash = await _api.RuleAsync(RuleRequest(category.Id, multiplier: 2m, from: Today), activate: false);

        var problem = await (await _api.Client.PostAsync($"/api/earning-rules/{clash.Id}/activate", null)).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("rule_conflict", problem.Code());
    }

    [Fact]
    public async Task Rule_status_changes_out_of_order_are_conflicts()
    {
        var category = await _api.CategoryAsync();
        var draft = await _api.RuleAsync(RuleRequest(category.Id), activate: false);

        var problem = await (await _api.Client.PostAsync($"/api/earning-rules/{draft.Id}/retire", null)).ProblemAsync(HttpStatusCode.Conflict);

        Assert.Equal("invalid_status_transition", problem.Code());
    }

    [Fact]
    public async Task A_rule_for_an_unknown_category_is_not_found_and_codes_are_unique()
    {
        await (await _api.Client.PostJsonAsync("/api/earning-rules", RuleRequest(99_999))).ProblemAsync(HttpStatusCode.NotFound);

        var category = await _api.CategoryAsync();
        var rule = await _api.RuleAsync(RuleRequest(category.Id), activate: false);
        await (await _api.Client.PostJsonAsync("/api/earning-rules", RuleRequest(category.Id) with { Code = rule.Code })).ProblemAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Rules_are_filtered_by_category_status_and_the_date_they_apply_on()
    {
        var category = await _api.CategoryAsync();
        var old = await _api.RuleAsync(RuleRequest(category.Id, from: Today.AddMonths(-3)));
        var draft = await _api.RuleAsync(RuleRequest(category.Id, multiplier: 2m, from: Today.AddMonths(1)), activate: false);
        var limited = await _api.RuleAsync(RuleRequest(category.Id, multiplier: 3m, from: Today.AddDays(-10), to: Today.AddDays(-1)), activate: false);

        var all = await _api.ListAsync<EarningRuleDto>($"/api/earning-rules?categoryId={category.Id}");
        var drafts = await _api.ListAsync<EarningRuleDto>($"/api/earning-rules?categoryId={category.Id}&status=Draft");
        var applying = await _api.ListAsync<EarningRuleDto>($"/api/earning-rules?categoryId={category.Id}&appliesOn={Today:yyyy-MM-dd}");
        var earlier = await _api.ListAsync<EarningRuleDto>($"/api/earning-rules?categoryId={category.Id}&appliesOn={Today.AddMonths(-4):yyyy-MM-dd}");

        Assert.Equal([draft.Id, limited.Id, old.Id], all.Items.Select(r => r.Id));
        Assert.Equal(2, drafts.TotalCount);
        Assert.Equal([old.Id], applying.Items.Select(r => r.Id));
        Assert.Empty(earlier.Items);
    }

    [Fact]
    public async Task Rules_for_all_categories_are_listed_apart()
    {
        var general = await _api.RuleAsync(RuleRequest(null, from: Today.AddYears(-5)), activate: false);

        var generalRules = await _api.ListAsync<EarningRuleDto>("/api/earning-rules?allCategories=true&pageSize=100");
        var categoryRules = await _api.ListAsync<EarningRuleDto>("/api/earning-rules?allCategories=false&pageSize=100");

        Assert.Contains(generalRules.Items, r => r.Id == general.Id);
        Assert.All(generalRules.Items, r => Assert.Null(r.CategoryId));
        Assert.All(categoryRules.Items, r => Assert.NotNull(r.CategoryId));
    }

    [Fact]
    public async Task Invalid_rule_terms_are_field_errors()
    {
        var problem = await (await _api.Client.PostJsonAsync("/api/earning-rules", new CreateEarningRuleRequest("R 1", "", null, 0m, 11m, Today, Today.AddDays(-1))))
            .ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal(["Must be at least 0.01."], problem.FieldErrors("spendPerPoint"));
        Assert.Equal(["Must be at most 10."], problem.FieldErrors("multiplier"));
        Assert.Equal(["Must be on or after validFrom."], problem.FieldErrors("validTo"));
        Assert.NotEmpty(problem.FieldErrors("code"));
        Assert.NotEmpty(problem.FieldErrors("name"));
    }
}

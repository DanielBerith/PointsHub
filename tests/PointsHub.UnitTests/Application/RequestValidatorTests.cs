using PointsHub.Application.Catalogue;
using PointsHub.Application.Common;
using PointsHub.Application.Earning;
using PointsHub.Application.Jobs;
using PointsHub.Application.Members;
using PointsHub.Application.Purchases;
using PointsHub.Application.Redemptions;
using PointsHub.Application.Settings;
using PointsHub.Application.Tiers;
using PointsHub.Domain.Members;
using static PointsHub.UnitTests.TestData;

namespace PointsHub.UnitTests.Application;

public class RequestValidatorTests
{
    private static string[] Fields(ValidationResult result) => result.Errors.Keys.Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public void A_purchase_needs_a_member_a_reference_a_date_and_lines()
    {
        var result = PurchaseService.Validate(new CreatePurchaseRequest(null, null, null, null));

        Assert.Equal(["lines", "memberId", "purchaseDate", "reference"], Fields(result));
    }

    [Fact]
    public void Each_purchase_line_needs_a_category_and_an_amount_in_cents()
    {
        var result = PurchaseService.Validate(new CreatePurchaseRequest(
            1,
            "P-1",
            Today,
            [new PurchaseLineRequest(null, 10m), new PurchaseLineRequest(1, 0m), new PurchaseLineRequest(1, 1.005m), new PurchaseLineRequest(-1, 1_000_001m)]));

        Assert.Equal(["lines[0].categoryId", "lines[1].amount", "lines[2].amount", "lines[3].amount", "lines[3].categoryId"], Fields(result));
        Assert.Equal(["Can have at most 2 decimals."], result.Errors["lines[2].amount"]);
    }

    [Fact]
    public void A_purchase_reference_is_a_code_and_has_at_most_fifty_lines()
    {
        var lines = Enumerable.Repeat(new PurchaseLineRequest(1, 1m), 51).ToList();

        var result = PurchaseService.Validate(new CreatePurchaseRequest(1, "P 1", new DateOnly(1999, 1, 1), lines));

        Assert.Equal(["lines", "purchaseDate", "reference"], Fields(result));
    }

    [Fact]
    public void A_quote_needs_lines_but_not_a_date()
    {
        Assert.True(PurchaseService.Validate(new QuoteRequest(null, [new PurchaseLineRequest(1, 5m)])).IsValid);
        Assert.Equal(["lines"], Fields(PurchaseService.Validate(new QuoteRequest(Today, []))));
    }

    [Fact]
    public void A_return_needs_a_date_and_valid_lines_when_given()
    {
        Assert.True(PurchaseService.Validate(new CreateReturnRequest(Today, null, null)).IsValid);

        var result = PurchaseService.Validate(new CreateReturnRequest(
            null,
            new string('x', 301),
            [new ReturnItemRequest(null, 5m), new ReturnItemRequest(2, null), new ReturnItemRequest(2, 1m), new ReturnItemRequest(51, 1m)]));

        Assert.Equal(["lines", "lines[0].lineNumber", "lines[1].amount", "lines[3].lineNumber", "reason", "returnDate"], Fields(result));
        Assert.Equal(["Must not repeat a line."], result.Errors["lines"]);
    }

    [Fact]
    public void A_redemption_needs_a_member_points_and_a_description()
    {
        var result = RedemptionService.Validate(new CreateRedemptionRequest(0, 0, "", new string('R', 41)));

        Assert.Equal(["description", "memberId", "points", "reference"], Fields(result));
        Assert.True(RedemptionService.Validate(new CreateRedemptionRequest(1, 100, "Gift", null)).IsValid);
    }

    [Fact]
    public void An_earning_rule_needs_its_terms()
    {
        var result = EarningRuleService.Validate(new CreateEarningRuleRequest("R 1", "", 0, 0m, 10.5m, null, null));

        Assert.Equal(["categoryId", "code", "multiplier", "name", "spendPerPoint", "validFrom"], Fields(result));
    }

    [Fact]
    public void An_earning_rule_cannot_end_before_it_starts_and_a_multiplier_of_zero_is_allowed()
    {
        Assert.Equal(["validTo"], Fields(EarningRuleService.Validate(new UpdateEarningRuleRequest("Rule", null, 1m, 0m, Today, Today.AddDays(-1)))));
        Assert.True(EarningRuleService.Validate(new UpdateEarningRuleRequest("Rule", 2, 0.01m, 0m, Today, null)).IsValid);
    }

    [Fact]
    public void Earning_rule_filters_are_checked()
    {
        var result = EarningRuleService.Validate(new EarningRuleQuery("x", (PointsHub.Domain.Earning.RuleStatus)9, 3, true, new DateOnly(1990, 1, 1), 0, 101));

        Assert.Equal(["allCategories", "appliesOn", "page", "pageSize", "status"], Fields(result));
    }

    [Fact]
    public void Settings_need_every_value_within_range()
    {
        Assert.Equal(
            ["claimWindowDays", "expiryMonths", "expiryNoticeDays", "minimumRedemption", "redemptionStep"],
            Fields(SettingsService.Validate(new UpdateSettingsRequest(null, null, null, null, null))));
        Assert.Equal(
            ["claimWindowDays", "expiryMonths", "expiryNoticeDays", "minimumRedemption", "redemptionStep"],
            Fields(SettingsService.Validate(new UpdateSettingsRequest(0, 91, 0, 0, 366))));
        Assert.True(SettingsService.Validate(new UpdateSettingsRequest(12, 30, 100, 10, 90)).IsValid);
    }

    [Fact]
    public void Tiers_and_categories_need_codes_names_and_thresholds()
    {
        Assert.Equal(["code", "minPoints", "name"], Fields(TierService.Validate(new CreateTierRequest("gold!", null, -1))));
        Assert.Equal(["minPoints"], Fields(TierService.Validate(new UpdateTierRequest("Gold", null))));
        Assert.Equal(["code", "name"], Fields(CategoryService.Validate(new CreateCategoryRequest("", new string('n', 101)))));
        Assert.Equal(["name"], Fields(CategoryService.Validate(new RenameCategoryRequest(" "))));
    }

    [Fact]
    public void Members_need_a_number_and_a_name()
    {
        Assert.Equal(["name", "number"], Fields(MemberService.Validate(new CreateMemberRequest("M 1", null))));
        Assert.Equal(["reason"], Fields(MemberService.Validate(new MemberStatusRequest(new string('r', 301)))));
        Assert.True(MemberService.Validate(new MemberStatusRequest(null)).IsValid);
    }

    [Fact]
    public void Member_ledger_and_lot_filters_are_checked()
    {
        Assert.Equal(["minPoints", "status", "tierId"], Fields(MemberService.Validate(new MemberQuery(null, (MemberStatus)7, 0, -1))));
        Assert.Equal(["to", "type"], Fields(MemberService.Validate(new LedgerQuery((PointsHub.Domain.Points.LedgerEntryType)9, Today, Today.AddDays(-1)))));
        Assert.Equal(["expiresBy", "pageSize"], Fields(MemberService.Validate(new LotQuery(true, new DateOnly(2101, 1, 1), 1, 0))));
    }

    [Fact]
    public void Purchase_redemption_and_run_filters_are_checked()
    {
        Assert.Equal(["categoryId", "memberId", "to"], Fields(PurchaseService.Validate(new PurchaseQuery(0, null, Today, Today.AddDays(-1), null, -2))));
        Assert.Equal(["search", "to"], Fields(RedemptionService.Validate(new RedemptionQuery(null, new string('s', 101), Today, Today.AddDays(-1)))));
        Assert.Equal(["to"], Fields(DailyJobService.Validate(new DailyRunQuery(Today, Today.AddDays(-1)))));
    }
}

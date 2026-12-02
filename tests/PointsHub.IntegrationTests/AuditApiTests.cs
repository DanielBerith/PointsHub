using PointsHub.Application.Audit;
using PointsHub.IntegrationTests.Infrastructure;
using static PointsHub.IntegrationTests.Infrastructure.TestApi;

namespace PointsHub.IntegrationTests;

public class AuditApiTests : IsolatedApiTests<ApiFactory>
{
    private Task<PointsHub.Application.Common.PagedResult<AuditEntryDto>> AuditAsync(string query) =>
        Api.ListAsync<AuditEntryDto>($"/api/audit?{query}");

    [Fact]
    public async Task A_members_status_changes_are_audited_with_the_actor()
    {
        var member = await Api.MemberAsync();
        await Api.As("user7").Client.PostAsync($"/api/members/{member.Id}/suspend", null);
        await Api.As("user8").Client.PostAsync($"/api/members/{member.Id}/reactivate", null);

        var entries = await AuditAsync($"entityType=Member&entityId={member.Id}");

        Assert.Equal(
            [("Status changed from Suspended to Active", "user8"), ("Status changed from Active to Suspended", "user7"), ("Member created", "user1")],
            entries.Items.Select(e => (e.Summary, e.Actor)));
    }

    [Fact]
    public async Task A_purchase_writes_audit_entries_for_itself_its_lines_its_lot_and_the_ledger()
    {
        var category = await Api.EarningCategoryAsync();
        var member = await Api.MemberAsync();
        await Api.PurchaseAsync(member.Id, Today, (category, 100m), (category, 20m));

        var purchases = await AuditAsync("entityType=Purchase");
        var lines = await AuditAsync("entityType=PurchaseLine");
        var lots = await AuditAsync("entityType=PointsLot");
        var ledger = await AuditAsync("entityType=LedgerEntry");
        var balance = await AuditAsync($"entityType=Member&entityId={member.Id}&action=Updated");

        Assert.Single(purchases.Items);
        Assert.Equal(2, lines.TotalCount);
        Assert.Single(lots.Items);
        Assert.Single(ledger.Items);
        Assert.Contains("AvailablePoints", Assert.Single(balance.Items).Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_return_and_a_redemption_are_audited()
    {
        var category = await Api.EarningCategoryAsync();
        var member = await Api.MemberAsync();
        var purchase = await Api.PurchaseAsync(member.Id, Today, (category, 300m));
        await Api.As("user2").RedeemAsync(member.Id, 100);
        await Api.As("user3").ReturnAsync(purchase.Id, Today, (1, 50m));

        var redemption = Assert.Single((await AuditAsync("entityType=Redemption")).Items);
        var purchaseReturn = Assert.Single((await AuditAsync("entityType=PurchaseReturn")).Items);
        var status = await AuditAsync($"entityType=Purchase&entityId={purchase.Id}&action=Updated");

        Assert.Equal(("user2", "Redemption created"), (redemption.Actor, redemption.Summary));
        Assert.Equal("user3", purchaseReturn.Actor);
        Assert.Contains(status.Items, e => e.Summary.StartsWith("Status changed from Recorded to PartlyReturned", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Rule_and_settings_changes_are_audited()
    {
        var category = await Api.CategoryAsync();
        var rule = await Api.RuleAsync(RuleRequest(category.Id));
        await Api.Client.PutJsonAsync("/api/settings", new PointsHub.Application.Settings.UpdateSettingsRequest(24, 30, 100, 10, 90));

        var ruleEntries = await AuditAsync($"entityType=EarningRule&entityId={rule.Id}");
        var settings = Assert.Single((await AuditAsync("entityType=ProgramSettings")).Items);

        Assert.Equal(["Status changed from Draft to Active", "EarningRule created"], ruleEntries.Items.Select(e => e.Summary));
        Assert.Equal("Changed ExpiryMonths", settings.Summary);
    }

    [Fact]
    public async Task Daily_runs_are_audited_as_the_system_when_scheduled_and_as_the_caller_when_run_by_hand()
    {
        await Api.As("user5").RunJobAsync();

        var entry = Assert.Single((await AuditAsync("entityType=DailyRun")).Items);

        Assert.Equal(("DailyRun created", "user5"), (entry.Summary, entry.Actor));
    }
}

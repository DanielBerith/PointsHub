using PointsHub.Domain.Members;
using PointsHub.Domain.Points;
using static PointsHub.UnitTests.TestData;

namespace PointsHub.UnitTests.Domain;

public class PointsAccountTests
{
    private static readonly DateOnly January = new(2026, 1, 10);
    private static readonly DateOnly February = new(2026, 2, 10);
    private static readonly DateOnly March = new(2026, 3, 1);

    [Fact]
    public void Earning_adds_a_lot_and_a_ledger_entry_with_the_new_balance()
    {
        var member = Member();
        var account = new PointsAccount(member, []);

        var lot = account.Earn(300, 7, Today, Today.AddMonths(12), "P-1", Now);

        Assert.Equal((7, Today, Today.AddMonths(12), 300, 300), (lot.PurchaseId, lot.EarnedOn, lot.ExpiresOn, lot.Points, lot.Remaining));
        Assert.Equal(300, member.AvailablePoints);
        var entry = Assert.Single(account.Entries);
        Assert.Equal((LedgerEntryType.Earned, 300, 300, 0, "P-1"), (entry.Type, entry.Points, entry.BalanceAfter, entry.OwedAfter, entry.Reference));
        Assert.Equal("Earned on purchase P-1; usable until 2027-03-15", entry.Description);
    }

    [Fact]
    public void The_account_must_be_given_every_open_lot()
    {
        var (member, _, lots) = AccountWith((January, 100), (February, 200));

        Assert.Throws<InvalidOperationException>(() => new PointsAccount(member, [lots[0]]));
        Assert.Throws<ArgumentException>(() => new PointsAccount(Member(2, "M-0002"), lots));
    }

    [Fact]
    public void Redeeming_uses_the_oldest_points_first()
    {
        var (member, account, lots) = AccountWith((February, 200), (January, 100), (March, 300));

        var allocations = account.Redeem(250, Today, "TILL-1", "Redeemed: Gift", Now);

        Assert.Equal([(2, 100), (1, 150)], allocations.Select(a => (a.LotId, a.Points)));
        Assert.Equal([50, 0, 300], lots.Select(l => l.Remaining));
        Assert.Equal(350, member.AvailablePoints);
        var entry = Assert.Single(account.Entries);
        Assert.Equal((LedgerEntryType.Redeemed, -250, 350, "TILL-1"), (entry.Type, entry.Points, entry.BalanceAfter, entry.Reference));
    }

    [Fact]
    public void Lots_earned_on_the_same_day_are_used_in_the_order_they_were_earned()
    {
        var (_, account, _) = AccountWith((January, 100), (January, 100));

        Assert.Equal([1], account.Redeem(80, Today, null, "Redeemed", Now).Select(a => a.LotId));
    }

    [Fact]
    public void More_points_than_available_cannot_be_redeemed()
    {
        var (_, account, _) = AccountWith((January, 100));

        var problem = Assert.Throws<PointsHub.Domain.Common.BusinessRuleException>(() => account.Redeem(110, Today, null, "Redeemed", Now));

        Assert.Equal("insufficient_points", problem.Code);
        Assert.Equal("Member M-0001 has 100 points available; 110 points cannot be redeemed.", problem.Message);
    }

    [Fact]
    public void A_suspended_member_can_neither_earn_nor_redeem()
    {
        var (member, account, _) = AccountWith((January, 100));
        member.Suspend(null, Today);

        Assert.Equal("member_suspended", CodeOf(() => account.Redeem(100, Today, null, "Redeemed", Now)));
        Assert.Equal("member_suspended", CodeOf(() => account.Earn(100, 9, Today, Today.AddMonths(12), "P-9", Now)));
    }

    [Fact]
    public void A_return_takes_points_back_from_the_purchase_first()
    {
        var (member, account, lots) = AccountWith((January, 100), (February, 300));

        var result = account.Reverse(120, lots[1], Today, "P-101", Now);

        Assert.Equal(new ReversalResult(120, 120, 0, 0, 0), result);
        Assert.Equal((100, 180, 120), (lots[0].Remaining, lots[1].Remaining, lots[1].ReversedPoints));
        Assert.Equal(280, member.AvailablePoints);
        Assert.Equal("120 points reversed for a return on purchase P-101: 120 points unused from the purchase", account.Entries[0].Description);
    }

    [Fact]
    public void Spent_points_come_from_other_points_and_then_are_owed()
    {
        var (member, account, lots) = AccountWith((January, 100), (February, 300));
        account.Redeem(350, Today, null, "Redeemed", Now);

        var result = account.Reverse(300, lots[1], Today, "P-101", Now);

        Assert.Equal(new ReversalResult(300, 50, 0, 0, 250), result);
        Assert.Equal((0, 250), (member.AvailablePoints, member.OwedPoints));
        var entry = account.Entries[^1];
        Assert.Equal((LedgerEntryType.Reversed, -50, 0, 250), (entry.Type, entry.Points, entry.BalanceAfter, entry.OwedAfter));
    }

    [Fact]
    public void Spent_points_are_taken_from_the_oldest_other_lot_before_any_are_owed()
    {
        var (member, account, lots) = AccountWith((January, 400), (February, 300), (March, 200));
        account.Redeem(500, Today, null, "Redeemed", Now);

        var result = account.Reverse(300, lots[1], Today, "P-101", Now);

        Assert.Equal(new ReversalResult(300, 200, 0, 100, 0), result);
        Assert.Equal([0, 0, 100], lots.Select(l => l.Remaining));
        Assert.Equal((100, 0), (member.AvailablePoints, member.OwedPoints));
    }

    [Fact]
    public void Owed_points_are_settled_from_the_next_points_earned()
    {
        var (member, account, lots) = AccountWith((January, 300));
        account.Redeem(300, Today, null, "Redeemed", Now);
        account.Reverse(300, lots[0], Today, "P-100", Now);

        var partly = account.Earn(200, 5, Today, Today.AddMonths(12), "P-5", Now);
        Assert.Equal((0, 0, 100), (partly.Remaining, member.AvailablePoints, member.OwedPoints));

        var settled = account.Earn(250, 6, Today, Today.AddMonths(12), "P-6", Now);
        Assert.Equal((150, 150, 0), (settled.Remaining, member.AvailablePoints, member.OwedPoints));

        var types = account.Entries.Select(e => (e.Type, e.Points, e.BalanceAfter, e.OwedAfter)).ToList();
        Assert.Equal(
            [
                (LedgerEntryType.Redeemed, -300, 0, 0),
                (LedgerEntryType.Reversed, 0, 0, 300),
                (LedgerEntryType.Earned, 200, 200, 300),
                (LedgerEntryType.Settled, -200, 0, 100),
                (LedgerEntryType.Earned, 250, 250, 100),
                (LedgerEntryType.Settled, -100, 150, 0),
            ],
            types);
    }

    [Fact]
    public void Reversed_points_that_had_expired_are_written_off()
    {
        var (member, account, lots) = AccountWith((January.AddYears(-1), 500), (March, 100));
        account.Redeem(200, Today, null, "Redeemed", Now);
        account.ExpireDue(Today, Now);

        var result = account.Reverse(450, lots[0], Today, "P-100", Now);

        Assert.Equal(new ReversalResult(450, 0, 300, 100, 50), result);
        Assert.Equal((300, 300), (lots[0].ExpiredPoints, lots[0].WrittenOffPoints));
        Assert.Equal((0, 50), (member.AvailablePoints, member.OwedPoints));
        Assert.Equal(
            "450 points reversed for a return on purchase P-100: 300 points had already expired; 100 points from other points; 50 points already spent are owed",
            account.Entries[^1].Description);
    }

    [Fact]
    public void A_closed_membership_owes_nothing_for_points_already_spent()
    {
        var (member, account, lots) = AccountWith((January, 300));
        account.Redeem(300, Today, null, "Redeemed", Now);
        member.Close(null, Today);

        var result = account.Reverse(300, lots[0], Today, "P-100", Now);

        Assert.Equal(new ReversalResult(300, 0, 0, 0, 0), result);
        Assert.Equal(0, member.OwedPoints);
        Assert.EndsWith("300 points already spent are not owed as the membership is closed", account.Entries[^1].Description, StringComparison.Ordinal);
    }

    [Fact]
    public void Reversing_nothing_changes_nothing_and_points_need_their_lot()
    {
        var (_, account, lots) = AccountWith((January, 300));

        Assert.Equal(ReversalResult.None, account.Reverse(0, null, Today, "P-100", Now));
        Assert.Empty(account.Entries);
        Assert.Throws<ArgumentException>(() => account.Reverse(10, null, Today, "P-100", Now));
        Assert.Throws<InvalidOperationException>(() => account.Reverse(301, lots[0], Today, "P-100", Now));
    }

    [Fact]
    public void Lots_expire_on_their_expiry_date_with_what_is_left()
    {
        var (member, account, lots) = AccountWith((Today.AddYears(-1), 300), (Today.AddYears(-1).AddDays(1), 200), (January, 100));
        account.Redeem(100, Today, null, "Redeemed", Now);

        var expired = account.ExpireDue(Today, Now);

        Assert.Equal(new ExpiryResult(1, 200), expired);
        Assert.Equal([0, 200, 100], lots.Select(l => l.Remaining));
        Assert.Equal(300, member.AvailablePoints);
        var entry = account.Entries[^1];
        Assert.Equal((LedgerEntryType.Expired, -200, 300), (entry.Type, entry.Points, entry.BalanceAfter));
        Assert.Equal("200 points earned on 2025-03-16 expired at the end of 2026-03-15", entry.Description);
        Assert.Equal(new ExpiryResult(0, 0), account.ExpireDue(Today, Now));
    }

    [Fact]
    public void Notice_is_given_once_for_points_expiring_within_the_notice_period()
    {
        var (member, account, lots) = AccountWith(
            (Today.AddYears(-1).AddDays(10), 100),
            (Today.AddYears(-1).AddDays(10), 50),
            (Today.AddYears(-1).AddDays(30), 70),
            (Today.AddYears(-1).AddDays(31), 90));

        var notices = account.GiveExpiryNotices(Today, 30, Now);

        Assert.Equal([new ExpiryNotice(Today.AddDays(10), 150), new ExpiryNotice(Today.AddDays(30), 70)], notices);
        Assert.Equal([Today, Today, Today, null], lots.Select(l => l.NoticeSentOn));
        Assert.Equal(2, member.DequeueDomainEvents().OfType<PointsExpiring>().Count());
        Assert.Empty(account.GiveExpiryNotices(Today, 30, Now));
        Assert.Empty(account.GiveExpiryNotices(Today.AddDays(1), 0, Now));
        Assert.Equal([new ExpiryNotice(Today.AddDays(31), 90)], account.GiveExpiryNotices(Today.AddDays(1), 30, Now));
    }

    [Fact]
    public void Points_already_used_are_not_given_notice()
    {
        var (_, account, _) = AccountWith((Today.AddYears(-1).AddDays(10), 100));
        account.Redeem(100, Today, null, "Redeemed", Now);

        Assert.Empty(account.GiveExpiryNotices(Today, 30, Now));
    }

    [Fact]
    public void Closing_forfeits_the_points_left_and_writes_off_what_is_owed()
    {
        var (member, account, lots) = AccountWith((January, 300), (February, 100));
        account.Redeem(300, Today, null, "Redeemed", Now);
        account.Reverse(300, lots[0], Today, "P-100", Now);

        var forfeited = account.ForfeitAll(Today, "membership closed", Now);

        Assert.Equal(0, forfeited);
        Assert.Equal((0, 0), (member.AvailablePoints, member.OwedPoints));
        Assert.Equal("0 points forfeited and 200 points owed written off: membership closed", account.Entries[^1].Description);
    }

    [Fact]
    public void Closing_with_points_left_forfeits_them_all()
    {
        var (member, account, _) = AccountWith((January, 300), (February, 100));

        Assert.Equal(400, account.ForfeitAll(Today, "membership closed", Now));
        Assert.Equal(0, member.AvailablePoints);
        Assert.Equal((LedgerEntryType.Forfeited, -400), (account.Entries[^1].Type, account.Entries[^1].Points));
        Assert.Equal(0, account.ForfeitAll(Today, "again", Now));
    }

    [Fact]
    public void Only_points_earned_in_the_last_twelve_months_count_for_tiers()
    {
        var (_, account, lots) = AccountWith((Today.AddYears(-1), 500), (Today.AddYears(-1).AddDays(1), 300), (January, 200));
        account.Reverse(50, lots[2], Today, "P-102", Now);

        Assert.Equal(450, EarningWindow.EarnedLast12Months(lots, Today));
        Assert.Equal(Today.AddYears(-1), EarningWindow.ClosedBefore(Today));
    }
}

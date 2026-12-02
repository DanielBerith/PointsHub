using PointsHub.Domain.Common;
using PointsHub.Domain.Members;
using PointsHub.Domain.Tiers;
using static PointsHub.UnitTests.TestData;

namespace PointsHub.UnitTests.Domain;

public class MemberTests
{
    [Fact]
    public void A_new_member_starts_active_in_the_base_tier_with_no_points()
    {
        var member = new Member(" m-0001 ", " Member 001 ", Today, Tiers()[0], Now);

        Assert.Equal(("M-0001", "Member 001", MemberStatus.Active, "MEMBER", Today), (member.Number, member.Name, member.Status, member.TierCode, member.TierSince));
        Assert.Equal((0, 0), (member.AvailablePoints, member.OwedPoints));
        Assert.Throws<ArgumentException>(() => new Member("M-1", "Member 001", Today, Tiers()[1], Now));
    }

    [Fact]
    public void A_member_can_be_suspended_reactivated_and_closed()
    {
        var member = Member();

        member.Suspend(" Card reported lost ", Today);
        Assert.Equal((MemberStatus.Suspended, "Card reported lost", Today), (member.Status, member.StatusReason, member.StatusChangedOn));
        Assert.Equal([MemberStatus.Active, MemberStatus.Closed], member.AllowedTransitions);

        member.Reactivate(Today.AddDays(1));
        Assert.Equal((MemberStatus.Active, null), (member.Status, member.StatusReason));

        member.Close("Moved away", Today.AddDays(2));
        Assert.Equal(MemberStatus.Closed, member.Status);
        Assert.Empty(member.AllowedTransitions);
    }

    [Fact]
    public void Invalid_status_changes_are_refused()
    {
        var member = Member();

        Assert.Throws<InvalidStatusTransitionException>(() => member.Reactivate(Today));
        member.Close(null, Today);
        Assert.Throws<InvalidStatusTransitionException>(() => member.Reactivate(Today));
        Assert.Throws<InvalidStatusTransitionException>(() => member.Suspend(null, Today));
    }

    [Fact]
    public void Only_an_active_member_can_earn_and_redeem()
    {
        var member = Member();
        member.EnsureActive("earn points");

        member.Suspend(null, Today);
        Assert.Equal("member_suspended", CodeOf(() => member.EnsureActive("earn points")));

        member.Close(null, Today);
        Assert.Equal("member_closed", CodeOf(() => member.EnsureActive("redeem points")));
    }

    [Fact]
    public void Moving_up_a_tier_raises_tier_changed_as_an_upgrade()
    {
        var member = Member();
        var tiers = Tiers();

        var move = member.MoveToTier(tiers[2], 2_600, tiers, Today, Now);

        Assert.Equal(new TierMove("MEMBER", "GOLD", true), move);
        Assert.Equal(("GOLD", 3, Today), (member.TierCode, member.TierId, member.TierSince));
        var changed = Assert.IsType<TierChanged>(Assert.Single(member.DequeueDomainEvents()));
        Assert.Equal(new TierChanged(1, "M-0001", "MEMBER", "GOLD", 2_600, true, Now), changed);
    }

    [Fact]
    public void Moving_down_a_tier_is_a_downgrade_and_staying_put_changes_nothing()
    {
        var member = Member();
        var tiers = Tiers();
        member.MoveToTier(tiers[2], 3_000, tiers, Today, Now);
        member.ClearDomainEvents();

        Assert.Null(member.MoveToTier(tiers[2], 2_800, tiers, Today, Now));
        Assert.False(member.HasDomainEvents);

        var move = member.MoveToTier(TierLadder.TierFor(900, tiers), 900, tiers, Today.AddDays(1), Now);

        Assert.Equal(new TierMove("GOLD", "MEMBER", false), move);
        Assert.False(Assert.IsType<TierChanged>(Assert.Single(member.DequeueDomainEvents())).IsUpgrade);
    }

    [Fact]
    public void A_closed_membership_is_reassigned_without_announcing_a_tier_change()
    {
        var member = Member();
        var tiers = Tiers();
        Assert.Throws<InvalidOperationException>(() => member.ReassignClosed(tiers[1], Today));

        member.Close(null, Today);
        member.ReassignClosed(tiers[1], Today);

        Assert.Equal("SILVER", member.TierCode);
        Assert.False(member.HasDomainEvents);
    }

    [Fact]
    public void Notice_of_expiring_points_raises_points_expiring()
    {
        var member = Member();

        member.NoticeExpiring(250, Today.AddDays(20), Now);

        Assert.Equal(new PointsExpiring(1, "M-0001", 250, Today.AddDays(20), Now), Assert.Single(member.DequeueDomainEvents()));
    }

    [Theory]
    [InlineData("", "Member")]
    [InlineData("M 1", "Member")]
    [InlineData("M-1", "")]
    public void Number_and_name_are_checked(string number, string name)
    {
        Assert.NotNull(CodeOf(() => new Member(number, name, Today, Tiers()[0], Now)));
    }
}

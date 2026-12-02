using PointsHub.Domain.Common;
using PointsHub.Domain.Tiers;

namespace PointsHub.Domain.Members;

public enum MemberStatus
{
    Active,
    Suspended,
    Closed,
}

public sealed record TierChanged(
    int MemberId,
    string MemberNumber,
    string FromTier,
    string ToTier,
    int EarnedLast12Months,
    bool IsUpgrade,
    DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>A change of tier: from and to which tier, and whether it is a step up.</summary>
public sealed record TierMove(string From, string To, bool IsUpgrade);

public sealed record PointsExpiring(int MemberId, string MemberNumber, int Points, DateOnly ExpiresOn, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>
/// A member of the loyalty programme. The member keeps their current tier and a running balance; the points
/// themselves are held in lots, one per purchase, which are used and expire oldest first.
/// </summary>
public sealed class Member : AggregateRoot
{
    public const string EntityName = "Member";
    public const int NumberMaxLength = 20;
    public const int NameMaxLength = 100;
    public const int ReasonMaxLength = 300;

    public static readonly StatusTransitions<MemberStatus> Transitions = new StatusTransitions<MemberStatus>(EntityName)
        .Allow(MemberStatus.Active, MemberStatus.Suspended, MemberStatus.Closed)
        .Allow(MemberStatus.Suspended, MemberStatus.Active, MemberStatus.Closed);

    private Member()
    {
    }

    public Member(string number, string name, DateOnly joinedOn, TierLevel baseTier, DateTimeOffset now)
    {
        if (!baseTier.IsBase)
        {
            throw new ArgumentException("A new member starts in the base tier.", nameof(baseTier));
        }

        Number = Guard.Code(number, "Number", NumberMaxLength);
        Name = Guard.Text(name, "Name", NameMaxLength);
        JoinedOn = joinedOn;
        Status = MemberStatus.Active;
        TierId = baseTier.Id;
        TierCode = baseTier.Code;
        TierSince = joinedOn;
        CreatedAt = now;
    }

    public string Number { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public DateOnly JoinedOn { get; private set; }

    public MemberStatus Status { get; private set; }

    public string? StatusReason { get; private set; }

    public DateOnly? StatusChangedOn { get; private set; }

    public int TierId { get; private set; }

    public string TierCode { get; private set; } = string.Empty;

    public DateOnly TierSince { get; private set; }

    /// <summary>Points the member can redeem: what is left in their lots.</summary>
    public int AvailablePoints { get; private set; }

    /// <summary>Points reversed by returns after they had been spent; the next points earned settle them first.</summary>
    public int OwedPoints { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public IReadOnlyList<MemberStatus> AllowedTransitions => Transitions.AllowedFrom(Status);

    public void Rename(string name) => Name = Guard.Text(name, "Name", NameMaxLength);

    public void Suspend(string? reason, DateOnly today) => ChangeStatus(MemberStatus.Suspended, reason, today);

    public void Reactivate(DateOnly today) => ChangeStatus(MemberStatus.Active, null, today);

    /// <summary>Closes the membership for good. The points left are forfeited by the caller's points account.</summary>
    public void Close(string? reason, DateOnly today) => ChangeStatus(MemberStatus.Closed, reason, today);

    /// <summary>Refuses earning or redeeming unless the membership is active.</summary>
    public void EnsureActive(string action)
    {
        switch (Status)
        {
            case MemberStatus.Suspended:
                throw new BusinessRuleException("member_suspended", $"Member {Number} is suspended and cannot {action}.");
            case MemberStatus.Closed:
                throw new BusinessRuleException("member_closed", $"Member {Number} is closed and cannot {action}.");
        }
    }

    /// <summary>
    /// Moves the member to the tier their points now reach, if it differs, and raises tier changed. Returns the
    /// move, or null when the member stays where they are.
    /// </summary>
    public TierMove? MoveToTier(TierLevel tier, int earnedLast12Months, IReadOnlyCollection<TierLevel> tiers, DateOnly today, DateTimeOffset now)
    {
        if (tier.Id == TierId)
        {
            return null;
        }

        var from = tiers.FirstOrDefault(t => t.Id == TierId);
        var move = new TierMove(TierCode, tier.Code, from is null || tier.MinPoints > from.MinPoints);
        TierId = tier.Id;
        TierCode = tier.Code;
        TierSince = today;
        Raise(() => new TierChanged(Id, Number, move.From, move.To, earnedLast12Months, move.IsUpgrade, now));
        return move;
    }

    /// <summary>
    /// Puts a closed membership in another tier because its tier was removed. The membership is over, so no tier
    /// change is announced.
    /// </summary>
    public void ReassignClosed(TierLevel tier, DateOnly today)
    {
        if (Status != MemberStatus.Closed)
        {
            throw new InvalidOperationException("Only a closed membership is reassigned without a tier change.");
        }

        TierId = tier.Id;
        TierCode = tier.Code;
        TierSince = today;
    }

    /// <summary>Gives notice that points are about to expire; raised once for each expiry date.</summary>
    public void NoticeExpiring(int points, DateOnly expiresOn, DateTimeOffset now) =>
        Raise(() => new PointsExpiring(Id, Number, points, expiresOn, now));

    internal void SetBalance(int available, int owed)
    {
        AvailablePoints = available;
        OwedPoints = owed;
    }

    private void ChangeStatus(MemberStatus to, string? reason, DateOnly today)
    {
        Transitions.EnsureCanTransition(Status, to);
        Status = to;
        StatusReason = Guard.OptionalText(reason, "Reason", ReasonMaxLength);
        StatusChangedOn = today;
    }
}

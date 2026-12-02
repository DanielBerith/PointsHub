using PointsHub.Domain.Common;
using PointsHub.Domain.Members;
using PointsHub.Domain.Points;
using PointsHub.Domain.Settings;

namespace PointsHub.Domain.Redemptions;

/// <summary>Points a member spent, and the lots they came from, oldest first.</summary>
public sealed class Redemption : AggregateRoot
{
    public const string EntityName = "Redemption";
    public const int DescriptionMaxLength = 200;
    public const int ReferenceMaxLength = 40;

    private Redemption()
    {
    }

    private Redemption(
        Member member,
        int points,
        string description,
        string? reference,
        DateOnly redeemedOn,
        IReadOnlyList<LotAllocation> allocations,
        string recordedBy,
        DateTimeOffset now)
    {
        MemberId = member.Id;
        MemberNumber = member.Number;
        Points = points;
        Description = description;
        Reference = reference;
        RedeemedOn = redeemedOn;
        BalanceAfter = member.AvailablePoints;
        Allocations = allocations.ToList();
        RecordedBy = recordedBy;
        CreatedAt = now;
    }

    public int MemberId { get; private set; }

    public string MemberNumber { get; private set; } = string.Empty;

    public int Points { get; private set; }

    /// <summary>What the points were spent on.</summary>
    public string Description { get; private set; } = string.Empty;

    /// <summary>An optional reference from the till or channel the points were spent through.</summary>
    public string? Reference { get; private set; }

    public DateOnly RedeemedOn { get; private set; }

    public int BalanceAfter { get; private set; }

    public IReadOnlyList<LotAllocation> Allocations { get; private set; } = [];

    public string RecordedBy { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>
    /// Spends points from the member's account, oldest first, after checking the programme's minimum and step.
    /// </summary>
    public static Redemption Redeem(
        Member member,
        PointsAccount account,
        ProgramSettings settings,
        int points,
        string description,
        string? reference,
        DateOnly today,
        string recordedBy,
        DateTimeOffset now)
    {
        member.EnsureActive("redeem points");
        settings.EnsureRedeemable(points);
        var text = Guard.Text(description, "Description", DescriptionMaxLength);
        var code = reference is null ? null : Guard.Code(reference, "Reference", ReferenceMaxLength);
        var allocations = account.Redeem(points, today, code, $"Redeemed: {text}", now);
        return new Redemption(member, points, text, code, today, allocations, recordedBy, now);
    }
}

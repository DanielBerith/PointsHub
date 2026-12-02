using PointsHub.Domain.Common;
using PointsHub.Domain.Earning;
using PointsHub.Domain.Members;

namespace PointsHub.Domain.Purchases;

public enum PurchaseStatus
{
    Recorded,
    PartlyReturned,
    Returned,
}

public sealed record PointsEarned(
    int PurchaseId,
    int MemberId,
    string MemberNumber,
    string Reference,
    int Points,
    DateOnly ExpiresOn,
    DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>
/// A member's purchase: lines by category, the points each line earned under the rules on the purchase date, and
/// any returns. Points are worked out when the purchase is recorded; later rule changes do not alter them.
/// </summary>
public sealed class Purchase : AggregateRoot
{
    public const string EntityName = "Purchase";
    public const int ReferenceMaxLength = 40;
    public const int MaxLines = 50;

    public static readonly StatusTransitions<PurchaseStatus> Transitions = new StatusTransitions<PurchaseStatus>(EntityName)
        .Allow(PurchaseStatus.Recorded, PurchaseStatus.PartlyReturned, PurchaseStatus.Returned)
        .Allow(PurchaseStatus.PartlyReturned, PurchaseStatus.PartlyReturned, PurchaseStatus.Returned);

    private readonly List<PurchaseLine> _lines = [];
    private readonly List<PurchaseReturn> _returns = [];

    private Purchase()
    {
    }

    public Purchase(
        Member member,
        string reference,
        DateOnly purchaseDate,
        IReadOnlyList<LineEarning> earnings,
        IReadOnlyDictionary<int, string> categoryCodes,
        DateOnly expiresOn,
        string recordedBy,
        DateTimeOffset now)
    {
        member.EnsureActive("earn points");
        if (earnings.Count is 0 or > MaxLines)
        {
            throw new BusinessRuleException("invalid_lines", $"A purchase has from 1 to {MaxLines} lines.");
        }

        MemberId = member.Id;
        MemberNumber = member.Number;
        Reference = Guard.Code(reference, "Reference", ReferenceMaxLength);
        PurchaseDate = purchaseDate;
        foreach (var earning in earnings)
        {
            Money.Amount(earning.Amount, $"The amount of line {earning.LineNumber}");
            var code = categoryCodes.TryGetValue(earning.CategoryId, out var found)
                ? found
                : throw new NotFoundException("Category", earning.CategoryId);
            _lines.Add(new PurchaseLine(earning, code));
        }

        TotalAmount = _lines.Sum(l => l.Amount);
        PointsEarned = _lines.Sum(l => l.Points);
        ExpiresOn = expiresOn;
        Status = PurchaseStatus.Recorded;
        RecordedBy = recordedBy;
        CreatedAt = now;

        if (PointsEarned > 0)
        {
            var (memberId, number, points) = (MemberId, MemberNumber, PointsEarned);
            Raise(() => new PointsEarned(Id, memberId, number, Reference, points, expiresOn, now));
        }
    }

    public int MemberId { get; private set; }

    public string MemberNumber { get; private set; } = string.Empty;

    public string Reference { get; private set; } = string.Empty;

    public DateOnly PurchaseDate { get; private set; }

    public PurchaseStatus Status { get; private set; }

    public decimal TotalAmount { get; private set; }

    public decimal ReturnedAmount { get; private set; }

    public int PointsEarned { get; private set; }

    public int PointsReversed { get; private set; }

    /// <summary>The first day the purchase's points can no longer be used.</summary>
    public DateOnly ExpiresOn { get; private set; }

    public string RecordedBy { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public IReadOnlyList<PurchaseLine> Lines => _lines;

    public IReadOnlyList<PurchaseReturn> Returns => _returns;

    public int NetPoints => PointsEarned - PointsReversed;

    public IReadOnlyList<PurchaseStatus> AllowedTransitions => Transitions.AllowedFrom(Status);

    /// <summary>
    /// Records goods taken back: the given amounts, or everything not yet returned. Returns the new return, whose
    /// points the caller reverses on the member's points account and settles.
    /// </summary>
    public PurchaseReturn RecordReturn(
        IReadOnlyList<ReturnLineRequest>? lines,
        DateOnly returnDate,
        string? reason,
        DateOnly today,
        string recordedBy,
        DateTimeOffset now)
    {
        if (Transitions.IsFinal(Status))
        {
            throw new InvalidStatusTransitionException(EntityName, Status.ToString(), PurchaseStatus.Returned.ToString());
        }

        if (returnDate < PurchaseDate)
        {
            throw new BusinessRuleException("return_before_purchase", $"A return cannot be dated before the purchase on {PurchaseDate:yyyy-MM-dd}.");
        }

        if (returnDate > today)
        {
            throw new BusinessRuleException("return_in_future", "A return cannot be dated in the future.");
        }

        var returned = ReturnCalculator.Calculate(_lines, Reference, lines);
        var purchaseReturn = new PurchaseReturn(
            returnDate,
            Guard.OptionalText(reason, "Reason", PurchaseReturn.ReasonMaxLength),
            returned,
            recordedBy,
            now);
        foreach (var line in returned)
        {
            _lines.Single(l => l.LineNumber == line.LineNumber).Return(line.Amount, line.Points);
        }

        _returns.Add(purchaseReturn);
        ReturnedAmount += purchaseReturn.Amount;
        PointsReversed += purchaseReturn.PointsReversed;
        var status = _lines.All(l => l.RemainingAmount == 0) ? PurchaseStatus.Returned : PurchaseStatus.PartlyReturned;
        Transitions.EnsureCanTransition(Status, status);
        Status = status;
        return purchaseReturn;
    }
}

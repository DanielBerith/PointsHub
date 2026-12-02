using PointsHub.Domain.Points;

namespace PointsHub.Domain.Purchases;

/// <summary>Goods taken back from a purchase, and what happened to the points they had earned.</summary>
public sealed class PurchaseReturn
{
    public const int ReasonMaxLength = 300;

    private PurchaseReturn()
    {
    }

    internal PurchaseReturn(DateOnly returnDate, string? reason, IReadOnlyList<ReturnedLine> lines, string recordedBy, DateTimeOffset recordedAt)
    {
        ReturnDate = returnDate;
        Reason = reason;
        Lines = lines.ToList();
        Amount = lines.Sum(l => l.Amount);
        PointsReversed = lines.Sum(l => l.Points);
        RecordedBy = recordedBy;
        RecordedAt = recordedAt;
    }

    public int Id { get; private set; }

    public DateOnly ReturnDate { get; private set; }

    public string? Reason { get; private set; }

    public IReadOnlyList<ReturnedLine> Lines { get; private set; } = [];

    public decimal Amount { get; private set; }

    public int PointsReversed { get; private set; }

    /// <summary>Reversed points taken from what was left of the purchase's points.</summary>
    public int PointsFromPurchase { get; private set; }

    /// <summary>Reversed points that had already expired.</summary>
    public int PointsWrittenOff { get; private set; }

    /// <summary>Reversed points taken from the member's other points.</summary>
    public int PointsFromOtherPoints { get; private set; }

    /// <summary>Reversed points the member had spent and now owes.</summary>
    public int PointsOwed { get; private set; }

    public string RecordedBy { get; private set; } = string.Empty;

    public DateTimeOffset RecordedAt { get; private set; }

    /// <summary>Records how the member's points account took the points back.</summary>
    public void Settle(ReversalResult result)
    {
        if (result.Reversed != PointsReversed)
        {
            throw new ArgumentException($"The return reverses {PointsReversed} points, not {result.Reversed}.", nameof(result));
        }

        PointsFromPurchase = result.FromPurchase;
        PointsWrittenOff = result.WrittenOff;
        PointsFromOtherPoints = result.FromOtherPoints;
        PointsOwed = result.Owed;
    }
}

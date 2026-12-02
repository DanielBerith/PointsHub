namespace PointsHub.Domain.Points;

/// <summary>
/// The points earned on one purchase. They are used, reversed, expire or are forfeited from here, oldest lot
/// first; <see cref="Remaining"/> is what can still be redeemed.
/// </summary>
public sealed class PointsLot : Common.Entity
{
    private PointsLot()
    {
    }

    internal PointsLot(int memberId, int? purchaseId, DateOnly earnedOn, DateOnly expiresOn, int points, DateTimeOffset now)
    {
        MemberId = memberId;
        PurchaseId = purchaseId;
        EarnedOn = earnedOn;
        ExpiresOn = expiresOn;
        Points = points;
        Remaining = points;
        CreatedAt = now;
    }

    public int MemberId { get; private set; }

    public int? PurchaseId { get; private set; }

    public DateOnly EarnedOn { get; private set; }

    /// <summary>The first day the points can no longer be used.</summary>
    public DateOnly ExpiresOn { get; private set; }

    public int Points { get; private set; }

    public int Remaining { get; private set; }

    /// <summary>Points that were left when the lot expired.</summary>
    public int ExpiredPoints { get; private set; }

    /// <summary>Points taken back because the purchase was returned; they no longer count as earned.</summary>
    public int ReversedPoints { get; private set; }

    /// <summary>Reversed points that had already expired, so there was nothing to take back for them.</summary>
    public int WrittenOffPoints { get; private set; }

    /// <summary>The day the member was told these points were about to expire.</summary>
    public DateOnly? NoticeSentOn { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>The points still counted as earned, for tiers.</summary>
    public int NetPoints => Points - ReversedPoints;

    public bool IsExpired => ExpiredPoints > 0;

    internal void Take(int points)
    {
        if (points < 0 || points > Remaining)
        {
            throw new InvalidOperationException($"Cannot take {points} points from a lot with {Remaining} left.");
        }

        Remaining -= points;
    }

    internal int Expire()
    {
        var points = Remaining;
        ExpiredPoints += points;
        Remaining = 0;
        return points;
    }

    internal void MarkReversed(int points)
    {
        if (points < 0 || ReversedPoints + points > Points)
        {
            throw new InvalidOperationException($"Cannot reverse {points} more points of a lot of {Points}.");
        }

        ReversedPoints += points;
    }

    /// <summary>Writes off up to <paramref name="points"/> of the expired points; returns how many were written off.</summary>
    internal int WriteOffExpired(int points)
    {
        var written = Math.Min(points, ExpiredPoints - WrittenOffPoints);
        WrittenOffPoints += written;
        return written;
    }

    internal void MarkNoticeSent(DateOnly today) => NoticeSentOn = today;
}

/// <summary>Points earned in the last 12 months, which decide the member's tier.</summary>
public static class EarningWindow
{
    public const int Months = 12;

    /// <summary>The last day before the window: points earned on or before it no longer count.</summary>
    public static DateOnly ClosedBefore(DateOnly today) => today.AddMonths(-Months);

    public static int EarnedLast12Months(IEnumerable<PointsLot> lots, DateOnly today)
    {
        var cutOff = ClosedBefore(today);
        return lots.Where(l => l.EarnedOn > cutOff).Sum(l => l.NetPoints);
    }
}

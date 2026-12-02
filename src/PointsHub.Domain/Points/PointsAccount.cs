using PointsHub.Domain.Common;
using PointsHub.Domain.Members;

namespace PointsHub.Domain.Points;

/// <summary>Points taken from one lot by a redemption.</summary>
public sealed record LotAllocation(int LotId, DateOnly EarnedOn, DateOnly ExpiresOn, int Points);

/// <summary>
/// What a return took back. <see cref="Reversed"/> is split into the points still unused in the purchase's own
/// lot, points of that lot that had expired (written off, as there was nothing left to take), points taken from
/// the member's other lots, and points owed because they had already been spent.
/// </summary>
public sealed record ReversalResult(int Reversed, int FromPurchase, int WrittenOff, int FromOtherPoints, int Owed)
{
    public static readonly ReversalResult None = new(0, 0, 0, 0, 0);

    /// <summary>The points that came off the balance.</summary>
    public int Recovered => FromPurchase + FromOtherPoints;
}

/// <summary>The lots and points the daily job expired for one member.</summary>
public sealed record ExpiryResult(int Lots, int Points);

/// <summary>A notice that points are about to expire, for one expiry date.</summary>
public sealed record ExpiryNotice(DateOnly ExpiresOn, int Points);

/// <summary>
/// A member's points: their open lots and the ledger entries each change writes. Points are always used oldest
/// first, by the date they were earned. The account keeps the member's balance in step with the lots, so it must
/// be given every lot of the member with points left.
/// </summary>
public sealed class PointsAccount
{
    private readonly Member _member;
    private readonly List<PointsLot> _lots;
    private readonly List<LedgerEntry> _entries = [];

    /// <param name="member">The member.</param>
    /// <param name="lots">Every lot of the member with points left, plus any other lot the change concerns.</param>
    public PointsAccount(Member member, IEnumerable<PointsLot> lots)
    {
        _member = member;
        _lots = lots.Distinct().ToList();
        if (_lots.Any(l => l.MemberId != member.Id))
        {
            throw new ArgumentException("Every lot must belong to the member.", nameof(lots));
        }

        if (Available != member.AvailablePoints)
        {
            throw new InvalidOperationException(
                $"Member {member.Number} has a balance of {member.AvailablePoints} but the lots given hold {Available}; every open lot must be loaded.");
        }
    }

    public int Available => _lots.Sum(l => l.Remaining);

    public IReadOnlyList<LedgerEntry> Entries => _entries;

    public IReadOnlyList<PointsLot> Lots => _lots;

    /// <summary>
    /// Adds points earned on a purchase as a new lot. Points the member owes from earlier returns are settled from
    /// it first.
    /// </summary>
    public PointsLot Earn(int points, int? purchaseId, DateOnly earnedOn, DateOnly expiresOn, string reference, DateTimeOffset now)
    {
        _member.EnsureActive("earn points");
        if (points <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(points), "Only purchases that earn points create a lot.");
        }

        var lot = new PointsLot(_member.Id, purchaseId, earnedOn, expiresOn, points, now);
        _lots.Add(lot);
        var owed = _member.OwedPoints;
        Record(
            LedgerEntryType.Earned,
            points,
            owed,
            earnedOn,
            reference,
            $"Earned on purchase {reference}; usable until {expiresOn.AddDays(-1):yyyy-MM-dd}",
            now);
        if (owed > 0)
        {
            var settled = Math.Min(owed, points);
            lot.Take(settled);
            Record(
                LedgerEntryType.Settled,
                -settled,
                owed - settled,
                earnedOn,
                reference,
                $"{Money.Points(settled)} owed from returns settled from purchase {reference}",
                now);
        }

        return lot;
    }

    /// <summary>Spends points, oldest first.</summary>
    public IReadOnlyList<LotAllocation> Redeem(int points, DateOnly today, string? reference, string description, DateTimeOffset now)
    {
        _member.EnsureActive("redeem points");
        if (points <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(points), "A redemption spends at least one point.");
        }

        if (points > Available)
        {
            throw new BusinessRuleException(
                "insufficient_points",
                $"Member {_member.Number} has {Money.Points(Available)} available; {Money.Points(points)} cannot be redeemed.");
        }

        var allocations = TakeOldestFirst(points);
        Record(LedgerEntryType.Redeemed, -points, _member.OwedPoints, today, reference, description, now);
        return allocations;
    }

    /// <summary>
    /// Takes back points earned on a returned purchase. They come from what is left of the purchase's own lot
    /// first. Points of that lot that have expired are written off, since the member no longer has them. The rest
    /// were spent: they come from the member's other points, oldest first, and what those cannot cover is owed and
    /// settled from the next points earned. A closed membership owes nothing.
    /// </summary>
    public ReversalResult Reverse(int points, PointsLot? purchaseLot, DateOnly today, string reference, DateTimeOffset now)
    {
        if (points <= 0)
        {
            return ReversalResult.None;
        }

        if (purchaseLot is null)
        {
            throw new ArgumentException("Points can only be reversed from the lot they were earned in.", nameof(purchaseLot));
        }

        if (purchaseLot.MemberId != _member.Id)
        {
            throw new ArgumentException("The lot belongs to another member.", nameof(purchaseLot));
        }

        if (!_lots.Contains(purchaseLot))
        {
            _lots.Add(purchaseLot);
        }

        purchaseLot.MarkReversed(points);
        var fromPurchase = Math.Min(points, purchaseLot.Remaining);
        purchaseLot.Take(fromPurchase);
        var writtenOff = purchaseLot.WriteOffExpired(points - fromPurchase);
        var spent = points - fromPurchase - writtenOff;
        var closed = _member.Status == MemberStatus.Closed;
        var fromOthers = closed ? 0 : Math.Min(spent, Available);
        TakeOldestFirst(fromOthers);
        var owed = closed ? 0 : spent - fromOthers;
        var result = new ReversalResult(points, fromPurchase, writtenOff, fromOthers, owed);
        Record(LedgerEntryType.Reversed, -result.Recovered, _member.OwedPoints + owed, today, reference, DescribeReversal(result, reference, closed), now);
        return result;
    }

    /// <summary>Expires what is left of every lot whose expiry date has come.</summary>
    public ExpiryResult ExpireDue(DateOnly today, DateTimeOffset now)
    {
        var due = _lots.Where(l => l.Remaining > 0 && l.ExpiresOn <= today).OrderBy(l => l.EarnedOn).ThenBy(Order).ToList();
        var total = 0;
        foreach (var lot in due)
        {
            var points = lot.Expire();
            total += points;
            Record(
                LedgerEntryType.Expired,
                -points,
                _member.OwedPoints,
                today,
                null,
                $"{Money.Points(points)} earned on {lot.EarnedOn:yyyy-MM-dd} expired at the end of {lot.ExpiresOn.AddDays(-1):yyyy-MM-dd}",
                now);
        }

        return new ExpiryResult(due.Count, total);
    }

    /// <summary>
    /// Gives notice of points expiring within <paramref name="noticeDays"/>, once per lot, grouped by expiry date.
    /// </summary>
    public IReadOnlyList<ExpiryNotice> GiveExpiryNotices(DateOnly today, int noticeDays, DateTimeOffset now)
    {
        if (noticeDays == 0)
        {
            return [];
        }

        var due = _lots
            .Where(l => l.Remaining > 0 && l.NoticeSentOn is null && l.ExpiresOn > today && l.ExpiresOn <= today.AddDays(noticeDays))
            .GroupBy(l => l.ExpiresOn)
            .OrderBy(g => g.Key)
            .ToList();
        var notices = new List<ExpiryNotice>();
        foreach (var group in due)
        {
            var points = group.Sum(l => l.Remaining);
            foreach (var lot in group)
            {
                lot.MarkNoticeSent(today);
            }

            _member.NoticeExpiring(points, group.Key, now);
            notices.Add(new ExpiryNotice(group.Key, points));
        }

        return notices;
    }

    /// <summary>
    /// Takes away every point left and writes off any points owed, when the membership closes. Returns the points
    /// forfeited.
    /// </summary>
    public int ForfeitAll(DateOnly today, string reason, DateTimeOffset now)
    {
        var total = Available;
        var owed = _member.OwedPoints;
        if (total == 0 && owed == 0)
        {
            return 0;
        }

        TakeOldestFirst(total);
        var description = owed == 0
            ? $"{Money.Points(total)} forfeited: {reason}"
            : $"{Money.Points(total)} forfeited and {Money.Points(owed)} owed written off: {reason}";
        Record(LedgerEntryType.Forfeited, -total, 0, today, null, description, now);
        return total;
    }

    private static string DescribeReversal(ReversalResult result, string reference, bool closed)
    {
        var parts = new List<string>();
        if (result.FromPurchase > 0)
        {
            parts.Add($"{Money.Points(result.FromPurchase)} unused from the purchase");
        }

        if (result.WrittenOff > 0)
        {
            parts.Add($"{Money.Points(result.WrittenOff)} had already expired");
        }

        if (result.FromOtherPoints > 0)
        {
            parts.Add($"{Money.Points(result.FromOtherPoints)} from other points");
        }

        if (result.Owed > 0)
        {
            parts.Add($"{Money.Points(result.Owed)} already spent are owed");
        }

        var spentWhileClosed = result.Reversed - result.FromPurchase - result.WrittenOff;
        if (closed && spentWhileClosed > 0)
        {
            parts.Add($"{Money.Points(spentWhileClosed)} already spent are not owed as the membership is closed");
        }

        return $"{Money.Points(result.Reversed)} reversed for a return on purchase {reference}: {string.Join("; ", parts)}";
    }

    private static int Order(PointsLot lot) => lot.Id == 0 ? int.MaxValue : lot.Id;

    private List<LotAllocation> TakeOldestFirst(int points)
    {
        var allocations = new List<LotAllocation>();
        foreach (var lot in _lots.Where(l => l.Remaining > 0).OrderBy(l => l.EarnedOn).ThenBy(Order).ToList())
        {
            if (points == 0)
            {
                break;
            }

            var taken = Math.Min(points, lot.Remaining);
            lot.Take(taken);
            points -= taken;
            allocations.Add(new LotAllocation(lot.Id, lot.EarnedOn, lot.ExpiresOn, taken));
        }

        return allocations;
    }

    private void Record(LedgerEntryType type, int points, int owedAfter, DateOnly occurredOn, string? reference, string description, DateTimeOffset now)
    {
        _member.SetBalance(Available, owedAfter);
        _entries.Add(new LedgerEntry(_member.Id, type, points, Available, owedAfter, occurredOn, reference, description, now));
    }
}

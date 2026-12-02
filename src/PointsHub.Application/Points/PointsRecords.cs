using PointsHub.Application.Abstractions;
using PointsHub.Domain.Members;
using PointsHub.Domain.Points;
using PointsHub.Domain.Settings;
using PointsHub.Domain.Tiers;
using Microsoft.EntityFrameworkCore;

namespace PointsHub.Application.Points;

/// <summary>Loading what a change to a member's points needs, and settling their tier afterwards.</summary>
public static class PointsRecords
{
    public static Task<ProgramSettings> SettingsAsync(this IAppDbContext db, CancellationToken cancellationToken) =>
        db.Settings.SingleAsync(s => s.Id == ProgramSettings.SingletonId, cancellationToken);

    /// <summary>
    /// The member's points account, with every lot that has points left. Lots whose expiry date has come are
    /// expired first, so points past their date are never spent even when the daily job has not run yet.
    /// </summary>
    public static async Task<PointsAccount> AccountAsync(
        this IAppDbContext db,
        Member member,
        DateOnly today,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var lots = await db.PointsLots.Where(l => l.MemberId == member.Id && l.Remaining > 0).ToListAsync(cancellationToken);
        var account = new PointsAccount(member, lots);
        account.ExpireDue(today, now);
        return account;
    }

    /// <summary>Points earned in the 12 months up to <paramref name="today"/>, net of returns, by member.</summary>
    public static async Task<Dictionary<int, int>> EarnedLast12MonthsAsync(
        this IAppDbContext db,
        IReadOnlyCollection<int>? memberIds,
        DateOnly today,
        CancellationToken cancellationToken)
    {
        var cutOff = EarningWindow.ClosedBefore(today);
        var lots = db.PointsLots.Where(l => l.EarnedOn > cutOff);
        if (memberIds is not null)
        {
            lots = lots.Where(l => memberIds.Contains(l.MemberId));
        }

        return await lots
            .GroupBy(l => l.MemberId)
            .Select(g => new { MemberId = g.Key, Points = g.Sum(l => l.Points - l.ReversedPoints) })
            .ToDictionaryAsync(x => x.MemberId, x => x.Points, cancellationToken);
    }

    public static async Task<int> EarnedLast12MonthsAsync(this IAppDbContext db, int memberId, DateOnly today, CancellationToken cancellationToken)
    {
        var earned = await db.EarnedLast12MonthsAsync([memberId], today, cancellationToken);
        return earned.GetValueOrDefault(memberId);
    }

    public static Task<List<TierLevel>> TiersAsync(this IAppDbContext db, CancellationToken cancellationToken) =>
        db.Tiers.OrderBy(t => t.MinPoints).ToListAsync(cancellationToken);

    /// <summary>
    /// Saves pending changes, then moves the member to the tier their last 12 months of points now reach. A closed
    /// membership keeps the tier it ended in.
    /// </summary>
    public static async Task<TierMove?> SettleTierAsync(
        this IAppDbContext db,
        Member member,
        DateOnly today,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await db.SaveChangesAsync(cancellationToken);
        if (member.Status == MemberStatus.Closed)
        {
            return null;
        }

        var tiers = await db.TiersAsync(cancellationToken);
        var earned = await db.EarnedLast12MonthsAsync(member.Id, today, cancellationToken);
        var move = member.MoveToTier(TierLadder.TierFor(earned, tiers), earned, tiers, today, now);
        await db.SaveChangesAsync(cancellationToken);
        return move;
    }

    /// <summary>Moves every member whose membership is not closed to the tier their points reach.</summary>
    public static async Task<int> SettleAllTiersAsync(
        this IAppDbContext db,
        IReadOnlyCollection<TierLevel> tiers,
        DateOnly today,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var members = await db.Members.Where(m => m.Status != MemberStatus.Closed).ToListAsync(cancellationToken);
        var earned = await db.EarnedLast12MonthsAsync(null, today, cancellationToken);
        var moved = 0;
        foreach (var member in members)
        {
            var points = earned.GetValueOrDefault(member.Id);
            moved += member.MoveToTier(TierLadder.TierFor(points, tiers), points, tiers, today, now) is null ? 0 : 1;
        }

        return moved;
    }
}

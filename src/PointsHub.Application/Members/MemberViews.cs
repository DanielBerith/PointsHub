using PointsHub.Application.Abstractions;
using PointsHub.Application.Points;
using PointsHub.Domain.Members;
using PointsHub.Domain.Tiers;
using Microsoft.EntityFrameworkCore;

namespace PointsHub.Application.Members;

/// <summary>Builds member views with the figures worked out from their points: earned, next tier and next expiry.</summary>
internal static class MemberViews
{
    public static async Task<IReadOnlyList<MemberDto>> ToDtosAsync(
        this IAppDbContext db,
        IReadOnlyList<Member> members,
        DateOnly today,
        CancellationToken cancellationToken)
    {
        var ids = members.Select(m => m.Id).ToList();
        var tiers = await db.Tiers.AsNoTracking().ToListAsync(cancellationToken);
        var earned = await db.EarnedLast12MonthsAsync(ids, today, cancellationToken);
        var expiring = await db.PointsLots.AsNoTracking()
            .Where(l => ids.Contains(l.MemberId) && l.Remaining > 0)
            .GroupBy(l => new { l.MemberId, l.ExpiresOn })
            .Select(g => new { g.Key.MemberId, g.Key.ExpiresOn, Points = g.Sum(l => l.Remaining) })
            .ToListAsync(cancellationToken);
        var next = expiring.GroupBy(e => e.MemberId).ToDictionary(g => g.Key, g => g.MinBy(e => e.ExpiresOn)!);
        return members.Select(m =>
        {
            var points = earned.GetValueOrDefault(m.Id);
            var (nextTier, needed) = m.Status == MemberStatus.Closed ? (null, 0) : TierLadder.NextTier(points, tiers);
            var expiry = next.GetValueOrDefault(m.Id);
            return new MemberDto(
                m.Id,
                m.Number,
                m.Name,
                m.Status,
                m.AllowedTransitions,
                m.StatusReason,
                m.StatusChangedOn,
                m.JoinedOn,
                m.TierId,
                m.TierCode,
                tiers.FirstOrDefault(t => t.Id == m.TierId)?.Name ?? m.TierCode,
                m.TierSince,
                m.AvailablePoints,
                m.OwedPoints,
                points,
                nextTier?.Code,
                needed,
                expiry?.ExpiresOn,
                expiry?.Points ?? 0,
                m.CreatedAt);
        }).ToList();
    }

    public static async Task<MemberDto> ToDtoAsync(this IAppDbContext db, Member member, DateOnly today, CancellationToken cancellationToken) =>
        (await db.ToDtosAsync([member], today, cancellationToken))[0];
}

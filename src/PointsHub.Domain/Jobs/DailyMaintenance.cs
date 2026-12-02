using PointsHub.Domain.Members;
using PointsHub.Domain.Points;
using PointsHub.Domain.Settings;
using PointsHub.Domain.Tiers;

namespace PointsHub.Domain.Jobs;

/// <summary>The daily job's work for one member, in order: expire, give notice, then settle the tier.</summary>
public static class DailyMaintenance
{
    /// <param name="member">A member whose membership is not closed.</param>
    /// <param name="account">The member's points account, when they have points due to expire or need notice.</param>
    /// <param name="earnedLast12Months">The points the member earned in the 12 months up to today.</param>
    /// <param name="tiers">Every tier.</param>
    /// <param name="settings">The programme settings.</param>
    /// <param name="today">The day the job runs for.</param>
    /// <param name="now">The time of the run.</param>
    public static MemberDailyResult Apply(
        Member member,
        PointsAccount? account,
        int earnedLast12Months,
        IReadOnlyCollection<TierLevel> tiers,
        ProgramSettings settings,
        DateOnly today,
        DateTimeOffset now)
    {
        if (member.Status == MemberStatus.Closed)
        {
            throw new ArgumentException("A closed membership is not maintained.", nameof(member));
        }

        var expired = account?.ExpireDue(today, now) ?? new ExpiryResult(0, 0);
        var notices = account?.GiveExpiryNotices(today, settings.ExpiryNoticeDays, now) ?? [];
        var move = member.MoveToTier(TierLadder.TierFor(earnedLast12Months, tiers), earnedLast12Months, tiers, today, now);
        return new MemberDailyResult(member.Id, member.Number, expired.Lots, expired.Points, notices, move?.From, move?.To, move?.IsUpgrade);
    }
}

/// <summary>When the daily job next runs.</summary>
public static class DailySchedule
{
    /// <summary>The time from <paramref name="now"/> to the next <paramref name="runAtUtc"/>, today or tomorrow.</summary>
    public static TimeSpan DelayUntilNext(DateTimeOffset now, TimeOnly runAtUtc)
    {
        var utc = now.ToUniversalTime();
        var today = new DateTimeOffset(DateOnly.FromDateTime(utc.UtcDateTime).ToDateTime(runAtUtc), TimeSpan.Zero);
        var next = today > utc ? today : today.AddDays(1);
        return next - utc;
    }
}

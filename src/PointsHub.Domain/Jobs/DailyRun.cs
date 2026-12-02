using PointsHub.Domain.Common;
using PointsHub.Domain.Points;

namespace PointsHub.Domain.Jobs;

/// <summary>What the daily job did for one member.</summary>
public sealed record MemberDailyResult(
    int MemberId,
    string MemberNumber,
    int LotsExpired,
    int PointsExpired,
    IReadOnlyList<ExpiryNotice> Notices,
    string? TierFrom,
    string? TierTo,
    bool? IsUpgrade)
{
    public bool HasChanges => LotsExpired > 0 || Notices.Count > 0 || TierTo is not null;
}

/// <summary>
/// One run of the daily job: expiring points whose time is up, giving notice of points about to expire and moving
/// members to the tier their last 12 months of points reach. Running it again on the same day finds nothing more
/// to do, so a missed or repeated run is harmless.
/// </summary>
public sealed class DailyRun : AggregateRoot
{
    public const string EntityName = "Daily run";
    public const int SummaryMaxLength = 500;

    private DailyRun()
    {
    }

    public DailyRun(DateOnly runDate, string runBy, DateTimeOffset startedAt)
    {
        RunDate = runDate;
        RunBy = runBy;
        StartedAt = startedAt;
    }

    public DateOnly RunDate { get; private set; }

    public string RunBy { get; private set; } = string.Empty;

    public DateTimeOffset StartedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public int MembersChecked { get; private set; }

    public int LotsExpired { get; private set; }

    public int PointsExpired { get; private set; }

    public int MembersWithExpiry { get; private set; }

    public int NoticesGiven { get; private set; }

    public int PointsNoticed { get; private set; }

    public int Upgrades { get; private set; }

    public int Downgrades { get; private set; }

    public string Summary { get; private set; } = string.Empty;

    /// <summary>The members the run changed something for.</summary>
    public IReadOnlyList<MemberDailyResult> Changes { get; private set; } = [];

    public void Add(MemberDailyResult result)
    {
        if (CompletedAt is not null)
        {
            throw new InvalidOperationException("The run has already completed.");
        }

        MembersChecked++;
        if (!result.HasChanges)
        {
            return;
        }

        Changes = [.. Changes, result];
        LotsExpired += result.LotsExpired;
        PointsExpired += result.PointsExpired;
        MembersWithExpiry += result.LotsExpired > 0 ? 1 : 0;
        NoticesGiven += result.Notices.Count;
        PointsNoticed += result.Notices.Sum(n => n.Points);
        Upgrades += result.IsUpgrade == true ? 1 : 0;
        Downgrades += result.IsUpgrade == false ? 1 : 0;
    }

    public void Complete(DateTimeOffset now)
    {
        CompletedAt = now;
        Summary = $"{RunDate:yyyy-MM-dd}: {MembersChecked} {Plural(MembersChecked, "member")} checked; "
            + $"{Money.Points(PointsExpired)} expired from {LotsExpired} {Plural(LotsExpired, "lot")} of {MembersWithExpiry} {Plural(MembersWithExpiry, "member")}; "
            + $"{NoticesGiven} expiry {Plural(NoticesGiven, "notice")} for {Money.Points(PointsNoticed)}; "
            + $"{Upgrades} tier {Plural(Upgrades, "upgrade")} and {Downgrades} {Plural(Downgrades, "downgrade")}.";
    }

    private static string Plural(int count, string word) => count == 1 ? word : word + "s";
}

using PointsHub.Application.Abstractions;
using PointsHub.Application.Common;
using PointsHub.Application.Points;
using PointsHub.Domain.Jobs;
using PointsHub.Domain.Members;
using PointsHub.Domain.Points;
using Microsoft.EntityFrameworkCore;

namespace PointsHub.Application.Jobs;

public sealed record DailyRunDto(
    int Id,
    DateOnly RunDate,
    string RunBy,
    DateTimeOffset StartedAt,
    DateTimeOffset? CompletedAt,
    int MembersChecked,
    int LotsExpired,
    int PointsExpired,
    int MembersWithExpiry,
    int NoticesGiven,
    int PointsNoticed,
    int Upgrades,
    int Downgrades,
    string Summary,
    IReadOnlyList<MemberDailyResult> Changes);

public sealed record DailyRunQuery(DateOnly? From = null, DateOnly? To = null, bool? HasChanges = null, int? Page = null, int? PageSize = null) : IPagedQuery;

/// <summary>
/// The daily job: expires points whose time is up, gives notice of points about to expire and moves members to
/// the tier their last 12 months of points reach. It runs under the write lock, so it cannot expire points that a
/// redemption at the same moment is spending.
/// </summary>
public sealed class DailyJobService(IAppDbContext db, TimeProvider timeProvider, ICurrentUser currentUser)
{
    public static ValidationResult Validate(DailyRunQuery query) => new ValidationBuilder()
        .Date(query.From, "from")
        .Date(query.To, "to")
        .DateRange(query.From, query.To, "to", "from")
        .Paging(query)
        .Build();

    public async Task<PagedResult<DailyRunDto>> ListAsync(DailyRunQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var runs = db.DailyRuns.AsNoTracking();
        if (query.From is { } from)
        {
            runs = runs.Where(r => r.RunDate >= from);
        }

        if (query.To is { } to)
        {
            runs = runs.Where(r => r.RunDate <= to);
        }

        if (query.HasChanges is { } hasChanges)
        {
            runs = runs.Where(r => (r.LotsExpired + r.NoticesGiven + r.Upgrades + r.Downgrades > 0) == hasChanges);
        }

        return await runs.OrderByDescending(r => r.Id).ToPagedResultAsync(query, ToDto, cancellationToken);
    }

    public async Task<DailyRunDto> GetAsync(int id, CancellationToken cancellationToken) =>
        ToDto(await db.DailyRuns.AsNoTracking().FindRequiredAsync(id, DailyRun.EntityName, cancellationToken));

    /// <summary>Runs the job unless it has already run today; used by the schedule, so restarts do not repeat it.</summary>
    public async Task<DailyRunDto?> RunIfDueAsync(CancellationToken cancellationToken)
    {
        var today = timeProvider.Today();
        return await db.DailyRuns.AnyAsync(r => r.RunDate == today, cancellationToken) ? null : await RunAsync(cancellationToken);
    }

    public async Task<DailyRunDto> RunAsync(CancellationToken cancellationToken)
    {
        var run = await ConcurrencyRetry.RunAsync(db, () => db.RunExclusiveAsync(
            async () =>
            {
                var (today, now) = (timeProvider.Today(), timeProvider.GetUtcNow());
                var settings = await db.SettingsAsync(cancellationToken);
                var tiers = await db.TiersAsync(cancellationToken);
                var members = await db.Members.Where(m => m.Status != MemberStatus.Closed).OrderBy(m => m.Number).ToListAsync(cancellationToken);
                var noticeUntil = today.AddDays(settings.ExpiryNoticeDays);
                var due = await db.PointsLots
                    .Where(l => l.Remaining > 0 && (l.ExpiresOn <= today || (l.NoticeSentOn == null && l.ExpiresOn <= noticeUntil)))
                    .Select(l => l.MemberId)
                    .Distinct()
                    .ToListAsync(cancellationToken);
                var lots = (await db.PointsLots.Where(l => l.Remaining > 0 && due.Contains(l.MemberId)).ToListAsync(cancellationToken))
                    .ToLookup(l => l.MemberId);
                var earned = await db.EarnedLast12MonthsAsync(null, today, cancellationToken);

                var run = new DailyRun(today, currentUser.Name, now);
                foreach (var member in members)
                {
                    var account = due.Contains(member.Id) ? new PointsAccount(member, lots[member.Id]) : null;
                    run.Add(DailyMaintenance.Apply(member, account, earned.GetValueOrDefault(member.Id), tiers, settings, today, now));
                    if (account is not null)
                    {
                        db.LedgerEntries.AddRange(account.Entries);
                    }
                }

                run.Complete(timeProvider.GetUtcNow());
                db.DailyRuns.Add(run);
                await db.SaveChangesAsync(cancellationToken);
                return run;
            },
            cancellationToken));
        return ToDto(run);
    }

    private static DailyRunDto ToDto(DailyRun run) => new(
        run.Id,
        run.RunDate,
        run.RunBy,
        run.StartedAt,
        run.CompletedAt,
        run.MembersChecked,
        run.LotsExpired,
        run.PointsExpired,
        run.MembersWithExpiry,
        run.NoticesGiven,
        run.PointsNoticed,
        run.Upgrades,
        run.Downgrades,
        run.Summary,
        run.Changes);
}

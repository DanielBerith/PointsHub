using PointsHub.Domain.Auditing;
using PointsHub.Domain.Catalogue;
using PointsHub.Domain.Earning;
using PointsHub.Domain.Jobs;
using PointsHub.Domain.Members;
using PointsHub.Domain.Points;
using PointsHub.Domain.Purchases;
using PointsHub.Domain.Redemptions;
using PointsHub.Domain.Settings;
using PointsHub.Domain.Tiers;
using Microsoft.EntityFrameworkCore;

namespace PointsHub.Application.Abstractions;

public interface IAppDbContext
{
    DbSet<ProgramSettings> Settings { get; }

    DbSet<Category> Categories { get; }

    DbSet<TierLevel> Tiers { get; }

    DbSet<EarningRule> EarningRules { get; }

    DbSet<Member> Members { get; }

    DbSet<PointsLot> PointsLots { get; }

    DbSet<LedgerEntry> LedgerEntries { get; }

    DbSet<Purchase> Purchases { get; }

    DbSet<Redemption> Redemptions { get; }

    DbSet<DailyRun> DailyRuns { get; }

    DbSet<AuditEntry> AuditEntries { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs reads and writes that must not interleave with another request's, such as two redemptions spending the
    /// same points. The work holds the database write lock from its first read to its commit; domain events are
    /// dispatched after the commit.
    /// </summary>
    Task<T> RunExclusiveAsync<T>(Func<Task<T>> work, CancellationToken cancellationToken);

    /// <summary>Forgets every tracked change, so a retried operation starts from what is in the database.</summary>
    void DiscardChanges();
}

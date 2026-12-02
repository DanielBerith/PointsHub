using PointsHub.Application.Abstractions;
using PointsHub.Application.Catalogue;
using PointsHub.Application.Earning;
using PointsHub.Application.Jobs;
using PointsHub.Application.Members;
using PointsHub.Application.Purchases;
using PointsHub.Application.Redemptions;
using PointsHub.Application.Tiers;
using PointsHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace PointsHub.Infrastructure.Seeding;

/// <summary>
/// Loads sample data into an empty database by replaying about 14 months of activity through the application
/// services, with a clock that moves forward through the dates. The daily job runs at the start of each month and
/// once more today, so points expire, notices go out and tiers move exactly as they would have. It covers:
/// <list type="bullet">
/// <item>rules for all categories and for one category, a category that earns nothing, a rule retired and replaced
/// whose old rate still applies to a purchase claimed late, and a draft rule for next month;</item>
/// <item>members in every tier: one who reached Platinum, one at Gold who redeems across several lots, one who
/// dropped from Silver as their points aged out, one with points about to expire;</item>
/// <item>a full return after the points were spent, leaving points owed that later purchases settle, a partial
/// return, and a return on a purchase whose points had already expired;</item>
/// <item>a suspended member, a closed member whose points were forfeited and a new member without purchases.</item>
/// </list>
/// </summary>
public sealed class DataSeeder(
    DbContextOptions<AppDbContext> options,
    IDomainEventDispatcher dispatcher,
    TimeProvider timeProvider)
{
    private const string Staff = "user1";
    private const string Cashier = "user2";

    private readonly List<(DateTimeOffset At, string Actor, Func<Task> Work)> _steps = [];
    private readonly Dictionary<string, int> _categories = [];
    private readonly Dictionary<string, int> _rules = [];
    private readonly Dictionary<string, int> _members = [];
    private readonly Dictionary<string, int> _purchases = [];
    private readonly SeedActor _actor = new();
    private SeedClock _clock = null!;
    private AppDbContext _db = null!;
    private DateOnly _today;
    private int _sequence = 10_000;

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        _today = DateOnly.FromDateTime(now.UtcDateTime);
        var start = Month(-14);
        _clock = new SeedClock(At(start, 8));
        await using var db = new AppDbContext(options, _clock, _actor, dispatcher);
        _db = db;
        if (await db.Members.AnyAsync(cancellationToken) || await db.Categories.AnyAsync(cancellationToken))
        {
            return;
        }

        Plan(start, cancellationToken);
        for (var month = start.AddMonths(1); month <= _today; month = month.AddMonths(1))
        {
            if (At(month, 2) < now)
            {
                _steps.Add((At(month, 2), "system", () => RunJobAsync(cancellationToken)));
            }
        }

        _steps.Add((now, "system", () => RunJobAsync(cancellationToken)));
        foreach (var (at, actor, work) in _steps.OrderBy(s => s.At).ToList())
        {
            _clock.Set(at);
            _actor.Name = actor;
            await work();
        }
    }

    private static DateTimeOffset At(DateOnly date, int hour) => new(date.ToDateTime(new TimeOnly(hour, 0)), TimeSpan.Zero);

    private void Plan(DateOnly start, CancellationToken ct)
    {
        Step(start, 8, Staff, () => SetUpProgrammeAsync(start, ct));

        // Member 001 shops regularly, reaches Gold, redeems oldest points first and lets part of a lot expire.
        Buy("M-0001", A(-13, 4), ("GROCERY", 180m), ("FASHION", 90m));
        Buy("M-0001", A(-11, 12), ("GROCERY", 210m));
        Buy("M-0001", A(-9, 8), ("HOME", 400m));
        Redeem("M-0001", A(-7, 3), 300, "Reward: Sample Gift 1");
        Buy("M-0001", A(-5, 15), ("GROCERY", 320m), ("ELECTRONICS", 500m));
        Buy("M-0001", A(-3, 20), ("GROCERY", 260m));
        Buy("M-0001", A(-1, 9), ("HOME", 350m));
        Buy("M-0001", Recent(4), ("GROCERY", 150m));
        Redeem("M-0001", Recent(2), 1_000, "Discount at checkout", "TILL-20001");

        // Member 002 reached Silver more than a year ago, then stopped: the points expired and the tier dropped.
        // A late return on the first purchase reverses points that had already expired, so they are written off.
        Buy("M-0002", A(-14, 10), "M2-FIRST", ("GROCERY", 250m), ("HOME", 300m));
        Buy("M-0002", A(-13, 5), ("FASHION", 200m));
        Return("M2-FIRST", Recent(3), "Faulty item returned under warranty", (2, 300m));

        // Member 003 has points expiring within the notice period.
        Buy("M-0003", _today.AddMonths(-12).AddDays(20), ("GROCERY", 150m));
        Buy("M-0003", A(-4, 10), ("FASHION", 120m));

        // Member 004 spent the points of a purchase and then returned it: the points are owed and settled from
        // later purchases. A partial return afterwards comes out of the purchase's own unused points.
        Buy("M-0004", A(-6, 6), ("GROCERY", 100m));
        Buy("M-0004", A(-3, 14), "M4-TV", ("ELECTRONICS", 1_800m), ("GROCERY", 120m));
        Redeem("M-0004", A(-2, 2), 1_300, "Reward: Sample Gift 2");
        Return("M4-TV", A(-2, 20), "Returned within 30 days", (1, 1_800m));
        Buy("M-0004", A(-1, 7), ("GROCERY", 200m));
        Buy("M-0004", Recent(3), "M4-LAST", ("GROCERY", 300m), ("HOME", 50m));
        Return("M4-LAST", Recent(1), "One item returned", (2, 25m));

        // Member 005 is suspended; member 006 has closed the membership and forfeited the points left.
        Buy("M-0005", A(-8, 11), ("FASHION", 300m));
        Buy("M-0005", A(-4, 2), ("GROCERY", 90.50m));
        Step(A(-1, 15), 10, Staff, () => SuspendAsync("M-0005", "Card reported lost", ct));
        Buy("M-0006", A(-10, 9), ("HOME", 220m));
        Buy("M-0006", A(-6, 18), ("GROCERY", 140m));
        Step(A(-2, 25), 10, Staff, () => CloseAsync("M-0006", "Asked to leave the programme", ct));

        // Member 007 joined this week.
        Step(Recent(5), 9, Staff, () => EnrolAsync("M-0007", "Member 007", ct));

        // Member 008 reaches Platinum. Fuel earns nothing, electronics earn at half the standard rate, and a
        // purchase claimed late still earns at the home rate that applied on its date.
        Buy("M-0008", A(-12, 3), ("ELECTRONICS", 2_400m), ("FUEL", 80m));
        Buy("M-0008", A(-10, 20), ("HOME", 900m));
        Buy("M-0008", A(-7, 8), ("GROCERY", 450m), ("FASHION", 380m));
        Redeem("M-0008", A(-5, 10), 2_000, "Reward: Sample Gift 3");
        BuyLate("M-0008", A(-2, 1).AddDays(-6), A(-2, 10), ("HOME", 600m));
        Buy("M-0008", A(-1, 12), ("HOME", 600m), ("FUEL", 95m));
        Buy("M-0008", Recent(6), ("ELECTRONICS", 3_000m));

        // The home rate changes: the new rule is drafted ahead and replaces the old one from the first of the month.
        Step(A(-3, 20), 9, Staff, () => CreateRuleAsync("HOME-2X", "Home and garden at double points", "HOME", 1m, 2m, A(-2, 1), activate: false, ct));
        Step(A(-2, 1), 9, Staff, () => ReplaceHomeRuleAsync(ct));

        // A rule drafted for next month, not yet active.
        Step(Recent(2), 9, Staff, () => CreateRuleAsync("FASHION-2X", "Clothing at double points", "FASHION", 1m, 2m, Month(1), activate: false, ct));
    }

    private async Task SetUpProgrammeAsync(DateOnly start, CancellationToken ct)
    {
        var tiers = new TierService(_db, _clock);
        await tiers.CreateAsync(new CreateTierRequest("SILVER", "Silver", 1_000), ct);
        await tiers.CreateAsync(new CreateTierRequest("GOLD", "Gold", 2_500), ct);
        await tiers.CreateAsync(new CreateTierRequest("PLATINUM", "Platinum", 5_000), ct);

        var categories = new CategoryService(_db);
        foreach (var (code, name) in new[]
        {
            ("GROCERY", "Groceries"),
            ("HOME", "Home and garden"),
            ("ELECTRONICS", "Electronics"),
            ("FASHION", "Clothing and shoes"),
            ("FUEL", "Fuel"),
        })
        {
            _categories[code] = (await categories.CreateAsync(new CreateCategoryRequest(code, name), ct)).Id;
        }

        await CreateRuleAsync("STANDARD", "Standard rate, one point per 1.00", null, 1m, 1m, start, activate: true, ct);
        await CreateRuleAsync("GROCERY-2X", "Groceries at double points", "GROCERY", 1m, 2m, start, activate: true, ct);
        await CreateRuleAsync("ELECTRONICS-HALF", "Electronics, one point per 2.00", "ELECTRONICS", 2m, 1m, start, activate: true, ct);
        await CreateRuleAsync("FUEL-NONE", "Fuel earns no points", "FUEL", 1m, 0m, start, activate: true, ct);
        await CreateRuleAsync("HOME-BASE", "Home and garden at one and a half points", "HOME", 1m, 1.5m, start, activate: true, ct);

        foreach (var number in new[] { "M-0001", "M-0002", "M-0003", "M-0004", "M-0005", "M-0006", "M-0008" })
        {
            await EnrolAsync(number, $"Member {number[^3..]}", ct);
        }
    }

    private async Task CreateRuleAsync(
        string code,
        string name,
        string? category,
        decimal spendPerPoint,
        decimal multiplier,
        DateOnly validFrom,
        bool activate,
        CancellationToken ct)
    {
        var rules = new EarningRuleService(_db, _clock);
        var categoryId = category is null ? (int?)null : _categories[category];
        var rule = await rules.CreateAsync(new CreateEarningRuleRequest(code, name, categoryId, spendPerPoint, multiplier, validFrom, null), ct);
        _rules[code] = rule.Id;
        if (activate)
        {
            await rules.ActivateAsync(rule.Id, ct);
        }
    }

    private async Task ReplaceHomeRuleAsync(CancellationToken ct)
    {
        var rules = new EarningRuleService(_db, _clock);
        await rules.RetireAsync(_rules["HOME-BASE"], ct);
        await rules.ActivateAsync(_rules["HOME-2X"], ct);
    }

    private async Task EnrolAsync(string number, string name, CancellationToken ct) =>
        _members[number] = (await new MemberService(_db, _clock).CreateAsync(new CreateMemberRequest(number, name), ct)).Id;

    private Task SuspendAsync(string number, string reason, CancellationToken ct) =>
        new MemberService(_db, _clock).SuspendAsync(_members[number], new MemberStatusRequest(reason), ct);

    private Task CloseAsync(string number, string reason, CancellationToken ct) =>
        new MemberService(_db, _clock).CloseAsync(_members[number], new MemberStatusRequest(reason), ct);

    private Task RunJobAsync(CancellationToken ct) => new DailyJobService(_db, _clock, _actor).RunIfDueAsync(ct);

    private void Buy(string member, DateOnly date, params (string Category, decimal Amount)[] lines) =>
        BuyLate(member, date, date, null, lines);

    private void Buy(string member, DateOnly date, string label, params (string Category, decimal Amount)[] lines) =>
        BuyLate(member, date, date, label, lines);

    private void BuyLate(string member, DateOnly date, DateOnly recordedOn, params (string Category, decimal Amount)[] lines) =>
        BuyLate(member, date, recordedOn, null, lines);

    private void BuyLate(string member, DateOnly date, DateOnly recordedOn, string? label, (string Category, decimal Amount)[] lines) =>
        Step(recordedOn, 10, Staff, async () =>
        {
            var request = new CreatePurchaseRequest(
                _members[member],
                $"P-{++_sequence}",
                date,
                lines.Select(l => new PurchaseLineRequest(_categories[l.Category], l.Amount)).ToList());
            var purchase = await new PurchaseService(_db, _clock, _actor).RecordAsync(request, CancellationToken.None);
            if (label is not null)
            {
                _purchases[label] = purchase.Id;
            }
        });

    private void Return(string label, DateOnly date, string reason, params (int Line, decimal Amount)[] lines) =>
        Step(date, 11, Staff, () => new PurchaseService(_db, _clock, _actor).ReturnAsync(
            _purchases[label],
            new CreateReturnRequest(date, reason, lines.Select(l => new ReturnItemRequest(l.Line, l.Amount)).ToList()),
            CancellationToken.None));

    private void Redeem(string member, DateOnly date, int points, string description, string? reference = null) =>
        Step(date, 12, Cashier, () => new RedemptionService(_db, _clock, _actor).RedeemAsync(
            new CreateRedemptionRequest(_members[member], points, description, reference),
            CancellationToken.None));

    private void Step(DateOnly date, int hour, string actor, Func<Task> work) => _steps.Add((At(date, hour), actor, work));

    /// <summary>The first day of the month <paramref name="offset"/> months from the current one.</summary>
    private DateOnly Month(int offset) => new DateOnly(_today.Year, _today.Month, 1).AddMonths(offset);

    /// <summary>A day in an earlier month.</summary>
    private DateOnly A(int monthOffset, int day) => Month(monthOffset).AddDays(day - 1);

    /// <summary>A day shortly before today.</summary>
    private DateOnly Recent(int daysAgo) => _today.AddDays(-daysAgo);

    /// <summary>A clock the seeder moves forward through the history it replays.</summary>
    private sealed class SeedClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public void Set(DateTimeOffset now) => _now = now;

        public override DateTimeOffset GetUtcNow() => _now;
    }

    /// <summary>The actor recorded for each replayed step.</summary>
    private sealed class SeedActor : ICurrentUser
    {
        public string Name { get; set; } = SystemUser.ActorName;
    }
}

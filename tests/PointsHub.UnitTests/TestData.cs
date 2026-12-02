using PointsHub.Domain.Common;
using PointsHub.Domain.Earning;
using PointsHub.Domain.Members;
using PointsHub.Domain.Points;
using PointsHub.Domain.Settings;
using PointsHub.Domain.Tiers;

namespace PointsHub.UnitTests;

/// <summary>Builders for domain objects, with the same clock as the integration tests.</summary>
internal static class TestData
{
    public static readonly DateOnly Today = new(2026, 3, 16);
    public static readonly DateTimeOffset Now = new(2026, 3, 16, 9, 0, 0, TimeSpan.Zero);

    public const int Grocery = 1;
    public const int Home = 2;
    public const int Fuel = 3;

    public static readonly IReadOnlyDictionary<int, string> CategoryCodes = new Dictionary<int, string>
    {
        [Grocery] = "GROCERY",
        [Home] = "HOME",
        [Fuel] = "FUEL",
    };

    public static T WithId<T>(T entity, int id)
        where T : Entity
    {
        typeof(Entity).GetProperty(nameof(Entity.Id))!.SetValue(entity, id);
        return entity;
    }

    public static TierLevel Tier(int id, string code, int minPoints) => WithId(new TierLevel(code, code, minPoints), id);

    /// <summary>MEMBER from 0, SILVER from 1,000 and GOLD from 2,500 points.</summary>
    public static List<TierLevel> Tiers() => [Tier(1, "MEMBER", 0), Tier(2, "SILVER", 1_000), Tier(3, "GOLD", 2_500)];

    public static Member Member(int id = 1, string number = "M-0001") =>
        WithId(new Member(number, "Member 001", Today.AddYears(-2), Tiers()[0], Now), id);

    public static ProgramSettings Settings() => ProgramSettings.Default();

    public static EarningRule Rule(
        int id,
        string code,
        int? categoryId,
        decimal spendPerPoint = 1m,
        decimal multiplier = 1m,
        DateOnly? from = null,
        DateOnly? to = null,
        bool activate = true)
    {
        var rule = WithId(new EarningRule(code, new RuleTerms("Rule", categoryId, spendPerPoint, multiplier, from ?? Today.AddYears(-1), to), Now), id);
        if (activate)
        {
            rule.Activate([], from ?? Today.AddYears(-1), Now);
        }

        return rule;
    }

    /// <summary>An account for a new member, with a lot of points for each earning date given, ids 1, 2, ...</summary>
    public static (Member Member, PointsAccount Account, List<PointsLot> Lots) AccountWith(params (DateOnly EarnedOn, int Points)[] lots)
    {
        var member = Member();
        var account = new PointsAccount(member, []);
        var created = lots.Select((l, i) => WithId(account.Earn(l.Points, 100 + i, l.EarnedOn, l.EarnedOn.AddMonths(12), $"P-{100 + i}", Now), i + 1)).ToList();
        return (member, new PointsAccount(member, created), created);
    }

    public static string CodeOf(Action action)
    {
        var exception = Assert.ThrowsAny<DomainException>(action);
        return exception.Code;
    }
}

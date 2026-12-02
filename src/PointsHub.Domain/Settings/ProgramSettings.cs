using PointsHub.Domain.Common;

namespace PointsHub.Domain.Settings;

/// <summary>
/// The rules of the loyalty programme that apply to every member: how long points last, when members are told
/// that points are about to expire, how points are redeemed and how late a purchase can still be recorded.
/// Changes apply from then on; points already earned keep the expiry date they were given.
/// </summary>
public sealed class ProgramSettings : AggregateRoot
{
    public const string EntityName = "Programme settings";
    public const int MaxExpiryMonths = 60;
    public const int MaxNoticeDays = 90;
    public const int MaxRedemption = 1_000_000;
    public const int MaxClaimWindowDays = 365;
    public const int ShortestMonthDays = 28;
    public const int SingletonId = 1;

    private ProgramSettings()
    {
    }

    /// <summary>Settings are a single record, created with the database.</summary>
    public ProgramSettings(int expiryMonths, int expiryNoticeDays, int minimumRedemption, int redemptionStep, int claimWindowDays)
    {
        Update(expiryMonths, expiryNoticeDays, minimumRedemption, redemptionStep, claimWindowDays);
    }

    /// <summary>Twelve months to use points, a month's notice, redemptions from 100 points in tens, 90 days to claim.</summary>
    public static ProgramSettings Default() => new(12, 30, 100, 10, 90);

    /// <summary>How many months after they are earned points expire.</summary>
    public int ExpiryMonths { get; private set; }

    /// <summary>How many days before points expire the member is given notice.</summary>
    public int ExpiryNoticeDays { get; private set; }

    public int MinimumRedemption { get; private set; }

    /// <summary>Redemptions are made in multiples of this many points.</summary>
    public int RedemptionStep { get; private set; }

    /// <summary>How many days after a purchase it can still be recorded and earn points.</summary>
    public int ClaimWindowDays { get; private set; }

    public void Update(int expiryMonths, int expiryNoticeDays, int minimumRedemption, int redemptionStep, int claimWindowDays)
    {
        ExpiryMonths = Guard.Range(expiryMonths, "Expiry months", 1, MaxExpiryMonths);
        ExpiryNoticeDays = Guard.Range(expiryNoticeDays, "Expiry notice days", 0, MaxNoticeDays);
        RedemptionStep = Guard.Range(redemptionStep, "Redemption step", 1, MaxRedemption);
        MinimumRedemption = Guard.Range(minimumRedemption, "Minimum redemption", 1, MaxRedemption);
        if (minimumRedemption % redemptionStep != 0)
        {
            throw new BusinessRuleException(
                "minimum_not_in_steps",
                $"The minimum redemption of {Money.Points(minimumRedemption)} is not a multiple of the redemption step of {Money.Points(redemptionStep)}.");
        }

        ClaimWindowDays = Guard.Range(claimWindowDays, "Claim window days", 0, MaxClaimWindowDays);
        if (ClaimWindowDays >= ExpiryMonths * ShortestMonthDays)
        {
            throw new BusinessRuleException(
                "claim_window_too_long",
                $"A claim window of {ClaimWindowDays} days could record purchases whose points had already expired; keep it under {ExpiryMonths * ShortestMonthDays} days.");
        }
    }

    /// <summary>The day points earned on <paramref name="earnedOn"/> stop being usable.</summary>
    public DateOnly ExpiryFor(DateOnly earnedOn) => earnedOn.AddMonths(ExpiryMonths);

    /// <summary>Checks a purchase date: not in the future and within the claim window.</summary>
    public void EnsureClaimable(DateOnly purchaseDate, DateOnly today)
    {
        if (purchaseDate > today)
        {
            throw new BusinessRuleException("purchase_in_future", "A purchase cannot be dated in the future.");
        }

        if (purchaseDate < today.AddDays(-ClaimWindowDays))
        {
            throw new BusinessRuleException(
                "purchase_too_old",
                $"Purchases can be recorded up to {ClaimWindowDays} days after they are made; this one was made on {purchaseDate:yyyy-MM-dd}.");
        }
    }

    /// <summary>Checks the size of a redemption: at least the minimum and in whole steps.</summary>
    public void EnsureRedeemable(int points)
    {
        if (points < MinimumRedemption)
        {
            throw new BusinessRuleException("redemption_below_minimum", $"At least {Money.Points(MinimumRedemption)} must be redeemed at a time.");
        }

        if (points % RedemptionStep != 0)
        {
            throw new BusinessRuleException("redemption_not_in_steps", $"Points are redeemed in multiples of {RedemptionStep}.");
        }
    }
}

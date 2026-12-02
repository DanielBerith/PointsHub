using System.Globalization;

namespace PointsHub.Domain.Common;

/// <summary>Amounts spent, in the one currency the programme works in, kept to cents.</summary>
public static class Money
{
    public const decimal MaxAmount = 1_000_000m;
    public const int Decimals = 2;

    public static decimal Round(decimal amount) => Math.Round(amount, Decimals, MidpointRounding.AwayFromZero);

    /// <summary>Checks an amount: more than zero, at most <see cref="MaxAmount"/>, in whole cents.</summary>
    public static decimal Amount(decimal value, string field)
    {
        if (value <= 0 || value > MaxAmount)
        {
            throw new BusinessRuleException("invalid_amount", $"{field} must be more than 0 and at most {Format(MaxAmount)}.");
        }

        if (Round(value) != value)
        {
            throw new BusinessRuleException("invalid_amount", $"{field} can have at most {Decimals} decimals.");
        }

        return value;
    }

    public static string Format(decimal amount) => amount.ToString("#,##0.00", CultureInfo.InvariantCulture);

    public static string Points(int points) => points.ToString("#,##0", CultureInfo.InvariantCulture) + (points is 1 or -1 ? " point" : " points");
}

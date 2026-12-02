using PointsHub.Domain.Earning;

namespace PointsHub.Domain.Purchases;

/// <summary>
/// One line of a purchase: a category and an amount, with a copy of the earning rate that applied. Keeping the
/// rate means a return reverses exactly what the line earned, even after the rule has changed or been retired.
/// </summary>
public sealed class PurchaseLine
{
    public const int ExplanationMaxLength = 300;

    private PurchaseLine()
    {
    }

    internal PurchaseLine(LineEarning earning, string categoryCode)
    {
        LineNumber = earning.LineNumber;
        CategoryId = earning.CategoryId;
        CategoryCode = categoryCode;
        Amount = earning.Amount;
        RuleId = earning.Rule?.Id;
        RuleCode = earning.Rule?.Code;
        SpendPerPoint = earning.Rule?.SpendPerPoint;
        Multiplier = earning.Rule?.Multiplier;
        Points = earning.Points;
        Explanation = earning.Explanation.Length > ExplanationMaxLength ? earning.Explanation[..ExplanationMaxLength] : earning.Explanation;
    }

    public int LineNumber { get; private set; }

    public int CategoryId { get; private set; }

    public string CategoryCode { get; private set; } = string.Empty;

    public decimal Amount { get; private set; }

    public decimal ReturnedAmount { get; private set; }

    public int? RuleId { get; private set; }

    public string? RuleCode { get; private set; }

    public decimal? SpendPerPoint { get; private set; }

    public decimal? Multiplier { get; private set; }

    public int Points { get; private set; }

    public int ReversedPoints { get; private set; }

    public string Explanation { get; private set; } = string.Empty;

    public decimal RemainingAmount => Amount - ReturnedAmount;

    public int NetPoints => Points - ReversedPoints;

    /// <summary>The points an amount of this line earns at the rate it was recorded with.</summary>
    public int PointsFor(decimal amount) =>
        SpendPerPoint is { } spend && Multiplier is { } multiplier ? EarningRate.Points(amount, spend, multiplier) : 0;

    internal void Return(decimal amount, int points)
    {
        ReturnedAmount += amount;
        ReversedPoints += points;
    }
}

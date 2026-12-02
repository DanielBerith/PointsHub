using PointsHub.Domain.Common;

namespace PointsHub.Application.Common;

/// <summary>Checks for amounts and points in requests.</summary>
public static class Amounts
{
    public static ValidationBuilder Amount(this ValidationBuilder builder, decimal? value, string field) => builder
        .Required(value, field)
        .Decimal(value, field, 0m, Money.MaxAmount, Money.Decimals);

    public static ValidationBuilder Points(this ValidationBuilder builder, int? value, string field, int max) => builder
        .Required(value, field)
        .Range(value, field, 1, max);
}

using PointsHub.Domain.Common;

namespace PointsHub.Domain.Purchases;

/// <summary>An amount to return on one line of a purchase.</summary>
public sealed record ReturnLineRequest(int LineNumber, decimal Amount);

/// <summary>An amount returned on one line and the points it reversed.</summary>
public sealed record ReturnedLine(int LineNumber, string CategoryCode, decimal Amount, int Points);

/// <summary>
/// Works out the points a return reverses. A line keeps the points its remaining amount would have earned at the
/// rate it was recorded with, and gives back the rest; so returning a whole purchase, in one go or in parts,
/// reverses exactly what it earned.
/// </summary>
public static class ReturnCalculator
{
    public const int MaxLines = Purchase.MaxLines;

    /// <param name="lines">The purchase's lines.</param>
    /// <param name="requested">The amounts to return, or none to return everything not yet returned.</param>
    public static IReadOnlyList<ReturnedLine> Calculate(IReadOnlyList<PurchaseLine> lines, string reference, IReadOnlyList<ReturnLineRequest>? requested)
    {
        if (requested is null || requested.Count == 0)
        {
            var everything = lines.Where(l => l.RemainingAmount > 0).Select(l => new ReturnLineRequest(l.LineNumber, l.RemainingAmount)).ToList();
            if (everything.Count == 0)
            {
                throw new BusinessRuleException("nothing_to_return", $"Everything on purchase {reference} has already been returned.");
            }

            requested = everything;
        }

        if (requested.GroupBy(r => r.LineNumber).FirstOrDefault(g => g.Count() > 1) is { } repeated)
        {
            throw new BusinessRuleException("duplicate_return_line", $"Line {repeated.Key} is listed more than once.");
        }

        return requested.OrderBy(r => r.LineNumber).Select(request =>
        {
            var line = lines.FirstOrDefault(l => l.LineNumber == request.LineNumber)
                ?? throw new BusinessRuleException("unknown_line", $"Purchase {reference} has no line {request.LineNumber}.");
            Money.Amount(request.Amount, $"The amount returned on line {line.LineNumber}");
            if (request.Amount > line.RemainingAmount)
            {
                throw new BusinessRuleException(
                    "return_exceeds_line",
                    $"Line {line.LineNumber} has {Money.Format(line.RemainingAmount)} left to return; {Money.Format(request.Amount)} cannot be returned.");
            }

            var pointsKept = line.PointsFor(line.RemainingAmount - request.Amount);
            return new ReturnedLine(line.LineNumber, line.CategoryCode, request.Amount, line.NetPoints - pointsKept);
        }).ToList();
    }
}

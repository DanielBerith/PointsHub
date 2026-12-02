using PointsHub.Domain.Common;
using PointsHub.Domain.Members;
using PointsHub.Domain.Purchases;

namespace PointsHub.Application.Purchases;

/// <summary>Explains in one sentence how a return's points were taken back.</summary>
public static class ReturnOutcome
{
    public static string Describe(Purchase purchase, PurchaseReturn purchaseReturn, Member member)
    {
        var returned = $"{Money.Format(purchaseReturn.Amount)} returned on purchase {purchase.Reference}";
        if (purchaseReturn.PointsReversed == 0)
        {
            return $"{returned}; it had earned no points on what was returned, so nothing is reversed.";
        }

        var parts = new List<string>();
        if (purchaseReturn.PointsFromPurchase > 0)
        {
            parts.Add($"{Money.Points(purchaseReturn.PointsFromPurchase)} still unused from the purchase");
        }

        if (purchaseReturn.PointsWrittenOff > 0)
        {
            parts.Add($"{Money.Points(purchaseReturn.PointsWrittenOff)} that had already expired");
        }

        if (purchaseReturn.PointsFromOtherPoints > 0)
        {
            parts.Add($"{Money.Points(purchaseReturn.PointsFromOtherPoints)} from the member's other points");
        }

        var sentence = $"{returned} reverses {Money.Points(purchaseReturn.PointsReversed)}";
        if (parts.Count > 0)
        {
            sentence += $": {string.Join(", ", parts)}";
        }

        if (purchaseReturn.PointsOwed > 0)
        {
            sentence += $"; {Money.Points(purchaseReturn.PointsOwed)} had been spent and are owed, to be settled from the next points earned";
        }
        else if (member.Status == MemberStatus.Closed)
        {
            sentence += "; the membership is closed, so points already spent are not owed";
        }

        return $"{sentence}. Balance {Money.Points(member.AvailablePoints)}, tier {member.TierCode}.";
    }
}

import { Money } from "../../domain/common/money.js";
import type { Member } from "../../domain/members/member.js";
import type { Purchase } from "../../domain/purchases/purchase.js";
import type { PurchaseReturn } from "../../domain/purchases/purchase-line.js";

export function describeReturn(purchase: Purchase, purchaseReturn: PurchaseReturn, member: Member): string {
  const r = purchaseReturn.state;
  const returned = `${Money.format(r.amount)} returned on purchase ${purchase.reference}`;
  if (r.pointsReversed === 0) {
    return `${returned}; it had earned no points on what was returned, so nothing is reversed.`;
  }
  const parts: string[] = [];
  if (r.pointsFromPurchase > 0) {
    parts.push(`${Money.points(r.pointsFromPurchase)} still unused from the purchase`);
  }
  if (r.pointsWrittenOff > 0) {
    parts.push(`${Money.points(r.pointsWrittenOff)} that had already expired`);
  }
  if (r.pointsFromOtherPoints > 0) {
    parts.push(`${Money.points(r.pointsFromOtherPoints)} from the member's other points`);
  }
  let sentence = `${returned} reverses ${Money.points(r.pointsReversed)}`;
  if (parts.length > 0) {
    sentence += `: ${parts.join(", ")}`;
  }
  if (r.pointsOwed > 0) {
    sentence += `; ${Money.points(r.pointsOwed)} had been spent and are owed, to be settled from the next points earned`;
  } else if (member.status === "Closed") {
    sentence += "; the membership is closed, so points already spent are not owed";
  }
  return `${sentence}. Balance ${Money.points(member.availablePoints)}, tier ${member.tierCode}.`;
}

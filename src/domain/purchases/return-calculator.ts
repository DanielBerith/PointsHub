import { BusinessRuleError } from "../common/errors.js";
import { Money } from "../common/money.js";
import type { PurchaseLine, ReturnedLine } from "./purchase-line.js";

export interface ReturnLineRequest {
  lineNumber: number;
  amount: number;
}

/**
 * Works out the points a return reverses. A line keeps the points its remaining amount would have earned at its
 * recorded rate and gives back the rest, so returning a whole purchase, in one go or in parts, reverses exactly what
 * it earned.
 */
export const ReturnCalculator = {
  /** <requested> null or empty returns everything not yet returned. */
  calculate(lines: readonly PurchaseLine[], reference: string, requested: readonly ReturnLineRequest[] | null): ReturnedLine[] {
    let items = requested ?? [];
    if (items.length === 0) {
      items = lines.filter((l) => l.remainingAmount > 0).map((l) => ({ lineNumber: l.lineNumber, amount: l.remainingAmount }));
      if (items.length === 0) {
        throw new BusinessRuleError("nothing_to_return", `Everything on purchase ${reference} has already been returned.`);
      }
    }
    const seen = new Set<number>();
    for (const item of items) {
      if (seen.has(item.lineNumber)) {
        throw new BusinessRuleError("duplicate_return_line", `Line ${item.lineNumber} is listed more than once.`);
      }
      seen.add(item.lineNumber);
    }
    return [...items]
      .sort((a, b) => a.lineNumber - b.lineNumber)
      .map((item) => {
        const line = lines.find((l) => l.lineNumber === item.lineNumber);
        if (!line) {
          throw new BusinessRuleError("unknown_line", `Purchase ${reference} has no line ${item.lineNumber}.`);
        }
        Money.amount(item.amount, `The amount returned on line ${line.lineNumber}`);
        if (item.amount > line.remainingAmount) {
          throw new BusinessRuleError(
            "return_exceeds_line",
            `Line ${line.lineNumber} has ${Money.format(line.remainingAmount)} left to return; ${Money.format(item.amount)} cannot be returned.`,
          );
        }
        const pointsKept = line.pointsFor(Money.round(line.remainingAmount - item.amount));
        return { lineNumber: line.lineNumber, categoryCode: line.state.categoryCode, amount: item.amount, points: line.netPoints - pointsKept };
      });
  },
};

import { BusinessRuleError } from "./errors.js";
import { Formats } from "./formats.js";
import { hasAtMostDecimals, round } from "./numbers.js";

/** Amounts spent, in the one currency the programme works in, kept to cents. */
export const Money = {
  MaxAmount: 1_000_000,
  Decimals: 2,

  round(amount: number): number {
    return round(amount, Money.Decimals);
  },

  amount(value: number, field: string): number {
    if (!Number.isFinite(value) || value <= 0 || value > Money.MaxAmount) {
      throw new BusinessRuleError("invalid_amount", `${field} must be more than 0 and at most ${Money.format(Money.MaxAmount)}.`);
    }
    if (!hasAtMostDecimals(value, Money.Decimals)) {
      throw new BusinessRuleError("invalid_amount", `${field} can have at most ${Money.Decimals} decimals.`);
    }
    return value;
  },

  format(amount: number): string {
    return Formats.amount(amount);
  },

  /** 1 point, 1,250 points */
  points(points: number): string {
    return `${Formats.whole(points)} ${points === 1 || points === -1 ? "point" : "points"}`;
  },
};

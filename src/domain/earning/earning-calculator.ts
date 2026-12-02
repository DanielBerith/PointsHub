import type { DateOnly } from "../common/dates.js";
import { Money } from "../common/money.js";
import type { EarningRule } from "./earning-rule.js";

export interface SpendLine {
  categoryId: number;
  amount: number;
}

export interface LineEarning {
  lineNumber: number;
  categoryId: number;
  amount: number;
  rule: EarningRule | null;
  points: number;
  explanation: string;
}

/**
 * Works out a purchase's points line by line. A rule for the line's category wins over a rule for every category;
 * among rules of the same kind, the one that started most recently wins, so a time-limited rule overrides the
 * standing one while it runs.
 */
export const EarningCalculator = {
  ruleFor(categoryId: number, date: DateOnly, rules: readonly EarningRule[]): EarningRule | null {
    const applying = rules.filter((r) => r.appliesOn(date) && (r.categoryId === categoryId || r.isGeneral));
    applying.sort(
      (a, b) => Number(a.isGeneral) - Number(b.isGeneral) || (a.validFrom < b.validFrom ? 1 : a.validFrom > b.validFrom ? -1 : 0) || b.id - a.id,
    );
    return applying[0] ?? null;
  },

  calculate(lines: readonly SpendLine[], date: DateOnly, rules: readonly EarningRule[], categoryCodes: ReadonlyMap<number, string>): LineEarning[] {
    return lines.map((line, index) => {
      const category = categoryCodes.get(line.categoryId) ?? String(line.categoryId);
      const spent = `${category} ${Money.format(line.amount)}`;
      const base = { lineNumber: index + 1, categoryId: line.categoryId, amount: line.amount };
      const rule = EarningCalculator.ruleFor(line.categoryId, date, rules);
      if (!rule) {
        return { ...base, rule: null, points: 0, explanation: `${spent}: no earning rule applies on ${date}, so 0 points.` };
      }
      const points = rule.pointsFor(line.amount);
      const scope = rule.isGeneral ? `rule ${rule.code} for all categories` : `rule ${rule.code}`;
      return { ...base, rule, points, explanation: `${spent}: ${scope}, ${rule.describe()} = ${Money.points(points)}.` };
    });
  },
};

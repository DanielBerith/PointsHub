import { describe, expect, it } from "vitest";
import { addDays, addMonths, addYears } from "../../../src/domain/common/dates.js";
import { InvalidStatusTransitionError } from "../../../src/domain/common/errors.js";
import { EarningCalculator } from "../../../src/domain/earning/earning-calculator.js";
import { EarningRate, EarningRule, type RuleTerms } from "../../../src/domain/earning/earning-rule.js";
import { CategoryCodes, codeOf, Fuel, Grocery, Home, Now, rule, Today, withId } from "../support/test-data.js";

function terms(options: Partial<RuleTerms> = {}): RuleTerms {
  return { name: "Groceries", categoryId: Grocery, spendPerPoint: 1, multiplier: 1, validFrom: Today, validTo: null, ...options };
}

describe("the earning rate", () => {
  it.each([
    [100, 1, 1, 100],
    [99.99, 1, 1, 99],
    [100, 3, 3, 100],
    [10, 3, 1, 3],
    [333.33, 1, 2, 666],
    [99.99, 2, 1, 49],
    [100, 1, 1.5, 150],
    [0.99, 1, 1, 0],
    [500, 1, 0, 0],
    [0, 1, 2, 0],
    [0.29, 0.01, 1, 29],
    [1_000_000, 0.01, 10, 1_000_000_000],
  ])("gives whole points rounded down: %d at 1 per %d x %d is %d", (amount, spend, multiplier, points) => {
    expect(EarningRate.points(amount, spend, multiplier)).toBe(points);
  });
});

describe("an earning rule", () => {
  it("starts as a draft that describes its rate", () => {
    const created = EarningRule.create(" grocery-2x ", terms({ multiplier: 2 }), Now);
    expect([created.code, created.status]).toEqual(["GROCERY-2X", "Draft"]);
    expect(created.describe()).toBe("1 point per 1.00 x 2");
    expect(EarningRule.create("R", terms({ spendPerPoint: 2.5, multiplier: 1.5 }), Now).describe()).toBe("1 point per 2.50 x 1.5");
    expect(EarningRule.create("R", terms({ multiplier: 0 }), Now).describe()).toBe("earns no points");
    expect(created.allowedTransitions).toEqual(["Active"]);
  });

  it.each([0, 0.001, 1000.01])("needs a positive spend per point in cents, not %d", (spend) => {
    expect(codeOf(() => EarningRule.create("R", terms({ spendPerPoint: spend }), Now))).toBe("invalid_spend_per_point");
  });

  it.each([-1, 10.01, 1.555])("needs a multiplier from 0 to 10 with two decimals, not %d", (multiplier) => {
    expect(codeOf(() => EarningRule.create("R", terms({ multiplier }), Now))).toBe("invalid_multiplier");
  });

  it("cannot end before it starts", () => {
    expect(codeOf(() => EarningRule.create("R", terms({ validTo: addDays(Today, -1) }), Now))).toBe("invalid_validity");
  });

  it("can only change as a draft", () => {
    const created = EarningRule.create("R", terms(), Now);
    created.update(terms({ multiplier: 3 }));
    expect(created.multiplier).toBe(3);
    created.activate([], Today, Now);
    expect(codeOf(() => created.update(terms({ multiplier: 4 })))).toBe("rule_not_draft");
    expect(created.multiplier).toBe(3);
  });

  it("cannot be activated once its end has passed", () => {
    const created = EarningRule.create("R", terms({ validFrom: addMonths(Today, -2), validTo: addDays(Today, -1) }), Now);
    expect(codeOf(() => created.activate([], Today, Now))).toBe("rule_expired");
  });

  it("cannot go live beside an active rule for the same category from the same day", () => {
    const existing = rule(1, "OLD", Grocery, { from: Today });
    const clash = withId(EarningRule.create("NEW", terms(), Now), 2);
    const later = withId(EarningRule.create("LATER", terms({ validFrom: addDays(Today, 1) }), Now), 3);
    const general = withId(EarningRule.create("ALL", terms({ categoryId: null }), Now), 4);
    expect(codeOf(() => clash.activate([existing], Today, Now))).toBe("rule_conflict");
    later.activate([existing], Today, Now);
    general.activate([existing], Today, Now);
    expect([later.status, general.status]).toEqual(["Active", "Active"]);
  });

  it("moves from draft to active to retired", () => {
    const created = EarningRule.create("R", terms(), Now);
    expect(() => created.retire(Today)).toThrow(InvalidStatusTransitionError);
    created.activate([], Today, Now);
    expect(created.state.activatedAt).toEqual(Now);
    created.retire(addDays(Today, 5));
    expect([created.status, created.state.retiredOn]).toEqual(["Retired", addDays(Today, 5)]);
    expect(() => created.activate([], Today, Now)).toThrow("Earning rule cannot move from Retired to Active.");
    expect(created.allowedTransitions).toEqual([]);
  });

  it("applies within its dates while active", () => {
    const created = EarningRule.create("R", terms({ validTo: addDays(Today, 9) }), Now);
    expect(created.appliesOn(Today)).toBe(false);
    created.activate([], Today, Now);
    expect([addDays(Today, -1), Today, addDays(Today, 9), addDays(Today, 10)].map((d) => created.appliesOn(d))).toEqual([false, true, true, false]);
  });

  it("still applies after retiring to purchases made before", () => {
    const retired = rule(1, "R", Grocery, { from: addMonths(Today, -6) });
    retired.retire(Today);
    expect(retired.appliesOn(addDays(Today, -1))).toBe(true);
    expect(retired.appliesOn(Today)).toBe(false);
  });
});

describe("the earning calculator", () => {
  const standard = rule(1, "STANDARD", null);
  const grocery = rule(2, "GROCERY-2X", Grocery, { multiplier: 2 });

  it("prefers a rule for the category over one for all categories", () => {
    expect(EarningCalculator.ruleFor(Grocery, Today, [standard, grocery])?.code).toBe("GROCERY-2X");
    expect(EarningCalculator.ruleFor(Home, Today, [standard, grocery])?.code).toBe("STANDARD");
  });

  it("prefers the rule that started most recently, then the newest", () => {
    const promotion = rule(3, "GROCERY-3X", Grocery, { multiplier: 3, from: addDays(Today, -10), to: addDays(Today, 10) });
    const twin = rule(4, "GROCERY-TWIN", Grocery, { multiplier: 3, from: addDays(Today, -10) });
    expect(EarningCalculator.ruleFor(Grocery, Today, [standard, grocery, promotion])?.code).toBe("GROCERY-3X");
    expect(EarningCalculator.ruleFor(Grocery, addDays(Today, 11), [standard, grocery, promotion])?.code).toBe("GROCERY-2X");
    expect(EarningCalculator.ruleFor(Grocery, Today, [promotion, twin])?.code).toBe("GROCERY-TWIN");
  });

  it("finds no rule before any starts, and drafts never apply", () => {
    const draft = rule(5, "DRAFT", Fuel, { activate: false });
    expect(EarningCalculator.ruleFor(Grocery, addYears(Today, -2), [standard, grocery])).toBeNull();
    expect(EarningCalculator.ruleFor(Fuel, Today, [draft])).toBeNull();
  });

  it("explains each line", () => {
    const lines = EarningCalculator.calculate(
      [
        { categoryId: Grocery, amount: 120.5 },
        { categoryId: Home, amount: 80 },
        { categoryId: 99, amount: 5 },
      ],
      Today,
      [standard, grocery],
      CategoryCodes,
    );
    expect(lines.map((l) => [l.lineNumber, l.points, l.rule?.code ?? null])).toEqual([
      [1, 241, "GROCERY-2X"],
      [2, 80, "STANDARD"],
      [3, 5, "STANDARD"],
    ]);
    expect(lines[0]!.explanation).toBe("GROCERY 120.50: rule GROCERY-2X, 1 point per 1.00 x 2 = 241 points.");
    expect(lines[1]!.explanation).toBe("HOME 80.00: rule STANDARD for all categories, 1 point per 1.00 x 1 = 80 points.");
    expect(lines[2]!.explanation).toBe("99 5.00: rule STANDARD for all categories, 1 point per 1.00 x 1 = 5 points.");
  });

  it("explains a line no rule applies to", () => {
    const [line] = EarningCalculator.calculate([{ categoryId: Home, amount: 10 }], Today, [grocery], CategoryCodes);
    expect(line).toMatchObject({ points: 0, rule: null, explanation: "HOME 10.00: no earning rule applies on 2026-03-16, so 0 points." });
  });
});

import { describe, expect, it } from "vitest";
import { addDays, addMonths } from "../../../src/domain/common/dates.js";
import { InvalidStatusTransitionError, NotFoundError } from "../../../src/domain/common/errors.js";
import { EarningCalculator } from "../../../src/domain/earning/earning-calculator.js";
import type { Member } from "../../../src/domain/members/member.js";
import type { PointsEarned } from "../../../src/domain/points/points-events.js";
import { Purchase } from "../../../src/domain/purchases/purchase.js";
import { ReturnCalculator } from "../../../src/domain/purchases/return-calculator.js";
import { CategoryCodes, codeOf, Fuel, Grocery, Home, member, Now, rule, Today, withId } from "../support/test-data.js";

const rules = [rule(1, "STANDARD", null), rule(2, "GROCERY-2X", Grocery, { multiplier: 2 }), rule(3, "FUEL-NONE", Fuel, { multiplier: 0 })];

type Lines = [category: number, amount: number][];

function buy(owner: Member | null, ...lines: Lines): Purchase {
  const earnings = EarningCalculator.calculate(
    lines.map(([categoryId, amount]) => ({ categoryId, amount })),
    Today,
    rules,
    CategoryCodes,
  );
  const purchase = Purchase.record(
    owner ?? member(),
    { reference: "p-1", purchaseDate: Today, earnings, categoryCodes: CategoryCodes, expiresOn: addMonths(Today, 12), recordedBy: "user1" },
    Now,
  );
  return withId(purchase, 10);
}

function returnLines(purchase: Purchase, ...lines: [line: number, amount: number][]) {
  const requested = lines.length === 0 ? null : lines.map(([lineNumber, amount]) => ({ lineNumber, amount }));
  return purchase.recordReturn(requested, Today, "Changed mind", Today, "user1", Now);
}

describe("a purchase", () => {
  it("keeps each line's points and the rate that earned them", () => {
    const purchase = buy(null, [Grocery, 120.5], [Home, 80], [Fuel, 60]);
    expect([purchase.reference, purchase.status, purchase.state.totalAmount, purchase.pointsEarned]).toEqual(["P-1", "Recorded", 260.5, 321]);
    expect(purchase.lines.map((l) => l.state.ruleCode)).toEqual(["GROCERY-2X", "STANDARD", "FUEL-NONE"]);
    expect(purchase.lines.map((l) => l.state.multiplier)).toEqual([2, 1, 0]);
    expect(purchase.lines.map((l) => l.points)).toEqual([241, 80, 0]);
    expect(purchase.expiresOn).toBe(addMonths(Today, 12));
    expect(purchase.allowedTransitions).toEqual(["PartlyReturned", "Returned"]);
  });

  it("raises PointsEarned with the saved id", () => {
    const events = buy(null, [Grocery, 100]).dequeueEvents();
    expect(events).toHaveLength(1);
    const earned = events[0] as PointsEarned;
    expect(earned).toEqual({
      type: "PointsEarned",
      occurredAt: Now,
      purchaseId: 10,
      memberId: 1,
      memberNumber: "M-0001",
      reference: "P-1",
      points: 200,
      expiresOn: addMonths(Today, 12),
    });
  });

  it("raises no event when it earns nothing", () => {
    expect(buy(null, [Fuel, 50]).hasEvents).toBe(false);
  });

  it("can only be recorded for an active member", () => {
    const owner = member();
    owner.suspend(null, Today);
    expect(codeOf(() => buy(owner, [Grocery, 10]))).toBe("member_suspended");
  });

  it("has from one to fifty lines with valid amounts", () => {
    expect(codeOf(() => buy(null))).toBe("invalid_lines");
    expect(codeOf(() => buy(null, ...Array.from({ length: 51 }, (): [number, number] => [Grocery, 1])))).toBe("invalid_lines");
    expect(codeOf(() => buy(null, [Grocery, 0.005]))).toBe("invalid_amount");
    expect(codeOf(() => buy(null, [Grocery, 1_000_000.01]))).toBe("invalid_amount");
  });

  it("refuses a line in an unknown category", () => {
    const earnings = EarningCalculator.calculate([{ categoryId: 99, amount: 10 }], Today, rules, CategoryCodes);
    const record = () =>
      Purchase.record(member(), { reference: "P-1", purchaseDate: Today, earnings, categoryCodes: CategoryCodes, expiresOn: Today, recordedBy: "user1" }, Now);
    expect(record).toThrow(NotFoundError);
  });
});

describe("returns", () => {
  it("without lines return everything left", () => {
    const purchase = buy(null, [Grocery, 100], [Home, 50]);
    const purchaseReturn = returnLines(purchase);
    expect([purchaseReturn.amount, purchaseReturn.pointsReversed]).toEqual([150, 250]);
    expect([purchase.status, purchase.state.returnedAmount, purchase.state.pointsReversed, purchase.netPoints]).toEqual(["Returned", 150, 250, 0]);
    expect(purchase.allowedTransitions).toEqual([]);
    expect(codeOf(() => ReturnCalculator.calculate(purchase.lines, purchase.reference, null))).toBe("nothing_to_return");
  });

  it("reverse what the rest of the line would not have earned", () => {
    const purchase = buy(null, [Grocery, 333.33]);
    const first = returnLines(purchase, [1, 33.33]);
    expect(first.pointsReversed).toBe(66);
    expect([purchase.status, purchase.lines[0]!.remainingAmount, purchase.lines[0]!.netPoints]).toEqual(["PartlyReturned", 300, 600]);
    expect(first.state.lines).toEqual([{ lineNumber: 1, categoryCode: "GROCERY", amount: 33.33, points: 66 }]);
  });

  it("of a line in parts reverse exactly what it earned", () => {
    const purchase = buy(null, [Grocery, 100.01]);
    const reversed = [returnLines(purchase, [1, 0.33]), returnLines(purchase, [1, 0.33]), returnLines(purchase)].map((r) => r.pointsReversed);
    expect(purchase.pointsEarned).toBe(200);
    expect(reversed).toEqual([1, 1, 198]);
    expect(purchase.status).toBe("Returned");
    expect(purchase.returns).toHaveLength(3);
    expect(purchase.lines[0]!.returnedAmount).toBe(100.01);
  });

  it("of a line that earned nothing reverse nothing", () => {
    const purchase = buy(null, [Fuel, 40], [Grocery, 10]);
    expect(returnLines(purchase, [1, 40]).pointsReversed).toBe(0);
    expect(purchase.status).toBe("PartlyReturned");
  });

  it.each([
    [1, 120, "return_exceeds_line"],
    [3, 1, "unknown_line"],
    [1, 0.001, "invalid_amount"],
  ])("must fit the lines: line %d, %d gives %s", (line, amount, code) => {
    const purchase = buy(null, [Grocery, 100], [Home, 50]);
    expect(codeOf(() => returnLines(purchase, [line, amount]))).toBe(code);
    expect(purchase.status).toBe("Recorded");
  });

  it("list a line only once", () => {
    const purchase = buy(null, [Grocery, 100]);
    expect(codeOf(() => returnLines(purchase, [1, 10], [1, 10]))).toBe("duplicate_return_line");
  });

  it("are dated between the purchase and today", () => {
    const purchase = buy(null, [Grocery, 100]);
    expect(codeOf(() => purchase.recordReturn(null, addDays(Today, -1), null, Today, "user1", Now))).toBe("return_before_purchase");
    expect(codeOf(() => purchase.recordReturn(null, addDays(Today, 1), null, Today, "user1", Now))).toBe("return_in_future");
  });

  it("cannot be made on a fully returned purchase", () => {
    const purchase = buy(null, [Grocery, 100]);
    returnLines(purchase);
    expect(() => returnLines(purchase)).toThrow(InvalidStatusTransitionError);
    expect(() => returnLines(purchase)).toThrow("Purchase cannot move from Returned to Returned.");
  });

  it("are settled with the reversal of their own points", () => {
    const purchaseReturn = returnLines(buy(null, [Grocery, 100]), [1, 50]);
    expect(() => purchaseReturn.settle({ reversed: 10, fromPurchase: 10, writtenOff: 0, fromOtherPoints: 0, owed: 0 })).toThrow(
      "The return reverses 100 points, not 10.",
    );
    purchaseReturn.settle({ reversed: 100, fromPurchase: 20, writtenOff: 30, fromOtherPoints: 40, owed: 10 });
    const s = purchaseReturn.state;
    expect([s.pointsFromPurchase, s.pointsWrittenOff, s.pointsFromOtherPoints, s.pointsOwed]).toEqual([20, 30, 40, 10]);
  });

  it("keep the reason trimmed and blank as none", () => {
    const purchase = buy(null, [Grocery, 100]);
    expect(purchase.recordReturn([{ lineNumber: 1, amount: 10 }], Today, "  Damaged  ", Today, "user1", Now).state.reason).toBe("Damaged");
    expect(purchase.recordReturn([{ lineNumber: 1, amount: 10 }], Today, "   ", Today, "user1", Now).state.reason).toBeNull();
  });
});

import { expect } from "vitest";
import { addMonths, addYears, type DateOnly } from "../../../src/domain/common/dates.js";
import type { Entity } from "../../../src/domain/common/entity.js";
import { BusinessRuleError, DomainError } from "../../../src/domain/common/errors.js";
import { EarningRule } from "../../../src/domain/earning/earning-rule.js";
import { Member } from "../../../src/domain/members/member.js";
import { PointsAccount } from "../../../src/domain/points/points-account.js";
import type { PointsLot } from "../../../src/domain/points/points-lot.js";
import { ProgramSettings } from "../../../src/domain/settings/program-settings.js";
import { TierLevel } from "../../../src/domain/tiers/tier-level.js";

/** The same day and time as the integration tests. */
export const Today: DateOnly = "2026-03-16";
export const Now = new Date("2026-03-16T09:00:00Z");

export const Grocery = 1;
export const Home = 2;
export const Fuel = 3;
export const CategoryCodes = new Map<number, string>([
  [Grocery, "GROCERY"],
  [Home, "HOME"],
  [Fuel, "FUEL"],
]);

export function withId<T extends Entity>(entity: T, id: number): T {
  entity.assignId(id);
  return entity;
}

export function tier(id: number, code: string, minPoints: number): TierLevel {
  return withId(TierLevel.create(code, code, minPoints), id);
}

/** MEMBER from 0, SILVER from 1,000 and GOLD from 2,500 points. */
export function tiers(): TierLevel[] {
  return [tier(1, "MEMBER", 0), tier(2, "SILVER", 1_000), tier(3, "GOLD", 2_500)];
}

export function member(id = 1, number = "M-0001"): Member {
  return withId(Member.create(number, "Member 001", addYears(Today, -2), tiers()[0]!, Now), id);
}

export function settings(): ProgramSettings {
  return ProgramSettings.of();
}

export interface RuleOptions {
  spendPerPoint?: number;
  multiplier?: number;
  from?: DateOnly;
  to?: DateOnly | null;
  activate?: boolean;
}

export function rule(id: number, code: string, categoryId: number | null, options: RuleOptions = {}): EarningRule {
  const from = options.from ?? addYears(Today, -1);
  const created = withId(
    EarningRule.create(
      code,
      { name: "Rule", categoryId, spendPerPoint: options.spendPerPoint ?? 1, multiplier: options.multiplier ?? 1, validFrom: from, validTo: options.to ?? null },
      Now,
    ),
    id,
  );
  if (options.activate ?? true) {
    created.activate([], from, Now);
  }
  return created;
}

/** An account for a new member with a lot of points for each earning date given, lot ids 1, 2 and so on. */
export function accountWith(...lots: [earnedOn: DateOnly, points: number][]): { member: Member; account: PointsAccount; lots: PointsLot[] } {
  const owner = member();
  const earning = new PointsAccount(owner, []);
  const created = lots.map(([earnedOn, points], i) => withId(earning.earn(points, 100 + i, earnedOn, addMonths(earnedOn, 12), `P-${100 + i}`, Now), i + 1));
  return { member: owner, account: new PointsAccount(owner, created), lots: created };
}

function caught(action: () => unknown): unknown {
  try {
    action();
  } catch (error) {
    return error;
  }
  throw new Error("Expected the action to throw.");
}

export function codeOf(action: () => unknown): string {
  const error = caught(action);
  expect(error).toBeInstanceOf(DomainError);
  return (error as DomainError).code;
}

export function ruleError(action: () => unknown): BusinessRuleError {
  const error = caught(action);
  expect(error).toBeInstanceOf(BusinessRuleError);
  return error as BusinessRuleError;
}

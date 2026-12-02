import { describe, expect, it } from "vitest";
import { CategoryService } from "../../../src/application/catalogue/category-service.js";
import { RequestValidationError, type FieldErrors } from "../../../src/application/common/errors.js";
import { EarningRuleService } from "../../../src/application/earning/earning-rule-service.js";
import { DailyJobService } from "../../../src/application/jobs/daily-job-service.js";
import { MemberService } from "../../../src/application/members/member-service.js";
import { PurchaseService } from "../../../src/application/purchases/purchase-service.js";
import { RedemptionService } from "../../../src/application/redemptions/redemption-service.js";
import type { AppUnitOfWork } from "../../../src/application/repositories.js";
import { SettingsService } from "../../../src/application/settings/settings-service.js";
import { TierService } from "../../../src/application/tiers/tier-service.js";
import { addDays } from "../../../src/domain/common/dates.js";
import { Today } from "../support/test-data.js";

/** Requests are checked before the unit of work is touched, so reaching it means the request passed. */
class Passed extends Error {}

const uow: AppUnitOfWork = {
  write: () => Promise.reject(new Passed()),
  read: () => {
    throw new Passed();
  },
};

const purchases = new PurchaseService(uow);
const redemptions = new RedemptionService(uow);
const rules = new EarningRuleService(uow);
const settings = new SettingsService(uow);
const tiers = new TierService(uow);
const categories = new CategoryService(uow);
const members = new MemberService(uow);
const dailyJob = new DailyJobService(uow);

async function errorsOf(action: () => unknown): Promise<FieldErrors> {
  try {
    await action();
  } catch (error) {
    if (error instanceof RequestValidationError) {
      return error.errors;
    }
    if (error instanceof Passed) {
      return {};
    }
    throw error;
  }
  return {};
}

async function fields(action: () => unknown): Promise<string[]> {
  return Object.keys(await errorsOf(action)).sort();
}

describe("purchase requests", () => {
  it("need a member, a reference, a date and lines", async () => {
    expect(await fields(() => purchases.record("user1", {}))).toEqual(["lines", "memberId", "purchaseDate", "reference"]);
  });

  it("need a category and an amount in cents on each line", async () => {
    const lines = [
      { categoryId: null, amount: 10 },
      { categoryId: 1, amount: 0 },
      { categoryId: 1, amount: 1.005 },
      { categoryId: -1, amount: 1_000_001 },
    ];
    const errors = await errorsOf(() => purchases.record("user1", { memberId: 1, reference: "P-1", purchaseDate: Today, lines }));
    expect(Object.keys(errors).sort()).toEqual(["lines[0].categoryId", "lines[1].amount", "lines[2].amount", "lines[3].amount", "lines[3].categoryId"]);
    expect(errors["lines[2].amount"]).toEqual(["Can have at most 2 decimals."]);
    expect(errors["lines[3].amount"]).toEqual(["Must be at most 1000000."]);
  });

  it("have a code as reference and at most fifty lines", async () => {
    const lines = Array.from({ length: 51 }, () => ({ categoryId: 1, amount: 1 }));
    const errors = await errorsOf(() => purchases.record("user1", { memberId: 1, reference: "P 1", purchaseDate: "1999-01-01", lines }));
    expect(errors).toEqual({
      lines: ["Can have at most 50 items."],
      purchaseDate: ["Must be between 2000-01-01 and 2100-12-31."],
      reference: ["Can only contain letters, digits and dashes."],
    });
  });

  it("for a quote need lines but not a date", async () => {
    expect(await errorsOf(() => purchases.quote({ lines: [{ categoryId: 1, amount: 5 }] }))).toEqual({});
    expect(await errorsOf(() => purchases.quote({ purchaseDate: Today, lines: [] }))).toEqual({ lines: ["Must have at least one line."] });
  });
});

describe("return requests", () => {
  it("need a date, and valid lines when lines are given", async () => {
    expect(await errorsOf(() => purchases.return("user1", 1, { returnDate: Today }))).toEqual({});
    const lines = [{ lineNumber: null, amount: 5 }, { lineNumber: 2 }, { lineNumber: 51, amount: 1 }];
    expect(await fields(() => purchases.return("user1", 1, { reason: "x".repeat(301), lines }))).toEqual([
      "lines[0].lineNumber",
      "lines[1].amount",
      "lines[2].lineNumber",
      "reason",
      "returnDate",
    ]);
  });

  it("list each line once", async () => {
    const lines = [
      { lineNumber: 2, amount: 1 },
      { lineNumber: 2, amount: 1 },
    ];
    expect(await errorsOf(() => purchases.return("user1", 1, { returnDate: Today, lines }))).toEqual({ lines: ["Must not repeat a line."] });
  });
});

describe("redemption requests", () => {
  it("need a member, points and a description", async () => {
    expect(await fields(() => redemptions.redeem("user1", { memberId: 0, points: 0, description: "", reference: "R".repeat(41) }))).toEqual([
      "description",
      "memberId",
      "points",
      "reference",
    ]);
    expect(await errorsOf(() => redemptions.redeem("user1", { memberId: 1, points: 100, description: "Gift" }))).toEqual({});
  });
});

describe("earning rule requests", () => {
  it("need their terms", async () => {
    const request = { code: "R 1", name: "", categoryId: 0, spendPerPoint: 0, multiplier: 10.5 };
    expect(await fields(() => rules.create("user1", request))).toEqual(["categoryId", "code", "multiplier", "name", "spendPerPoint", "validFrom"]);
  });

  it("cannot end before they start, and allow a multiplier of zero", async () => {
    const terms = { name: "Rule", categoryId: null, spendPerPoint: 1, multiplier: 0, validFrom: Today };
    expect(await errorsOf(() => rules.update("user1", 1, { ...terms, validTo: addDays(Today, -1) }))).toEqual({ validTo: ["Must be on or after validFrom."] });
    expect(await errorsOf(() => rules.update("user1", 1, { ...terms, categoryId: 2, spendPerPoint: 0.01 }))).toEqual({});
  });

  it("are listed with checked filters", async () => {
    const query = { search: "x", status: "Paused", allCategories: "yes", appliesOn: "1990-01-01", page: "0", pageSize: "101" };
    expect(await fields(() => rules.list(query))).toEqual(["allCategories", "appliesOn", "page", "pageSize", "status"]);
    expect(await errorsOf(() => rules.list({ categoryId: "3", allCategories: "true" }))).toEqual({ allCategories: ["Cannot be true together with categoryId."] });
  });
});

describe("programme requests", () => {
  it("need every setting within range", async () => {
    const all = ["claimWindowDays", "expiryMonths", "expiryNoticeDays", "minimumRedemption", "redemptionStep"];
    expect(await fields(() => settings.update("user1", {}))).toEqual(all);
    const outOfRange = { expiryMonths: 0, expiryNoticeDays: 91, minimumRedemption: 0, redemptionStep: 0, claimWindowDays: 366 };
    expect(await fields(() => settings.update("user1", outOfRange))).toEqual(all);
    const valid = { expiryMonths: 12, expiryNoticeDays: 30, minimumRedemption: 100, redemptionStep: 10, claimWindowDays: 90 };
    expect(await errorsOf(() => settings.update("user1", valid))).toEqual({});
  });

  it("need codes, names and thresholds for tiers and categories", async () => {
    expect(await fields(() => tiers.create("user1", { code: "gold!", minPoints: -1 }))).toEqual(["code", "minPoints", "name"]);
    expect(await errorsOf(() => tiers.update("user1", 1, { name: "Gold" }))).toEqual({ minPoints: ["Required."] });
    expect(await fields(() => categories.create("user1", { code: "", name: "n".repeat(101) }))).toEqual(["code", "name"]);
    expect(await errorsOf(() => categories.rename("user1", 1, { name: " " }))).toEqual({ name: ["Required."] });
  });
});

describe("member requests", () => {
  it("need a number and a name, and a short reason", async () => {
    expect(await fields(() => members.create("user1", { number: "M 1" }))).toEqual(["name", "number"]);
    expect(await errorsOf(() => members.suspend("user1", 1, { reason: "r".repeat(301) }))).toEqual({ reason: ["Must be at most 300 characters."] });
    expect(await errorsOf(() => members.close("user1", 1, {}))).toEqual({});
  });

  it("check the member, ledger and lot filters", async () => {
    expect(await fields(() => members.list({ status: "Gone", tierId: "0", minPoints: "-1" }))).toEqual(["minPoints", "status", "tierId"]);
    expect(await fields(() => members.ledger(1, { type: "Gift", from: Today }))).toEqual(["type"]);
    expect(await errorsOf(() => members.ledger(1, { from: Today, to: addDays(Today, -1) }))).toEqual({ to: ["Must be on or after from."] });
    expect(await fields(() => members.lots(1, { open: "true", expiresBy: "2101-01-01", pageSize: "0" }))).toEqual(["expiresBy", "pageSize"]);
  });
});

describe("list filters", () => {
  it("are checked for purchases, redemptions and daily runs", async () => {
    expect(await fields(() => purchases.list({ memberId: "0", categoryId: "-2", hasReturns: "perhaps" }))).toEqual(["categoryId", "hasReturns", "memberId"]);
    expect(await errorsOf(() => purchases.list({ from: Today, to: addDays(Today, -1) }))).toEqual({ to: ["Must be on or after from."] });
    expect(await fields(() => redemptions.list({ search: "s".repeat(101) }))).toEqual(["search"]);
    expect(await errorsOf(() => dailyJob.list({ from: Today, to: addDays(Today, -1) }))).toEqual({ to: ["Must be on or after from."] });
    expect(await errorsOf(() => dailyJob.list({ hasChanges: "true", page: "2" }))).toEqual({});
  });
});

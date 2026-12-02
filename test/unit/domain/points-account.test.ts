import { describe, expect, it } from "vitest";
import { addDays, addMonths, addYears } from "../../../src/domain/common/dates.js";
import { PointsAccount } from "../../../src/domain/points/points-account.js";
import type { PointsExpiring } from "../../../src/domain/points/points-events.js";
import { EarningWindow } from "../../../src/domain/points/points-lot.js";
import { accountWith, codeOf, member, Now, ruleError, Today } from "../support/test-data.js";

const January = "2026-01-10";
const February = "2026-02-10";
const March = "2026-03-01";

function summary(entry: { state: { type: string; points: number; balanceAfter: number; owedAfter: number } }) {
  const s = entry.state;
  return [s.type, s.points, s.balanceAfter, s.owedAfter];
}

describe("earning", () => {
  it("adds a lot and a ledger entry with the new balance", () => {
    const owner = member();
    const account = new PointsAccount(owner, []);
    const lot = account.earn(300, 7, Today, addMonths(Today, 12), "P-1", Now);
    expect([lot.purchaseId, lot.earnedOn, lot.expiresOn, lot.points, lot.remaining]).toEqual([7, Today, "2027-03-16", 300, 300]);
    expect(owner.availablePoints).toBe(300);
    expect(account.entries).toHaveLength(1);
    expect(account.entries[0]!.state).toMatchObject({ type: "Earned", points: 300, balanceAfter: 300, owedAfter: 0, reference: "P-1" });
    expect(account.entries[0]!.state.description).toBe("Earned on purchase P-1; usable until 2027-03-15");
    expect(account.createdLots).toEqual([lot]);
  });

  it("needs every open lot of the member", () => {
    const { member: owner, lots } = accountWith([January, 100], [February, 200]);
    expect(() => new PointsAccount(owner, [lots[0]!])).toThrow("every open lot must be loaded");
    expect(() => new PointsAccount(member(2, "M-0002"), lots)).toThrow("Every lot must belong to the member.");
  });

  it("settles points owed from the next points earned", () => {
    const { member: owner, account, lots } = accountWith([January, 300]);
    account.redeem(300, Today, null, "Redeemed", Now);
    account.reverse(300, lots[0], Today, "P-100", Now);
    const partly = account.earn(200, 5, Today, addMonths(Today, 12), "P-5", Now);
    expect([partly.remaining, owner.availablePoints, owner.owedPoints]).toEqual([0, 0, 100]);
    const settled = account.earn(250, 6, Today, addMonths(Today, 12), "P-6", Now);
    expect([settled.remaining, owner.availablePoints, owner.owedPoints]).toEqual([150, 150, 0]);
    expect(account.entries.map(summary)).toEqual([
      ["Redeemed", -300, 0, 0],
      ["Reversed", 0, 0, 300],
      ["Earned", 200, 200, 300],
      ["Settled", -200, 0, 100],
      ["Earned", 250, 250, 100],
      ["Settled", -100, 150, 0],
    ]);
  });

  it("only takes whole positive points", () => {
    const { account } = accountWith();
    expect(() => account.earn(0, 1, Today, addMonths(Today, 12), "P-1", Now)).toThrow(RangeError);
    expect(() => account.earn(1.5, 1, Today, addMonths(Today, 12), "P-1", Now)).toThrow(RangeError);
  });
});

describe("redeeming", () => {
  it("uses the oldest points first", () => {
    const { member: owner, account, lots } = accountWith([February, 200], [January, 100], [March, 300]);
    const allocations = account.redeem(250, Today, "TILL-1", "Redeemed: Gift", Now);
    expect(allocations.map((a) => [a.lotId, a.points])).toEqual([
      [2, 100],
      [1, 150],
    ]);
    expect(lots.map((l) => l.remaining)).toEqual([50, 0, 300]);
    expect(owner.availablePoints).toBe(350);
    expect(account.entries[0]!.state).toMatchObject({ type: "Redeemed", points: -250, balanceAfter: 350, reference: "TILL-1" });
  });

  it("uses lots earned on the same day in the order they were earned", () => {
    const { account } = accountWith([January, 100], [January, 100]);
    expect(account.redeem(80, Today, null, "Redeemed", Now).map((a) => a.lotId)).toEqual([1]);
  });

  it("refuses more points than are available", () => {
    const { account } = accountWith([January, 100]);
    const error = ruleError(() => account.redeem(110, Today, null, "Redeemed", Now));
    expect(error.code).toBe("insufficient_points");
    expect(error.message).toBe("Member M-0001 has 100 points available; 110 points cannot be redeemed.");
  });

  it("is refused, like earning, for a suspended member", () => {
    const { member: owner, account } = accountWith([January, 100]);
    owner.suspend(null, Today);
    expect(codeOf(() => account.redeem(100, Today, null, "Redeemed", Now))).toBe("member_suspended");
    expect(codeOf(() => account.earn(100, 9, Today, addMonths(Today, 12), "P-9", Now))).toBe("member_suspended");
  });
});

describe("reversing a return", () => {
  it("takes points back from the purchase first", () => {
    const { member: owner, account, lots } = accountWith([January, 100], [February, 300]);
    expect(account.reverse(120, lots[1], Today, "P-101", Now)).toEqual({ reversed: 120, fromPurchase: 120, writtenOff: 0, fromOtherPoints: 0, owed: 0 });
    expect([lots[0]!.remaining, lots[1]!.remaining, lots[1]!.reversedPoints]).toEqual([100, 180, 120]);
    expect(owner.availablePoints).toBe(280);
    expect(account.entries[0]!.state.description).toBe("120 points reversed for a return on purchase P-101: 120 points unused from the purchase");
  });

  it("owes spent points once the other points run out", () => {
    const { member: owner, account, lots } = accountWith([January, 100], [February, 300]);
    account.redeem(350, Today, null, "Redeemed", Now);
    expect(account.reverse(300, lots[1], Today, "P-101", Now)).toEqual({ reversed: 300, fromPurchase: 50, writtenOff: 0, fromOtherPoints: 0, owed: 250 });
    expect([owner.availablePoints, owner.owedPoints]).toEqual([0, 250]);
    expect(summary(account.entries.at(-1)!)).toEqual(["Reversed", -50, 0, 250]);
  });

  it("takes spent points from the oldest other lot before any are owed", () => {
    const { member: owner, account, lots } = accountWith([January, 400], [February, 300], [March, 200]);
    account.redeem(500, Today, null, "Redeemed", Now);
    expect(account.reverse(300, lots[1], Today, "P-101", Now)).toEqual({ reversed: 300, fromPurchase: 200, writtenOff: 0, fromOtherPoints: 100, owed: 0 });
    expect(lots.map((l) => l.remaining)).toEqual([0, 0, 100]);
    expect([owner.availablePoints, owner.owedPoints]).toEqual([100, 0]);
  });

  it("writes off reversed points that had expired", () => {
    const { member: owner, account, lots } = accountWith([addYears(January, -1), 500], [March, 100]);
    account.redeem(200, Today, null, "Redeemed", Now);
    account.expireDue(Today, Now);
    expect(account.reverse(450, lots[0], Today, "P-100", Now)).toEqual({ reversed: 450, fromPurchase: 0, writtenOff: 300, fromOtherPoints: 100, owed: 50 });
    expect([lots[0]!.expiredPoints, lots[0]!.state.writtenOffPoints]).toEqual([300, 300]);
    expect([owner.availablePoints, owner.owedPoints]).toEqual([0, 50]);
    expect(account.entries.at(-1)!.state.description).toBe(
      "450 points reversed for a return on purchase P-100: 300 points had already expired; 100 points from other points; 50 points already spent are owed",
    );
  });

  it("owes nothing for spent points once the membership is closed", () => {
    const { member: owner, account, lots } = accountWith([January, 300]);
    account.redeem(300, Today, null, "Redeemed", Now);
    owner.close(null, Today);
    expect(account.reverse(300, lots[0], Today, "P-100", Now)).toEqual({ reversed: 300, fromPurchase: 0, writtenOff: 0, fromOtherPoints: 0, owed: 0 });
    expect(owner.owedPoints).toBe(0);
    expect(account.entries.at(-1)!.state.description).toMatch(/300 points already spent are not owed as the membership is closed$/);
  });

  it("changes nothing for no points, and needs the purchase's lot otherwise", () => {
    const { account, lots } = accountWith([January, 300]);
    expect(account.reverse(0, undefined, Today, "P-100", Now)).toEqual({ reversed: 0, fromPurchase: 0, writtenOff: 0, fromOtherPoints: 0, owed: 0 });
    expect(account.entries).toHaveLength(0);
    expect(() => account.reverse(10, undefined, Today, "P-100", Now)).toThrow("Points can only be reversed from the lot they were earned in.");
    expect(() => account.reverse(301, lots[0], Today, "P-100", Now)).toThrow("Cannot reverse 301 more points of a lot of 300.");
  });

  it("refuses a lot of another member", () => {
    const { account } = accountWith([January, 300]);
    const other = accountWith([January, 100]).lots[0]!;
    Object.defineProperty(other, "memberId", { value: 2 });
    expect(() => account.reverse(10, other, Today, "P-100", Now)).toThrow("The lot belongs to another member.");
  });
});

describe("expiry", () => {
  it("expires what is left of lots on their expiry date", () => {
    const { member: owner, account, lots } = accountWith([addYears(Today, -1), 300], [addDays(addYears(Today, -1), 1), 200], [January, 100]);
    account.redeem(100, Today, null, "Redeemed", Now);
    expect(account.expireDue(Today, Now)).toEqual({ lots: 1, points: 200 });
    expect(lots.map((l) => l.remaining)).toEqual([0, 200, 100]);
    expect(owner.availablePoints).toBe(300);
    expect(summary(account.entries.at(-1)!).slice(0, 3)).toEqual(["Expired", -200, 300]);
    expect(account.entries.at(-1)!.state.description).toBe("200 points earned on 2025-03-16 expired at the end of 2026-03-15");
    expect(account.expireDue(Today, Now)).toEqual({ lots: 0, points: 0 });
  });

  it("gives notice once for points expiring within the notice period", () => {
    const yearAgo = addYears(Today, -1);
    const { member: owner, account, lots } = accountWith(
      [addDays(yearAgo, 10), 100],
      [addDays(yearAgo, 10), 50],
      [addDays(yearAgo, 30), 70],
      [addDays(yearAgo, 31), 90],
    );
    expect(account.giveExpiryNotices(Today, 30, Now)).toEqual([
      { expiresOn: addDays(Today, 10), points: 150 },
      { expiresOn: addDays(Today, 30), points: 70 },
    ]);
    expect(lots.map((l) => l.noticeSentOn)).toEqual([Today, Today, Today, null]);
    const events = owner.dequeueEvents().filter((e): e is PointsExpiring => e.type === "PointsExpiring");
    expect(events.map((e) => [e.memberNumber, e.points, e.expiresOn])).toEqual([
      ["M-0001", 150, "2026-03-26"],
      ["M-0001", 70, "2026-04-15"],
    ]);
    expect(account.giveExpiryNotices(Today, 30, Now)).toEqual([]);
    expect(account.giveExpiryNotices(addDays(Today, 1), 0, Now)).toEqual([]);
    expect(account.giveExpiryNotices(addDays(Today, 1), 30, Now)).toEqual([{ expiresOn: addDays(Today, 31), points: 90 }]);
  });

  it("gives no notice for points already used", () => {
    const { account } = accountWith([addDays(addYears(Today, -1), 10), 100]);
    account.redeem(100, Today, null, "Redeemed", Now);
    expect(account.giveExpiryNotices(Today, 30, Now)).toEqual([]);
  });
});

describe("closing", () => {
  it("forfeits the points left and writes off what is owed", () => {
    const { member: owner, account, lots } = accountWith([January, 300], [February, 100]);
    account.redeem(300, Today, null, "Redeemed", Now);
    account.reverse(300, lots[0], Today, "P-100", Now);
    expect(account.forfeitAll(Today, "membership closed", Now)).toBe(0);
    expect([owner.availablePoints, owner.owedPoints]).toEqual([0, 0]);
    expect(account.entries.at(-1)!.state.description).toBe("0 points forfeited and 200 points owed written off: membership closed");
  });

  it("forfeits every point left", () => {
    const { member: owner, account } = accountWith([January, 300], [February, 100]);
    expect(account.forfeitAll(Today, "membership closed", Now)).toBe(400);
    expect(owner.availablePoints).toBe(0);
    expect(summary(account.entries.at(-1)!).slice(0, 2)).toEqual(["Forfeited", -400]);
    expect(account.entries.at(-1)!.state.description).toBe("400 points forfeited: membership closed");
    expect(account.forfeitAll(Today, "again", Now)).toBe(0);
  });
});

describe("the earning window", () => {
  it("counts only points earned in the last twelve months, net of returns", () => {
    const { account, lots } = accountWith([addYears(Today, -1), 500], [addDays(addYears(Today, -1), 1), 300], [January, 200]);
    account.reverse(50, lots[2], Today, "P-102", Now);
    expect(EarningWindow.earnedLast12Months(lots, Today)).toBe(450);
    expect(EarningWindow.closedBefore(Today)).toBe(addYears(Today, -1));
  });
});

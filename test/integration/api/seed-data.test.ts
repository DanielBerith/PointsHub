import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { startApp, Today, type PointsApi, type TestApp } from "../support/harness.js";

let t: TestApp;
let api: PointsApi;

beforeAll(async () => {
  t = await startApp({ seed: true });
  api = t.api;
});
afterAll(() => t.close());

async function member(number: string): Promise<any> {
  const items = (await api.page(`/api/members?search=${number}`)).items;
  expect(items).toHaveLength(1);
  return items[0];
}

describe("the sample data, replayed up to 16 March 2026", () => {
  it("has members in every tier and status", async () => {
    const members = (await api.page("/api/members")).items;
    expect(members.map((m: any) => [m.number, m.status, m.tierCode, m.availablePoints, m.earnedLast12Months])).toEqual([
      ["M-0001", "Active", "GOLD", 2_430, 3_430],
      ["M-0002", "Active", "MEMBER", 0, 0],
      ["M-0003", "Active", "MEMBER", 420, 420],
      ["M-0004", "Active", "SILVER", 190, 1_490],
      ["M-0005", "Suspended", "MEMBER", 481, 481],
      ["M-0006", "Closed", "MEMBER", 0, 610],
      ["M-0007", "Active", "MEMBER", 0, 0],
      ["M-0008", "Active", "PLATINUM", 5_430, 6_230],
    ]);
    expect(members.every((m: any) => m.owedPoints === 0)).toBe(true);
    expect(members.find((m: any) => m.number === "M-0007").joinedOn).toBe("2026-03-11");
  });

  it("keeps every balance in step with its lots and its ledger", async () => {
    for (const m of (await api.page("/api/members")).items) {
      const lots = (await api.page(`/api/members/${m.id}/lots?pageSize=100`)).items;
      const ledger = (await api.page(`/api/members/${m.id}/ledger?pageSize=100`)).items;
      expect(lots.reduce((total: number, lot: any) => total + lot.remaining, 0)).toBe(m.availablePoints);
      let running = 0;
      for (const entry of [...ledger].reverse()) {
        running += entry.points;
        expect(entry.balanceAfter).toBe(running);
      }
      expect(running).toBe(m.availablePoints);
    }
  });

  it("redeemed old points first and let part of a lot expire", async () => {
    const m = await member("M-0001");
    const lots = (await api.page(`/api/members/${m.id}/lots`)).items;
    const balance = await api.balance(m.id);
    expect(lots.slice(0, 3).map((l: any) => [l.points, l.remaining, l.expiredPoints])).toEqual([
      [450, 0, 150],
      [420, 0, 0],
      [600, 20, 0],
    ]);
    expect([balance.totalRedeemed, balance.totalExpired]).toEqual([1_300, 150]);
    expect([m.nextExpiryOn, m.nextExpiryPoints]).toEqual(["2026-06-08", 20]);
  });

  it("let points age out and expire, and wrote off a late return", async () => {
    const m = await member("M-0002");
    const ledger = (await api.page(`/api/members/${m.id}/ledger`)).items;
    const returned = (await api.page(`/api/purchases?memberId=${m.id}&hasReturns=true`)).items;
    expect(ledger.map((e: any) => [e.type, e.points])).toEqual([
      ["Reversed", 0],
      ["Expired", -200],
      ["Expired", -950],
      ["Earned", 200],
      ["Earned", 950],
    ]);
    expect(returned).toHaveLength(1);
    expect([returned[0].returns[0].pointsReversed, returned[0].returns[0].pointsWrittenOff, returned[0].status]).toEqual([450, 450, "PartlyReturned"]);
  });

  it("settled points owed after a return from later purchases", async () => {
    const m = await member("M-0004");
    const balance = await api.balance(m.id);
    const purchases = (await api.page(`/api/purchases?memberId=${m.id}&hasReturns=true`)).items;
    const returns = purchases.flatMap((p: any) => p.returns).sort((a: any, b: any) => a.id - b.id);
    expect([balance.totalSettled, balance.totalReversed, balance.availablePoints]).toEqual([860, 950, 190]);
    expect(returns.map((r: any) => [r.pointsReversed, r.pointsFromPurchase, r.pointsOwed])).toEqual([
      [900, 40, 860],
      [50, 50, 0],
    ]);
  });

  it("gave notice today of points due to expire soon", async () => {
    const m = await member("M-0003");
    const lots = (await api.page(`/api/members/${m.id}/lots?expiresBy=2026-04-15`)).items;
    expect([m.nextExpiryOn, m.nextExpiryPoints]).toEqual(["2026-04-05", 300]);
    expect(lots.map((l: any) => l.noticeSentOn)).toEqual([Today]);
  });

  it("earns nothing on fuel and kept the old home rate for a late claim", async () => {
    const m = await member("M-0008");
    const purchases = (await api.page(`/api/purchases?memberId=${m.id}`)).items;
    const late = purchases.find((p: any) => p.purchaseDate === "2025-12-26");
    expect([late.lines[0].ruleCode, late.pointsEarned, late.createdAt.slice(0, 10)]).toEqual(["HOME-BASE", 900, "2026-01-10"]);
    const fuel = purchases.flatMap((p: any) => p.lines).filter((l: any) => l.ruleCode === "FUEL-NONE");
    expect(fuel.map((l: any) => l.points)).toEqual([0, 0]);
  });

  it("has rules in every status and a rate change", async () => {
    const rules = (await api.page("/api/earning-rules")).items;
    expect(rules).toHaveLength(7);
    const byCode = new Map(rules.map((r: any) => [r.code, r]));
    expect(["FASHION-2X", "HOME-2X", "HOME-BASE"].map((code) => (byCode.get(code) as any).status)).toEqual(["Draft", "Active", "Retired"]);
    expect((byCode.get("HOME-BASE") as any).retiredOn).toBe("2026-01-01");
    expect((byCode.get("STANDARD") as any).categoryId).toBeNull();
  });

  it("has tiers, purchases and redemptions in place", async () => {
    const tiers = (await api.page("/api/tiers")).items;
    expect(tiers.map((tier: any) => [tier.code, tier.memberCount])).toEqual([
      ["MEMBER", 4],
      ["SILVER", 1],
      ["GOLD", 1],
      ["PLATINUM", 1],
    ]);
    expect((await api.page("/api/purchases")).totalCount).toBe(25);
    expect((await api.page("/api/redemptions")).totalCount).toBe(4);
  });

  it("ran the daily job each month and today", async () => {
    const runs = (await api.page("/api/jobs/daily-runs?pageSize=50")).items;
    expect(runs).toHaveLength(15);
    expect([runs[0].runDate, runs.at(-1).runDate]).toEqual([Today, "2025-02-01"]);
    expect(runs.every((r: any) => r.runBy === "system")).toBe(true);
    expect(runs.find((r: any) => r.runDate === "2026-02-01").downgrades).toBe(1);
    expect([runs[0].noticesGiven, runs[0].pointsNoticed]).toEqual([1, 300]);
  });

  it("is only added to an empty database", async () => {
    const { seedSampleData } = await import("../../../src/infrastructure/seeding/sample-data.js");
    expect(await seedSampleData(t.app.servicesAt, t.clock)).toBe(false);
    expect((await api.page("/api/members")).totalCount).toBe(8);
  });
});

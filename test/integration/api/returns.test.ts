import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { addDays } from "../../../src/domain/common/dates.js";
import type { TierChanged } from "../../../src/domain/points/points-events.js";
import { fieldErrors, ok, problem } from "../support/client.js";
import { startApp, Today, type PointsApi, type TestApp } from "../support/harness.js";

let t: TestApp;
let api: PointsApi;

beforeEach(async () => {
  t = await startApp();
  api = t.api;
  await api.standardTiers();
});
afterEach(() => t.close());

describe("a return", () => {
  it("takes back unused points from the purchase", async () => {
    const category = await api.earningCategory(2);
    const member = await api.member();
    const purchase = await api.purchase(member.id, addDays(Today, -3), [category, 333.33], [category, 50]);
    const response = await api.postReturn(purchase.id, Today, [1, 33.33]);
    const result = ok(response, 201);
    expect(response.location).toBe(`/api/purchases/${purchase.id}`);
    const r = result.return;
    expect([result.purchase.status, r.pointsReversed, r.pointsFromPurchase, r.pointsOwed, result.owedPoints, result.availablePoints]).toEqual([
      "PartlyReturned", 66, 66, 0, 0, 700,
    ]);
    expect(result.outcome).toBe(`33.33 returned on purchase ${purchase.reference} reverses 66 points: 66 points still unused from the purchase. Balance 700 points, tier MEMBER.`);
    expect(r.lines).toEqual([{ lineNumber: 1, categoryCode: purchase.lines[0].categoryCode, amount: 33.33, points: 66 }]);
    expect([r.reason, r.recordedBy, r.returnDate]).toEqual(["Returned", "user1", Today]);
    expect(result.purchase.lines.map((l: any) => [l.returnedAmount, l.reversedPoints])).toEqual([
      [33.33, 66],
      [0, 0],
    ]);
  });

  it("without lines returns everything left", async () => {
    const category = await api.earningCategory();
    const member = await api.member();
    const purchase = await api.purchase(member.id, addDays(Today, -3), [category, 100], [category, 60]);
    await api.return(purchase.id, addDays(Today, -1), [2, 10]);
    const result = await api.return(purchase.id, Today);
    const p = result.purchase;
    expect([p.status, result.return.amount, result.return.pointsReversed, p.returnedAmount, p.pointsReversed, p.netPoints]).toEqual(["Returned", 150, 150, 160, 160, 0]);
    expect(p.returns.map((r: any) => r.amount)).toEqual([10, 150]);
    expect([p.allowedTransitions, result.availablePoints]).toEqual([[], 0]);
  });

  it("makes points already spent owed, settled from the next purchase", async () => {
    const category = await api.earningCategory();
    const member = await api.member();
    const purchase = await api.purchase(member.id, addDays(Today, -10), [category, 500]);
    await api.redeem(member.id, 450);
    const result = await api.return(purchase.id, Today);
    const r = result.return;
    expect([r.pointsReversed, r.pointsFromPurchase, r.pointsFromOtherPoints, r.pointsOwed]).toEqual([500, 50, 0, 450]);
    expect([result.availablePoints, result.owedPoints]).toEqual([0, 450]);
    expect(result.outcome).toContain("450 points had been spent and are owed, to be settled from the next points earned");
    await api.purchase(member.id, Today, [category, 600]);
    const balance = await api.balance(member.id);
    expect([balance.availablePoints, balance.owedPoints, balance.totalSettled, balance.totalReversed]).toEqual([150, 0, 450, 500]);
    const ledger = (await api.page(`/api/members/${member.id}/ledger`)).items;
    expect(ledger.map((e: any) => e.type)).toEqual(["Settled", "Earned", "Reversed", "Redeemed", "Earned"]);
  });

  it("takes spent points from other points before any are owed", async () => {
    const category = await api.earningCategory();
    const member = await api.member();
    const returned = await api.purchase(member.id, addDays(Today, -10), [category, 300]);
    await api.purchase(member.id, addDays(Today, -5), [category, 400]);
    await api.redeem(member.id, 300);
    const result = await api.return(returned.id, Today);
    expect([result.return.pointsFromPurchase, result.return.pointsFromOtherPoints, result.return.pointsOwed, result.availablePoints]).toEqual([0, 300, 0, 100]);
  });

  it("can move the member down a tier", async () => {
    const category = await api.earningCategory();
    const member = await api.member();
    const purchase = await api.purchase(member.id, addDays(Today, -1), [category, 1_200]);
    expect((await api.return(purchase.id, Today, [1, 300])).tierCode).toBe("MEMBER");
    const changes = t.events.received<TierChanged>("TierChanged").map((e) => [e.fromTier, e.toTier, e.isUpgrade]);
    expect(changes).toEqual([
      ["MEMBER", "SILVER", true],
      ["SILVER", "MEMBER", false],
    ]);
  });

  it("is still taken from a suspended member", async () => {
    const category = await api.earningCategory();
    const member = await api.member();
    const purchase = await api.purchase(member.id, addDays(Today, -1), [category, 80]);
    ok(await api.client.post(`/api/members/${member.id}/suspend`));
    const result = await api.return(purchase.id, Today);
    expect([result.return.pointsReversed, result.availablePoints]).toEqual([80, 0]);
  });

  it("leaves a closed member owing nothing", async () => {
    const category = await api.earningCategory();
    const member = await api.member();
    const purchase = await api.purchase(member.id, addDays(Today, -1), [category, 80]);
    ok(await api.client.post(`/api/members/${member.id}/close`));
    const result = await api.return(purchase.id, Today);
    expect([result.return.pointsReversed, result.return.pointsOwed, result.owedPoints]).toEqual([80, 0, 0]);
    expect(result.outcome).toMatch(/the membership is closed, so points already spent are not owed\. Balance 0 points, tier MEMBER\.$/);
    expect((await api.getMember(member.id)).status).toBe("Closed");
  });

  it("of goods that earned nothing reverses nothing", async () => {
    const category = await api.category();
    const member = await api.member();
    const purchase = await api.purchase(member.id, Today, [category.id, 80]);
    const result = await api.return(purchase.id, Today);
    expect(result.return.pointsReversed).toBe(0);
    expect(result.outcome).toMatch(/it had earned no points on what was returned, so nothing is reversed\.$/);
  });

  it("writes off reversed points that had already expired", async () => {
    ok(await api.client.put("/api/settings", { expiryMonths: 1, expiryNoticeDays: 0, minimumRedemption: 100, redemptionStep: 10, claimWindowDays: 20 }));
    const category = await api.earningCategory();
    const member = await api.member();
    const purchase = await api.purchase(member.id, addDays(Today, -20), [category, 400]);
    await api.purchase(member.id, Today, [category, 100]);
    t.clock.set(new Date("2026-04-01T09:00:00Z"));
    expect((await api.runJob()).pointsExpired).toBe(400);
    const result = await api.return(purchase.id, "2026-04-01", [1, 100]);
    const r = result.return;
    expect([r.pointsReversed, r.pointsFromPurchase, r.pointsWrittenOff, r.pointsFromOtherPoints, result.availablePoints]).toEqual([100, 0, 100, 0, 100]);
    expect(result.outcome).toBe(`100.00 returned on purchase ${purchase.reference} reverses 100 points: 100 points that had already expired. Balance 100 points, tier MEMBER.`);
    const lot = (await api.page(`/api/members/${member.id}/lots?open=false`)).items[0];
    expect([lot.expiredPoints, lot.writtenOffPoints, lot.reversedPoints]).toEqual([400, 100, 100]);
  });

  it.each([
    [1, 100.01, "return_exceeds_line"],
    [2, 1, "unknown_line"],
  ])("must fit the purchase: line %d, %d gives %s", async (line, amount, code) => {
    const category = await api.earningCategory();
    const member = await api.member();
    const purchase = await api.purchase(member.id, Today, [category, 100]);
    expect(problem(await api.postReturn(purchase.id, Today, [line, amount]), 422).code).toBe(code);
    expect((await api.client.getOk(`/api/purchases/${purchase.id}`)).status).toBe("Recorded");
  });

  it.each([
    [-3, "return_before_purchase"],
    [1, "return_in_future"],
  ])("is dated between the purchase and today: %d days gives %s", async (days, code) => {
    const category = await api.earningCategory();
    const member = await api.member();
    const purchase = await api.purchase(member.id, addDays(Today, -2), [category, 100]);
    expect(problem(await api.postReturn(purchase.id, addDays(Today, days)), 422).code).toBe(code);
  });

  it("cannot be made twice on a fully returned purchase", async () => {
    const category = await api.earningCategory();
    const member = await api.member();
    const purchase = await api.purchase(member.id, Today, [category, 100]);
    await api.return(purchase.id, Today);
    expect(problem(await api.postReturn(purchase.id, Today), 409).code).toBe("invalid_status_transition");
  });

  it("of an unknown purchase is not found", async () => {
    expect(problem(await api.postReturn(99_999, Today), 404).detail).toBe("Purchase 99999 was not found.");
  });

  it("reports invalid requests as field errors", async () => {
    const invalid = problem(await api.client.post("/api/purchases/1/returns", { returnDate: null, reason: null, lines: [{ lineNumber: 0, amount: -1 }] }), 400);
    expect(fieldErrors(invalid, "returnDate")).toEqual(["Required."]);
    expect(fieldErrors(invalid, "lines[0].lineNumber")).toEqual(["Must be between 1 and 50."]);
    expect(fieldErrors(invalid, "lines[0].amount")).toEqual(["Must be greater than 0."]);
  });
});

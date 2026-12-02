import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { addDays } from "../../../src/domain/common/dates.js";
import { purchaseRequest, startApp, Today, type PointsApi, type TestApp } from "../support/harness.js";

let t: TestApp;
let api: PointsApi;

beforeEach(async () => {
  t = await startApp();
  api = t.api;
});
afterEach(() => t.close());

const count = (responses: { status: number }[], status: number) => responses.filter((r) => r.status === status).length;

describe("requests at the same moment", () => {
  it("cannot spend the same points twice", async () => {
    const category = await api.earningCategory();
    const member = await api.member();
    await api.purchase(member.id, Today, [category, 500]);
    const responses = await Promise.all(Array.from({ length: 8 }, (_, i) => api.as(`user${i}`).postRedeem(member.id, 200)));
    expect([count(responses, 201), count(responses, 422)]).toEqual([2, 6]);
    const balance = await api.balance(member.id);
    expect([balance.availablePoints, balance.totalRedeemed]).toEqual([100, 400]);
  });

  it("record the same purchase once", async () => {
    const category = await api.earningCategory();
    const member = await api.member();
    const request = purchaseRequest(member.id, Today, [category, 100]);
    const responses = await Promise.all(Array.from({ length: 6 }, (_, i) => api.client.as(`user${i}`).post("/api/purchases", request)));
    expect([count(responses, 201), count(responses, 409)]).toEqual([1, 5]);
    expect((await api.getMember(member.id)).availablePoints).toBe(100);
  });

  it("cannot return more of a purchase than was bought", async () => {
    const category = await api.earningCategory();
    const member = await api.member();
    const purchase = await api.purchase(member.id, Today, [category, 100]);
    const responses = await Promise.all(Array.from({ length: 5 }, (_, i) => api.as(`user${i}`).postReturn(purchase.id, Today, [1, 40])));
    expect([count(responses, 201), count(responses, 422)]).toEqual([2, 3]);
    expect((await api.getMember(member.id)).availablePoints).toBe(20);
  });

  it("keep the ledger whole across purchases, redemptions and daily runs", async () => {
    const category = await api.earningCategory();
    const member = await api.member();
    await api.purchase(member.id, addDays(Today, -5), [category, 1_000]);
    const work = [];
    for (let i = 0; i < 4; i++) {
      const as = api.as(`user${i}`);
      work.push(as.postPurchase(member.id, Today, [category, 50]), as.postRedeem(member.id, 100), as.client.post("/api/jobs/daily-runs"));
    }
    const responses = await Promise.all(work);
    expect(responses.map((r) => r.status)).toEqual(Array(12).fill(201));
    const ledger = (await api.page(`/api/members/${member.id}/ledger?pageSize=100`)).items;
    const lots = (await api.page(`/api/members/${member.id}/lots`)).items;
    expect(ledger[0].balanceAfter).toBe(800);
    expect(lots.reduce((total: number, lot: any) => total + lot.remaining, 0)).toBe(800);
    expect((await api.getMember(member.id)).availablePoints).toBe(800);
    expect(ledger.map((e: any) => e.id)).toEqual([9, 8, 7, 6, 5, 4, 3, 2, 1]);
  });
});

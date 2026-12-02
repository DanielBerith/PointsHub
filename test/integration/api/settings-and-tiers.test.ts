import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { addDays, addMonths } from "../../../src/domain/common/dates.js";
import type { TierChanged } from "../../../src/domain/points/points-events.js";
import { fieldErrors, ok, problem } from "../support/client.js";
import { startApp, Today, type PointsApi, type TestApp } from "../support/harness.js";

let t: TestApp;
let api: PointsApi;

beforeEach(async () => {
  t = await startApp();
  api = t.api;
});
afterEach(() => t.close());

const settings = (expiryMonths: unknown, expiryNoticeDays: unknown, minimumRedemption: unknown, redemptionStep: unknown, claimWindowDays: unknown) => ({
  expiryMonths,
  expiryNoticeDays,
  minimumRedemption,
  redemptionStep,
  claimWindowDays,
});

describe("programme settings", () => {
  it("start with the defaults and show their effect today", async () => {
    expect(await api.client.getOk("/api/settings")).toEqual({
      ...settings(12, 30, 100, 10, 90),
      pointsEarnedTodayExpireOn: "2027-03-16",
      oldestClaimableDate: "2025-12-16",
    });
  });

  it("apply to points earned and redeemed from then on", async () => {
    const category = await api.earningCategory();
    const member = await api.member();
    const before = await api.purchase(member.id, Today, [category, 500]);
    const changed = ok(await api.client.put("/api/settings", settings(6, 14, 200, 50, 30)));
    const after = await api.purchase(member.id, Today, [category, 500]);
    expect([changed.pointsEarnedTodayExpireOn, changed.oldestClaimableDate]).toEqual([addMonths(Today, 6), addDays(Today, -30)]);
    expect([before.expiresOn, after.expiresOn]).toEqual([addMonths(Today, 12), addMonths(Today, 6)]);
    expect(problem(await api.postRedeem(member.id, 150), 422).code).toBe("redemption_below_minimum");
    expect(problem(await api.postRedeem(member.id, 220), 422).code).toBe("redemption_not_in_steps");
    expect(problem(await api.postPurchase(member.id, addDays(Today, -31), [category, 5]), 422).code).toBe("purchase_too_old");
    expect((await api.redeem(member.id, 250)).balanceAfter).toBe(750);
  });

  it.each([
    [settings(12, 30, 105, 10, 90), "minimum_not_in_steps"],
    [settings(2, 30, 100, 10, 56), "claim_window_too_long"],
  ])("refuse inconsistent values %#", async (request, code) => {
    expect(problem(await api.client.put("/api/settings", request), 422).code).toBe(code);
    expect((await api.client.getOk("/api/settings")).expiryMonths).toBe(12);
  });

  it("report missing or out of range values as field errors", async () => {
    const invalid = problem(await api.client.put("/api/settings", settings(null, 120, 100, 10, 90)), 400);
    expect(fieldErrors(invalid, "expiryMonths")).toEqual(["Required."]);
    expect(fieldErrors(invalid, "expiryNoticeDays")).toEqual(["Must be between 0 and 90."]);
  });
});

describe("tiers", () => {
  async function memberWithPoints(category: number, amount: number): Promise<any> {
    const member = await api.member();
    await api.purchase(member.id, Today, [category, amount]);
    return api.getMember(member.id);
  }

  it("start with the base tier only", async () => {
    expect((await api.page("/api/tiers")).items).toEqual([{ id: 1, code: "MEMBER", name: "Member", minPoints: 0, isBase: true, memberCount: 0 }]);
  });

  it("move the members who reach a new tier at once", async () => {
    const category = await api.earningCategory();
    const rich = await memberWithPoints(category, 1_500);
    await memberWithPoints(category, 400);
    const response = await api.client.post("/api/tiers", { code: "silver", name: "Silver", minPoints: 1_000 });
    const created = ok(response, 201);
    expect(response.location).toBe(`/api/tiers/${created.tier.id}`);
    expect([created.membersMoved, created.tier.code, created.tier.memberCount, created.tier.isBase]).toEqual([1, "SILVER", 1, false]);
    expect((await api.getMember(rich.id)).tierCode).toBe("SILVER");
    expect(t.events.received<TierChanged>("TierChanged").map((e) => [e.memberId, e.fromTier, e.toTier, e.isUpgrade])).toEqual([[rich.id, "MEMBER", "SILVER", true]]);
  });

  it("move members down when a threshold rises", async () => {
    const category = await api.earningCategory();
    const silver = await api.tier("SILVER", 1_000);
    const member = await memberWithPoints(category, 1_500);
    expect(member.tierCode).toBe("SILVER");
    const changed = ok(await api.client.put(`/api/tiers/${silver.tier.id}`, { name: "Silver", minPoints: 2_000 }));
    expect([changed.membersMoved, changed.tier.memberCount, changed.tier.minPoints]).toEqual([1, 0, 2_000]);
    const read = await api.getMember(member.id);
    expect([read.tierCode, read.nextTierCode, read.pointsToNextTier]).toEqual(["MEMBER", "SILVER", 500]);
    expect(t.events.received<TierChanged>("TierChanged").at(-1)!.isUpgrade).toBe(false);
  });

  it("move their members on when deleted, closed memberships included", async () => {
    const category = await api.earningCategory();
    const silver = await api.tier("SILVER", 1_000);
    await api.tier("GOLD", 2_000);
    const active = await memberWithPoints(category, 1_200);
    const closed = await memberWithPoints(category, 1_300);
    ok(await api.client.post(`/api/members/${closed.id}/close`));
    t.events.clear();
    expect(ok(await api.client.delete(`/api/tiers/${silver.tier.id}`))).toEqual({ membersMoved: 1 });
    expect((await api.getMember(active.id)).tierCode).toBe("MEMBER");
    const closedNow = await api.getMember(closed.id);
    expect([closedNow.tierCode, closedNow.status]).toEqual(["MEMBER", "Closed"]);
    expect(t.events.received<TierChanged>("TierChanged").map((e) => e.memberId)).toEqual([active.id]);
    problem(await api.client.get(`/api/tiers/${silver.tier.id}`), 404);
  });

  it("keep the base tier and unique thresholds and codes", async () => {
    expect(problem(await api.client.delete("/api/tiers/1"), 422).code).toBe("base_tier_required");
    expect(problem(await api.client.put("/api/tiers/1", { name: "Member", minPoints: 10 }), 422).code).toBe("base_tier_required");
    await api.tier("SILVER", 1_000);
    expect(problem(await api.client.post("/api/tiers", { code: "BRONZE", name: "Bronze", minPoints: 1_000 }), 422).code).toBe("duplicate_threshold");
    problem(await api.client.post("/api/tiers", { code: "SILVER", name: "Silver again", minPoints: 1_500 }), 409);
    problem(await api.client.delete("/api/tiers/999"), 404);
  });

  it("are listed by threshold with their member counts", async () => {
    const category = await api.earningCategory();
    await api.tier("GOLD", 2_500);
    await api.tier("SILVER", 1_000);
    await memberWithPoints(category, 3_000);
    await memberWithPoints(category, 10);
    await memberWithPoints(category, 20);
    const tiers = (await api.page("/api/tiers")).items;
    expect(tiers.map((tier: any) => [tier.code, tier.memberCount])).toEqual([
      ["MEMBER", 2],
      ["SILVER", 0],
      ["GOLD", 1],
    ]);
    expect((await api.page("/api/tiers?search=gol")).items.map((tier: any) => tier.code)).toEqual(["GOLD"]);
  });
});

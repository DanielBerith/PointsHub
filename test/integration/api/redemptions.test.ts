import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { addDays } from "../../../src/domain/common/dates.js";
import { fieldErrors, ok, problem, uniqueCode } from "../support/client.js";
import { startApp, Today, type PointsApi, type TestApp } from "../support/harness.js";

let t: TestApp;
let api: PointsApi;

beforeEach(async () => {
  t = await startApp();
  api = t.api.as("user2");
  await api.standardTiers();
});
afterEach(() => t.close());

async function memberWithLots(...purchases: [daysAgo: number, amount: number][]): Promise<{ member: number; lots: number[] }> {
  const category = await api.earningCategory();
  const member = await api.member();
  for (const [daysAgo, amount] of purchases) {
    await api.purchase(member.id, addDays(Today, -daysAgo), [category, amount]);
  }
  const lots = (await api.page(`/api/members/${member.id}/lots`)).items;
  return { member: member.id, lots: lots.map((l: any) => l.id) };
}

describe("a redemption", () => {
  it("uses the oldest points first", async () => {
    const { member, lots } = await memberWithLots([10, 200], [40, 150], [5, 300]);
    const response = await api.postRedeem(member, 400, uniqueCode("till-"));
    const redemption = ok(response, 201);
    expect(response.location).toBe(`/api/redemptions/${redemption.id}`);
    expect(redemption.allocations.map((a: any) => [a.lotId, a.points])).toEqual([
      [lots[0], 150],
      [lots[1], 200],
      [lots[2], 50],
    ]);
    expect([redemption.points, redemption.balanceAfter, redemption.recordedBy, redemption.redeemedOn]).toEqual([400, 250, "user2", Today]);
    expect(redemption.reference).toBe(redemption.reference.toUpperCase());
    const entries = (await api.page(`/api/members/${member}/ledger?type=Redeemed`)).items;
    expect(entries.map((e: any) => [e.points, e.balanceAfter, e.description, e.reference])).toEqual([[-400, 250, "Redeemed: Reward: Sample Gift 1", redemption.reference]]);
  });

  it("does not change the tier", async () => {
    const { member } = await memberWithLots([3, 1_200]);
    await api.redeem(member, 1_200);
    const read = await api.getMember(member);
    expect([read.tierCode, read.availablePoints, read.earnedLast12Months]).toEqual(["SILVER", 0, 1_200]);
  });

  it.each([
    [510, "insufficient_points"],
    [90, "redemption_below_minimum"],
    [125, "redemption_not_in_steps"],
  ])("follows the programme rules and the balance: %d points gives %s", async (points, code) => {
    const { member } = await memberWithLots([3, 500]);
    expect(problem(await api.postRedeem(member, points), 422).code).toBe(code);
    expect((await api.getMember(member)).availablePoints).toBe(500);
  });

  it("is refused for a suspended member", async () => {
    const { member } = await memberWithLots([3, 500]);
    ok(await api.client.post(`/api/members/${member}/suspend`));
    expect(problem(await api.postRedeem(member, 100), 422).code).toBe("member_suspended");
  });

  it("uses a reference once", async () => {
    const { member } = await memberWithLots([3, 500]);
    const reference = uniqueCode("TILL-");
    await api.redeem(member, 100, reference);
    expect(problem(await api.postRedeem(member, 100, reference), 409).detail).toBe(`Redemption reference ${reference} is already recorded.`);
    expect((await api.getMember(member)).availablePoints).toBe(400);
  });

  it("is listed newest first and filtered", async () => {
    const { member } = await memberWithLots([3, 900]);
    const first = await api.redeem(member, 100);
    const second = await api.redeem(member, 200, uniqueCode("TILL-"));
    const ids = async (query: string) => (await api.page(`/api/redemptions?${query}`)).items.map((r: any) => r.id);
    expect(await ids(`memberId=${member}`)).toEqual([second.id, first.id]);
    expect(await ids(`search=${second.reference}`)).toEqual([second.id]);
    expect(await ids(`memberId=${member}&to=${addDays(Today, -1)}`)).toEqual([]);
    expect(await ids(`from=${Today}`)).toEqual([second.id, first.id]);
    expect((await api.client.getOk(`/api/redemptions/${first.id}`)).id).toBe(first.id);
    problem(await api.client.get("/api/redemptions/999"), 404);
  });

  it("needs a known member and a valid request", async () => {
    problem(await api.postRedeem(99_999, 100), 404);
    const invalid = problem(await api.client.post("/api/redemptions", { memberId: null, points: -5, description: null, reference: null }), 400);
    expect(fieldErrors(invalid, "memberId")).toEqual(["Required."]);
    expect(fieldErrors(invalid, "points")).toEqual(["Must be between 1 and 1000000."]);
    expect(fieldErrors(invalid, "description")).toEqual(["Required."]);
  });

  it("keeps balances, lots and the ledger in agreement", async () => {
    const { member } = await memberWithLots([30, 250], [20, 400], [2, 120]);
    await api.redeem(member, 300);
    await api.redeem(member, 200);
    const ledger = (await api.page(`/api/members/${member}/ledger`)).items;
    const lots = (await api.page(`/api/members/${member}/lots`)).items;
    let running = 0;
    for (const entry of [...ledger].reverse()) {
      running += entry.points;
      expect(entry.balanceAfter).toBe(running);
    }
    expect(running).toBe(270);
    expect(lots.reduce((total: number, lot: any) => total + lot.remaining, 0)).toBe(270);
    expect(ledger[0].type).toBe("Redeemed");
  });
});

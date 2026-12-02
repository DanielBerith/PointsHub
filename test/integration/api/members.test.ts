import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { addDays, addYears } from "../../../src/domain/common/dates.js";
import { ok, problem, uniqueCode } from "../support/client.js";
import { startApp, Today, type PointsApi, type TestApp } from "../support/harness.js";

let t: TestApp;
let api: PointsApi;

beforeEach(async () => {
  t = await startApp();
  api = t.api;
  await api.standardTiers();
});
afterEach(() => t.close());

describe("members", () => {
  it("start in the base tier with no points", async () => {
    const number = uniqueCode("m-");
    const response = await api.postMember(number);
    const member = ok(response, 201);
    expect(response.location).toBe(`/api/members/${member.id}`);
    expect([member.number, member.status, member.tierCode, member.tierName, member.joinedOn]).toEqual([number.toUpperCase(), "Active", "MEMBER", "Member", Today]);
    expect([member.availablePoints, member.owedPoints, member.earnedLast12Months, member.nextTierCode, member.pointsToNextTier]).toEqual([0, 0, 0, "SILVER", 1_000]);
    expect([member.nextExpiryOn, member.nextExpiryPoints, member.allowedTransitions]).toEqual([null, 0, ["Suspended", "Closed"]]);
  });

  it("use a number once", async () => {
    const member = await api.member();
    expect(problem(await api.postMember(member.number), 409).detail).toBe(`Member number ${member.number} is already in use.`);
  });

  it("can be renamed", async () => {
    const member = await api.member();
    expect(ok(await api.client.put(`/api/members/${member.id}`, { name: "Member 002" })).name).toBe("Member 002");
  });

  it("can be suspended and reactivated", async () => {
    const member = await api.member();
    const suspended = ok(await api.client.post(`/api/members/${member.id}/suspend`, { reason: "Card reported lost" }));
    expect([suspended.status, suspended.statusReason, suspended.statusChangedOn]).toEqual(["Suspended", "Card reported lost", Today]);
    const reactivated = ok(await api.client.post(`/api/members/${member.id}/reactivate`));
    expect([reactivated.status, reactivated.statusReason]).toEqual(["Active", null]);
  });

  it("forfeit the points left on closing, which is final", async () => {
    const member = await api.member();
    const category = await api.earningCategory();
    await api.purchase(member.id, Today, [category, 250]);
    const closed = ok(await api.client.post(`/api/members/${member.id}/close`, { reason: "Moved away" }));
    expect([closed.member.status, closed.member.availablePoints, closed.pointsForfeited, closed.owedPointsWrittenOff]).toEqual(["Closed", 0, 250, 0]);
    expect(closed.member.nextTierCode).toBeNull();
    const forfeits = (await api.page(`/api/members/${member.id}/ledger?type=Forfeited`)).items;
    expect(forfeits.map((e: any) => [e.points, e.description])).toEqual([[-250, "250 points forfeited: membership closed (Moved away)"]]);
    expect(problem(await api.client.post(`/api/members/${member.id}/reactivate`), 409).code).toBe("invalid_status_transition");
  });

  it("cannot be reactivated while active", async () => {
    const member = await api.member();
    expect(problem(await api.client.post(`/api/members/${member.id}/reactivate`), 409).detail).toBe("Member cannot move from Active to Active.");
  });

  it("are filtered by status, points and owed points", async () => {
    const category = await api.earningCategory();
    const rich = await api.member();
    await api.purchase(rich.id, Today, [category, 987_654]);
    const suspended = await api.member();
    ok(await api.client.post(`/api/members/${suspended.id}/suspend`));
    const owing = await api.member();
    const owingPurchase = await api.purchase(owing.id, Today, [category, 500]);
    await api.redeem(owing.id, 400);
    await api.return(owingPurchase.id, Today);
    const ids = async (query: string) => (await api.page(`/api/members?${query}`)).items.map((m: any) => m.id);
    expect(await ids("minPoints=987654")).toEqual([rich.id]);
    expect(await ids("status=Suspended")).toEqual([suspended.id]);
    expect(await ids("hasOwedPoints=true")).toEqual([owing.id]);
    expect(await ids(`search=${rich.number}`)).toEqual([rich.id]);
    expect(await ids("search=member 001")).toHaveLength(3);
  });

  it("are filtered by tier and listed in pages", async () => {
    const category = await api.earningCategory();
    const gold = await api.member();
    await api.purchase(gold.id, Today, [category, 2_500]);
    await api.member();
    const tierId = (await api.getMember(gold.id)).tierId;
    expect((await api.page(`/api/members?tierId=${tierId}`)).items.map((m: any) => [m.id, m.tierCode])).toEqual([[gold.id, "GOLD"]]);
    const page = await api.page("/api/members?page=2&pageSize=1");
    expect([page.items.length, page.totalCount, page.totalPages, page.hasPreviousPage]).toEqual([1, 2, 2, true]);
  });
});

describe("a member's points", () => {
  it("show totals and points due to expire by date in the balance", async () => {
    const category = await api.earningCategory();
    const member = await api.member();
    await api.purchase(member.id, addDays(Today, -20), [category, 300]);
    await api.purchase(member.id, addDays(Today, -5), [category, 200]);
    await api.redeem(member.id, 350);
    const balance = await api.balance(member.id);
    expect([balance.availablePoints, balance.owedPoints, balance.earnedLast12Months, balance.totalEarned, balance.totalRedeemed, balance.tierCode]).toEqual([
      150, 0, 500, 500, 350, "MEMBER",
    ]);
    expect(balance.expiring).toEqual([{ expiresOn: addYears(addDays(Today, -5), 1), points: 150 }]);
    const read = await api.getMember(member.id);
    expect([read.nextExpiryOn, read.nextExpiryPoints]).toEqual([addYears(addDays(Today, -5), 1), 150]);
  });

  it("are listed in the ledger newest first, with filters", async () => {
    const category = await api.earningCategory();
    const member = await api.member();
    const purchase = await api.purchase(member.id, addDays(Today, -3), [category, 400]);
    await api.redeem(member.id, 100, uniqueCode("TILL-"));
    const ledger = (url: string) => api.page(`/api/members/${member.id}/ledger${url}`);
    expect((await ledger("")).items.map((e: any) => [e.type, e.points, e.balanceAfter])).toEqual([
      ["Redeemed", -100, 300],
      ["Earned", 400, 400],
    ]);
    expect((await ledger("?type=Earned")).items.map((e: any) => e.occurredOn)).toEqual([addDays(Today, -3)]);
    expect((await ledger(`?from=${Today}`)).items.map((e: any) => e.type)).toEqual(["Redeemed"]);
    expect((await ledger(`?to=${addDays(Today, -1)}`)).items.map((e: any) => e.type)).toEqual(["Earned"]);
    expect((await ledger(`?reference=${purchase.reference.toLowerCase()}`)).items.map((e: any) => e.type)).toEqual(["Earned"]);
  });

  it("are kept in lots listed oldest first, filtered by whether points are left", async () => {
    const category = await api.earningCategory();
    const member = await api.member();
    const first = await api.purchase(member.id, addDays(Today, -30), [category, 100]);
    const second = await api.purchase(member.id, addDays(Today, -10), [category, 200]);
    await api.redeem(member.id, 100);
    const lots = (query: string) => api.page(`/api/members/${member.id}/lots${query}`);
    expect((await lots("")).items.map((l: any) => [l.purchaseId, l.remaining])).toEqual([
      [first.id, 0],
      [second.id, 200],
    ]);
    expect((await lots("?open=true")).items.map((l: any) => l.purchaseId)).toEqual([second.id]);
    expect((await lots("?open=false")).items.map((l: any) => l.purchaseId)).toEqual([first.id]);
    expect((await lots(`?expiresBy=${addYears(addDays(Today, -30), 1)}`)).items.map((l: any) => l.purchaseId)).toEqual([first.id]);
  });

  it.each(["/api/members/99999/ledger", "/api/members/99999/lots", "/api/members/99999/balance", "/api/members/99999"])(
    "of an unknown member are not found at %s",
    async (url) => {
      expect(problem(await api.client.get(url), 404).detail).toBe("Member 99999 was not found.");
    },
  );
});

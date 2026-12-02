import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { addDays, addMonths, addYears } from "../../../src/domain/common/dates.js";
import type { PointsEarned, TierChanged } from "../../../src/domain/points/points-events.js";
import { fieldErrors, ok, problem } from "../support/client.js";
import { purchaseRequest, ruleRequest, startApp, Today, type PointsApi, type TestApp } from "../support/harness.js";

let t: TestApp;
let api: PointsApi;

beforeEach(async () => {
  t = await startApp();
  api = t.api;
  await api.standardTiers();
});
afterEach(() => t.close());

describe("recording a purchase", () => {
  it("earns points line by line into a new lot", async () => {
    const doubled = await api.earningCategory(2);
    const halved = await api.earningCategory(1, 2);
    const member = await api.member();
    const response = await api.postPurchase(member.id, addDays(Today, -2), [doubled, 120.5], [halved, 99.99]);
    const purchase = ok(response, 201);
    expect(response.location).toBe(`/api/purchases/${purchase.id}`);
    expect([purchase.status, purchase.totalAmount, purchase.pointsEarned, purchase.expiresOn]).toEqual(["Recorded", 220.49, 290, addYears(addDays(Today, -2), 1)]);
    expect(purchase.lines.map((l: any) => l.points)).toEqual([241, 49]);
    expect(purchase.lines[0].explanation).toMatch(/1 point per 1\.00 x 2 = 241 points\.$/);
    expect([purchase.recordedBy, purchase.memberNumber]).toEqual(["user1", member.number]);
    const read = await api.getMember(member.id);
    expect([read.availablePoints, read.earnedLast12Months]).toEqual([290, 290]);
    expect(await api.client.getOk(`/api/purchases/${purchase.id}`)).toEqual(purchase);
  });

  it("raises PointsEarned", async () => {
    const category = await api.earningCategory();
    const member = await api.member();
    const purchase = await api.purchase(member.id, Today, [category, 75]);
    const earned = t.events.received<PointsEarned>("PointsEarned");
    expect(earned.map((e) => [e.purchaseId, e.memberId, e.memberNumber, e.reference, e.points, e.expiresOn])).toEqual([
      [purchase.id, member.id, member.number, purchase.reference, 75, addYears(Today, 1)],
    ]);
  });

  it("moves the member up a tier at once on reaching a threshold", async () => {
    const category = await api.earningCategory();
    const member = await api.member();
    await api.purchase(member.id, addDays(Today, -1), [category, 900]);
    await api.purchase(member.id, Today, [category, 150]);
    const read = await api.getMember(member.id);
    expect([read.tierCode, read.tierSince, read.nextTierCode, read.pointsToNextTier]).toEqual(["SILVER", Today, "GOLD", 1_450]);
    const changed = t.events.received<TierChanged>("TierChanged");
    expect(changed.map((e) => [e.memberId, e.fromTier, e.toTier, e.earnedLast12Months, e.isUpgrade])).toEqual([[member.id, "MEMBER", "SILVER", 1_050, true]]);
  });

  it("in a category without a rule earns nothing but is kept", async () => {
    const category = await api.category();
    const member = await api.member();
    const purchase = await api.purchase(member.id, Today, [category.id, 50]);
    expect([purchase.pointsEarned, purchase.lines[0].ruleCode]).toEqual([0, null]);
    expect(t.events.received("PointsEarned")).toEqual([]);
    expect((await api.page(`/api/members/${member.id}/lots`)).items).toEqual([]);
  });

  it("claimed late earns at the rate on its date", async () => {
    const category = await api.category();
    const old = await api.rule(ruleRequest(category.id, { multiplier: 1.5, from: addMonths(Today, -6) }));
    ok(await api.client.post(`/api/earning-rules/${old.id}/retire`));
    await api.rule(ruleRequest(category.id, { multiplier: 2, from: Today }));
    const member = await api.member();
    const late = await api.purchase(member.id, addDays(Today, -20), [category.id, 100]);
    const current = await api.purchase(member.id, Today, [category.id, 100]);
    expect([late.pointsEarned, late.lines[0].ruleCode]).toEqual([150, old.code]);
    expect(current.pointsEarned).toBe(200);
  });

  it("uses a later rule for the category while it runs", async () => {
    const category = await api.category();
    await api.rule(ruleRequest(category.id, { from: addMonths(Today, -6) }));
    await api.rule(ruleRequest(category.id, { multiplier: 3, from: addDays(Today, -7), to: addDays(Today, 7) }));
    const member = await api.member();
    const during = await api.purchase(member.id, Today, [category.id, 10]);
    const before = await api.purchase(member.id, addDays(Today, -8), [category.id, 10]);
    expect([during.pointsEarned, before.pointsEarned]).toEqual([30, 10]);
  });

  it.each([
    [-91, "purchase_too_old"],
    [1, "purchase_in_future"],
  ])("is only allowed within the claim window: %d days gives %s", async (days, code) => {
    const category = await api.earningCategory();
    const member = await api.member();
    expect(problem(await api.postPurchase(member.id, addDays(Today, days), [category, 10]), 422).code).toBe(code);
    await api.purchase(member.id, addDays(Today, -90), [category, 10]);
  });

  it.each([
    ["suspend", "member_suspended"],
    ["close", "member_closed"],
  ])("is refused after the member is told to %s", async (action, code) => {
    const category = await api.earningCategory();
    const member = await api.member();
    ok(await api.client.post(`/api/members/${member.id}/${action}`));
    expect(problem(await api.postPurchase(member.id, Today, [category, 10]), 422).code).toBe(code);
    expect((await api.page(`/api/purchases?memberId=${member.id}`)).items).toEqual([]);
  });

  it("keeps a reference once", async () => {
    const category = await api.earningCategory();
    const member = await api.member();
    const request = purchaseRequest(member.id, Today, [category, 10]);
    ok(await api.client.post("/api/purchases", request), 201);
    expect(problem(await api.client.post("/api/purchases", request), 409).detail).toBe(`Purchase reference ${request["reference"]} is already recorded.`);
    expect((await api.getMember(member.id)).availablePoints).toBe(10);
  });

  it("needs a known member and categories", async () => {
    const category = await api.earningCategory();
    const member = await api.member();
    problem(await api.postPurchase(99_999, Today, [category, 10]), 404);
    expect(problem(await api.postPurchase(member.id, Today, [99_999, 10]), 404).detail).toBe("Category 99999 was not found.");
  });

  it("reports invalid requests as field errors", async () => {
    const invalid = problem(await api.client.post("/api/purchases", { memberId: 0, reference: "P 1", purchaseDate: null, lines: [{ categoryId: null, amount: 1.234 }] }), 400);
    expect(fieldErrors(invalid, "memberId")).toEqual(["Must be a positive number."]);
    expect(fieldErrors(invalid, "purchaseDate")).toEqual(["Required."]);
    expect(fieldErrors(invalid, "lines[0].categoryId")).toEqual(["Required."]);
    expect(fieldErrors(invalid, "lines[0].amount")).toEqual(["Can have at most 2 decimals."]);
    expect(fieldErrors(invalid, "reference")).toHaveLength(1);
    const empty = problem(await api.client.post("/api/purchases", { memberId: 1, reference: "P-1", purchaseDate: Today, lines: [] }), 400);
    expect(fieldErrors(empty, "lines")).toEqual(["Must have at least one line."]);
  });
});

describe("a quote", () => {
  it("shows what a purchase would earn without recording it", async () => {
    const category = await api.earningCategory(2);
    const quote = ok(await api.client.post("/api/purchases/quote", { lines: [{ categoryId: category, amount: 12.34 }] }));
    expect([quote.purchaseDate, quote.points, quote.expiresOn]).toEqual([Today, 24, addYears(Today, 1)]);
    expect(quote.lines.map((l: any) => l.points)).toEqual([24]);
    expect((await api.page("/api/purchases")).totalCount).toBe(0);
  });

  it("uses the rules of the date given", async () => {
    const category = await api.category();
    await api.rule(ruleRequest(category.id, { multiplier: 2, from: Today }));
    const quote = ok(await api.client.post("/api/purchases/quote", { purchaseDate: addDays(Today, -1), lines: [{ categoryId: category.id, amount: 10 }] }));
    expect([quote.points, quote.lines[0].ruleCode]).toEqual([0, null]);
  });
});

describe("the purchase list", () => {
  it("is filtered by member, dates, category and returns", async () => {
    const category = await api.earningCategory();
    const other = await api.earningCategory();
    const member = await api.member();
    const old = await api.purchase(member.id, addDays(Today, -40), [category, 10]);
    const recent = await api.purchase(member.id, addDays(Today, -2), [other, 10]);
    await api.return(recent.id, Today);
    const ids = async (query: string) => (await api.page(`/api/purchases?${query}`)).items.map((p: any) => p.id);
    expect(await ids(`memberId=${member.id}`)).toEqual([recent.id, old.id]);
    expect(await ids(`memberId=${member.id}&from=${addDays(Today, -30)}`)).toEqual([recent.id]);
    expect(await ids(`to=${addDays(Today, -30)}`)).toEqual([old.id]);
    expect(await ids(`categoryId=${category}`)).toEqual([old.id]);
    expect(await ids(`memberId=${member.id}&status=Returned`)).toEqual([recent.id]);
    expect(await ids(`memberId=${member.id}&hasReturns=false`)).toEqual([old.id]);
    expect(await ids(`hasReturns=true`)).toEqual([recent.id]);
    expect(await ids(`search=${old.reference}`)).toEqual([old.id]);
  });

  it("refuses a date range that ends before it starts", async () => {
    const invalid = problem(await api.client.get(`/api/purchases?from=${Today}&to=${addDays(Today, -1)}`), 400);
    expect(fieldErrors(invalid, "to")).toEqual(["Must be on or after from."]);
  });
});

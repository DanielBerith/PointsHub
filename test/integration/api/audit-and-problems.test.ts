import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { fieldErrors, ok, problem } from "../support/client.js";
import { ruleRequest, startApp, Today, type PointsApi, type TestApp } from "../support/harness.js";

let t: TestApp;
let api: PointsApi;

beforeEach(async () => {
  t = await startApp();
  api = t.api;
});
afterEach(() => t.close());

const audit = (query: string) => api.page(`/api/audit?${query}`);

describe("the audit trail", () => {
  it("records a member's status changes with the actor", async () => {
    const member = await api.member();
    ok(await api.client.as("user7").post(`/api/members/${member.id}/suspend`));
    ok(await api.client.as("user8").post(`/api/members/${member.id}/reactivate`));
    const entries = (await audit(`entityType=Member&entityId=${member.id}`)).items;
    expect(entries.map((e: any) => [e.summary, e.actor])).toEqual([
      ["Status changed from Suspended to Active", "user8"],
      ["Status changed from Active to Suspended", "user7"],
      ["Member created", "user1"],
    ]);
    expect(entries[1].changes.status).toEqual({ from: "Active", to: "Suspended" });
    expect((await audit("actor=user7")).totalCount).toBe(1);
  });

  it("records a purchase, its lines, its lot and the ledger", async () => {
    const category = await api.earningCategory();
    const member = await api.member();
    await api.purchase(member.id, Today, [category, 100], [category, 20]);
    expect((await audit("entityType=Purchase")).totalCount).toBe(1);
    expect((await audit("entityType=PurchaseLine")).totalCount).toBe(2);
    expect((await audit("entityType=PointsLot")).totalCount).toBe(1);
    expect((await audit("entityType=LedgerEntry")).totalCount).toBe(1);
    const balance = (await audit(`entityType=Member&entityId=${member.id}&action=Updated`)).items;
    expect(balance).toHaveLength(1);
    expect(balance[0].summary).toContain("availablePoints");
    expect(balance[0].changes.availablePoints).toEqual({ from: 0, to: 120 });
  });

  it("records returns and redemptions", async () => {
    const category = await api.earningCategory();
    const member = await api.member();
    const purchase = await api.purchase(member.id, Today, [category, 300]);
    await api.as("user2").redeem(member.id, 100);
    await api.as("user3").return(purchase.id, Today, [1, 50]);
    expect((await audit("entityType=Redemption")).items.map((e: any) => [e.actor, e.summary])).toEqual([["user2", "Redemption created"]]);
    expect((await audit("entityType=PurchaseReturn")).items.map((e: any) => e.actor)).toEqual(["user3"]);
    const status = (await audit(`entityType=Purchase&entityId=${purchase.id}&action=Updated`)).items;
    expect(status.map((e: any) => e.summary)).toEqual(["Status changed from Recorded to PartlyReturned"]);
  });

  it("records rule and settings changes", async () => {
    const category = await api.category();
    const rule = await api.rule(ruleRequest(category.id));
    ok(await api.client.put("/api/settings", { expiryMonths: 24, expiryNoticeDays: 30, minimumRedemption: 100, redemptionStep: 10, claimWindowDays: 90 }));
    expect((await audit(`entityType=EarningRule&entityId=${rule.id}`)).items.map((e: any) => e.summary)).toEqual([
      "Status changed from Draft to Active",
      "EarningRule created",
    ]);
    expect((await audit("entityType=ProgramSettings")).items.map((e: any) => e.summary)).toEqual(["Changed expiryMonths"]);
  });

  it("records daily runs as whoever ran them", async () => {
    await api.as("user5").runJob();
    expect((await audit("entityType=DailyRun")).items.map((e: any) => [e.summary, e.actor])).toEqual([["DailyRun created", "user5"]]);
  });

  it("records changes made without a named actor as anonymous", async () => {
    const response = await t.app.server.inject({ method: "POST", url: "/api/categories", payload: { code: "TOYS", name: "Toys" } });
    expect(response.statusCode).toBe(201);
    expect((await audit("entityType=Category")).items.map((e: any) => e.actor)).toEqual(["anonymous"]);
  });
});

describe("problem details", () => {
  it.each([
    "/api/members/99999",
    "/api/purchases/99999",
    "/api/redemptions/99999",
    "/api/categories/99999",
    "/api/tiers/99999",
    "/api/earning-rules/99999",
    "/api/jobs/daily-runs/99999",
  ])("say an unknown record at %s was not found", async (url) => {
    expect(problem(await api.client.get(url), 404).detail).toMatch(/ 99999 was not found\.$/);
  });

  it.each([
    ["/api/purchases", '{"memberId":'],
    ["/api/members", "[1,2]"],
    ["/api/redemptions", '{"points":"many"}'],
    ["/api/purchases/quote", '{"purchaseDate":"2026-02-30"}'],
  ])("call an unreadable body at %s a bad request", async (url, body) => {
    problem(await api.client.raw("POST", url, body), 400);
  });

  it.each([
    "/api/members?status=Gone",
    "/api/members?minPoints=lots",
    "/api/purchases?from=2026-13-01",
    "/api/earning-rules?allCategories=maybe",
    "/api/members/1/ledger?type=Gift",
    "/api/audit?action=Moved",
  ])("call an unreadable query value at %s a bad request", async (url) => {
    problem(await api.client.get(url), 400);
  });

  it.each([
    ["/api/members?pageSize=0", "pageSize"],
    ["/api/purchases?page=0", "page"],
    ["/api/redemptions?pageSize=101", "pageSize"],
    ["/api/members?minPoints=-1", "minPoints"],
    ["/api/purchases?from=2026-03-10&to=2026-03-01", "to"],
    ["/api/jobs/daily-runs?from=1999-12-31", "from"],
    ["/api/audit?from=2026-03-10&to=2026-03-01", "to"],
  ])("name the field of an out of range filter at %s", async (url, field) => {
    expect(fieldErrors(problem(await api.client.get(url), 400), field)).not.toEqual([]);
  });

  it("give a broken rule a code and a message", async () => {
    const member = await api.member();
    const refused = problem(await api.postRedeem(member.id, 100), 422);
    expect([refused.code, refused.title, refused.status]).toEqual(["insufficient_points", "A business rule was broken.", 422]);
    expect(refused.detail).toBe(`Member ${member.number} has 0 points available; 100 points cannot be redeemed.`);
  });

  it("are given for unknown routes and ids that are not numbers", async () => {
    expect(problem(await api.client.get("/api/nothing"), 404).status).toBe(404);
    expect(problem(await api.client.get("/api/members/abc"), 404).detail).toBe("Resource /api/members/abc was not found.");
  });
});

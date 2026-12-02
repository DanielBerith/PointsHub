import { addDays, addMonths, addYears } from "../../../src/domain/common/dates.js";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { fieldErrors, ok, problem, uniqueCode } from "../support/client.js";
import { ruleRequest, StartTime, startApp, Today, type PointsApi, type TestApp } from "../support/harness.js";

let t: TestApp;
let api: PointsApi;

beforeEach(async () => {
  t = await startApp();
  api = t.api;
});
afterEach(() => t.close());

describe("categories", () => {
  it("are created, renamed and found by code or name", async () => {
    const code = uniqueCode("SHOES-");
    const response = await api.client.post("/api/categories", { code: code.toLowerCase(), name: "Shoes" });
    const category = ok(response, 201);
    expect(response.location).toBe(`/api/categories/${category.id}`);
    const renamed = ok(await api.client.put(`/api/categories/${category.id}`, { name: "Shoes and boots" }));
    expect([renamed.code, renamed.name, renamed.activeRules]).toEqual([code, "Shoes and boots", []]);
    expect((await api.page(`/api/categories?search=${code.slice(0, 10)}`)).items.map((c: any) => c.id)).toEqual([category.id]);
    expect((await api.page("/api/categories?search=boots")).totalCount).toBe(1);
    expect((await api.client.getOk(`/api/categories/${category.id}`)).id).toBe(category.id);
  });

  it("use a code once", async () => {
    const category = await api.category();
    const conflict = problem(await api.client.post("/api/categories", { code: category.code, name: "Again" }), 409);
    expect(conflict.detail).toBe(`Category code ${category.code} is already in use.`);
  });

  it("list their active rules", async () => {
    const category = await api.category();
    const active = await api.rule(ruleRequest(category.id));
    await api.rule(ruleRequest(category.id, { from: Today }), false);
    expect((await api.client.getOk(`/api/categories/${category.id}`)).activeRules).toEqual([active.code]);
  });

  it("that do not exist are not found", async () => {
    const missing = problem(await api.client.get("/api/categories/999"), 404);
    expect(missing.detail).toBe("Category 999 was not found.");
    problem(await api.client.put("/api/categories/999", { name: "Name" }), 404);
  });
});

describe("earning rules", () => {
  it("are drafted, changed, activated and retired", async () => {
    const category = await api.category();
    const draft = await api.rule(ruleRequest(category.id, { spendPerPoint: 2 }), false);
    expect([draft.status, draft.rate, draft.categoryCode]).toEqual(["Draft", "1 point per 2.00 x 1", category.code]);
    const changed = ok(
      await api.client.put(`/api/earning-rules/${draft.id}`, {
        name: "Double",
        categoryId: category.id,
        spendPerPoint: 1,
        multiplier: 2,
        validFrom: Today,
        validTo: addMonths(Today, 1),
      }),
    );
    expect([changed.name, changed.multiplier, changed.validTo, changed.rate]).toEqual(["Double", 2, addMonths(Today, 1), "1 point per 1.00 x 2"]);
    const active = ok(await api.client.post(`/api/earning-rules/${draft.id}/activate`));
    expect([active.status, active.activatedAt, active.allowedTransitions]).toEqual(["Active", StartTime.toISOString(), ["Retired"]]);
    const retired = ok(await api.client.post(`/api/earning-rules/${draft.id}/retire`));
    expect([retired.status, retired.retiredOn, retired.allowedTransitions]).toEqual(["Retired", Today, []]);
  });

  it("cannot change once active", async () => {
    const category = await api.category();
    const rule = await api.rule(ruleRequest(category.id));
    const refused = problem(
      await api.client.put(`/api/earning-rules/${rule.id}`, { name: "New", categoryId: category.id, spendPerPoint: 1, multiplier: 3, validFrom: Today }),
      422,
    );
    expect(refused.code).toBe("rule_not_draft");
  });

  it("are refused when they clash with an active rule", async () => {
    const category = await api.category();
    await api.rule(ruleRequest(category.id, { from: Today }));
    const clash = await api.rule(ruleRequest(category.id, { multiplier: 2, from: Today }), false);
    expect(problem(await api.client.post(`/api/earning-rules/${clash.id}/activate`), 422).code).toBe("rule_conflict");
  });

  it("change status out of order as a conflict", async () => {
    const category = await api.category();
    const draft = await api.rule(ruleRequest(category.id), false);
    const conflict = problem(await api.client.post(`/api/earning-rules/${draft.id}/retire`), 409);
    expect([conflict.code, conflict.detail]).toEqual(["invalid_status_transition", "Earning rule cannot move from Draft to Retired."]);
  });

  it("need a known category and a code of their own", async () => {
    problem(await api.client.post("/api/earning-rules", ruleRequest(99_999)), 404);
    const category = await api.category();
    const rule = await api.rule(ruleRequest(category.id), false);
    problem(await api.client.post("/api/earning-rules", { ...ruleRequest(category.id), code: rule.code }), 409);
  });

  it("are filtered by category, status and the date they apply on", async () => {
    const category = await api.category();
    const old = await api.rule(ruleRequest(category.id, { from: addMonths(Today, -3) }));
    const draft = await api.rule(ruleRequest(category.id, { multiplier: 2, from: addMonths(Today, 1) }), false);
    const limited = await api.rule(ruleRequest(category.id, { multiplier: 3, from: addDays(Today, -10), to: addDays(Today, -1) }), false);
    const ids = async (query: string) => (await api.page(`/api/earning-rules?categoryId=${category.id}${query}`)).items.map((r: any) => r.id);
    expect(await ids("")).toEqual([draft.id, limited.id, old.id]);
    expect(await ids("&status=Draft")).toEqual([draft.id, limited.id]);
    expect(await ids(`&appliesOn=${Today}`)).toEqual([old.id]);
    expect(await ids(`&appliesOn=${addMonths(Today, -4)}`)).toEqual([]);
    expect((await api.page(`/api/earning-rules?search=${old.code}`)).items.map((r: any) => r.id)).toEqual([old.id]);
  });

  it("for all categories are listed apart", async () => {
    const category = await api.category();
    await api.rule(ruleRequest(category.id));
    const general = await api.rule(ruleRequest(null, { from: addYears(Today, -5) }), false);
    const generalRules = (await api.page("/api/earning-rules?allCategories=true")).items;
    const categoryRules = (await api.page("/api/earning-rules?allCategories=false")).items;
    expect(generalRules.map((r: any) => r.id)).toEqual([general.id]);
    expect(general.categoryCode).toBeNull();
    expect(categoryRules.every((r: any) => r.categoryId !== null)).toBe(true);
    const both = problem(await api.client.get(`/api/earning-rules?allCategories=true&categoryId=${category.id}`), 400);
    expect(fieldErrors(both, "allCategories")).toHaveLength(1);
  });

  it("report invalid terms as field errors", async () => {
    const invalid = problem(
      await api.client.post("/api/earning-rules", {
        code: "R 1",
        name: "",
        categoryId: null,
        spendPerPoint: 0,
        multiplier: 11,
        validFrom: Today,
        validTo: addDays(Today, -1),
      }),
      400,
    );
    expect(fieldErrors(invalid, "spendPerPoint")).toEqual(["Must be at least 0.01."]);
    expect(fieldErrors(invalid, "multiplier")).toEqual(["Must be at most 10."]);
    expect(fieldErrors(invalid, "code")).toHaveLength(1);
    expect(fieldErrors(invalid, "name")).toHaveLength(1);
    const range = problem(await api.client.post("/api/earning-rules", { ...ruleRequest(null), validFrom: Today, validTo: addDays(Today, -1) }), 400);
    expect(fieldErrors(range, "validTo")).toEqual(["Must be on or after validFrom."]);
  });
});

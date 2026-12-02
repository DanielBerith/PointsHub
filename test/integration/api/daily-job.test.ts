import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { addDays, addYears, atTime, type DateOnly } from "../../../src/domain/common/dates.js";
import type { PointsExpiring, TierChanged } from "../../../src/domain/points/points-events.js";
import { createDailyPointsJob } from "../../../src/infrastructure/jobs/daily-points-job.js";
import { ok, problem } from "../support/client.js";
import { StartTime, startApp, Today, type PointsApi, type TestApp } from "../support/harness.js";

let t: TestApp;
let api: PointsApi;

beforeEach(async () => {
  t = await startApp();
  api = t.api;
});
afterEach(() => t.close());

function moveTo(date: DateOnly): void {
  t.clock.set(atTime(date, 9));
}

describe("the daily job", () => {
  it("expires points twelve months after they were earned", async () => {
    const category = await api.earningCategory();
    const member = await api.member();
    await api.purchase(member.id, addDays(Today, -10), [category, 300]);
    await api.purchase(member.id, Today, [category, 200]);
    await api.redeem(member.id, 100);
    const expiry = addYears(addDays(Today, -10), 1);
    moveTo(addDays(expiry, -1));
    expect((await api.runJob()).pointsExpired).toBe(0);
    moveTo(expiry);
    const run = await api.runJob();
    expect([run.lotsExpired, run.pointsExpired, run.membersWithExpiry]).toEqual([1, 200, 1]);
    expect((await api.getMember(member.id)).availablePoints).toBe(200);
    const expired = (await api.page(`/api/members/${member.id}/ledger?type=Expired`)).items;
    expect(expired.map((e: any) => [e.points, e.balanceAfter, e.occurredOn])).toEqual([[-200, 200, expiry]]);
    expect((await api.runJob()).pointsExpired).toBe(0);
  });

  it("gives notice once when points come within the notice period", async () => {
    const category = await api.earningCategory();
    const member = await api.member();
    await api.purchase(member.id, Today, [category, 300]);
    const expiry = addYears(Today, 1);
    moveTo(addDays(expiry, -31));
    expect((await api.runJob()).noticesGiven).toBe(0);
    moveTo(addDays(expiry, -30));
    const run = await api.runJob();
    moveTo(addDays(expiry, -29));
    const next = await api.runJob();
    expect([run.noticesGiven, run.pointsNoticed, next.noticesGiven]).toEqual([1, 300, 0]);
    expect(run.changes).toEqual([
      { memberId: member.id, memberNumber: member.number, lotsExpired: 0, pointsExpired: 0, notices: [{ expiresOn: expiry, points: 300 }], tierFrom: null, tierTo: null, isUpgrade: null },
    ]);
    const notices = t.events.received<PointsExpiring>("PointsExpiring");
    expect(notices.map((e) => [e.memberId, e.points, e.expiresOn])).toEqual([[member.id, 300, expiry]]);
    expect((await api.page(`/api/members/${member.id}/lots`)).items.map((l: any) => l.noticeSentOn)).toEqual([addDays(expiry, -30)]);
  });

  it("moves members down a tier as their points age out of the last twelve months", async () => {
    await api.tier("SILVER", 1_000);
    const category = await api.earningCategory();
    const member = await api.member();
    await api.purchase(member.id, addDays(Today, -60), [category, 700]);
    await api.purchase(member.id, Today, [category, 400]);
    expect((await api.getMember(member.id)).tierCode).toBe("SILVER");
    const aged = addYears(addDays(Today, -60), 1);
    moveTo(addDays(aged, -1));
    expect((await api.runJob()).downgrades).toBe(0);
    moveTo(aged);
    const run = await api.runJob();
    expect([run.downgrades, run.upgrades]).toEqual([1, 0]);
    expect(run.changes.map((c: any) => [c.memberId, c.tierFrom, c.tierTo, c.isUpgrade])).toEqual([[member.id, "SILVER", "MEMBER", false]]);
    const read = await api.getMember(member.id);
    expect([read.tierCode, read.earnedLast12Months, read.pointsToNextTier]).toEqual(["MEMBER", 400, 600]);
    expect(t.events.received<TierChanged>("TierChanged").map((e) => e.isUpgrade)).toEqual([true, false]);
  });

  it("is not needed to keep points past their date from being spent", async () => {
    const category = await api.earningCategory();
    const member = await api.member();
    await api.purchase(member.id, addDays(Today, -10), [category, 300]);
    await api.purchase(member.id, Today, [category, 150]);
    moveTo(addYears(addDays(Today, -10), 1));
    expect(problem(await api.postRedeem(member.id, 400), 422).detail).toBe(`Member ${member.number} has 150 points available; 400 points cannot be redeemed.`);
    await api.redeem(member.id, 150);
    const ledger = (await api.page(`/api/members/${member.id}/ledger`)).items;
    expect(ledger.map((e: any) => e.type)).toEqual(["Redeemed", "Expired", "Earned", "Earned"]);
  });

  it("lets a later return write off points that expired", async () => {
    const category = await api.earningCategory();
    const member = await api.member();
    const purchase = await api.purchase(member.id, Today, [category, 300]);
    await api.redeem(member.id, 100);
    const later = addDays(addYears(Today, 1), 3);
    moveTo(later);
    await api.runJob();
    const result = await api.return(purchase.id, later);
    const r = result.return;
    expect([r.pointsReversed, r.pointsFromPurchase, r.pointsWrittenOff, r.pointsFromOtherPoints, r.pointsOwed]).toEqual([300, 0, 200, 0, 100]);
    expect(result.outcome).toContain("200 points that had already expired");
  });

  it("leaves closed members alone and still expires the points of suspended ones", async () => {
    const category = await api.earningCategory();
    const suspended = await api.member();
    const closed = await api.member();
    await api.purchase(suspended.id, Today, [category, 100]);
    ok(await api.client.post(`/api/members/${suspended.id}/suspend`));
    ok(await api.client.post(`/api/members/${closed.id}/close`));
    moveTo(addYears(Today, 1));
    const run = await api.runJob();
    expect([run.membersChecked, run.pointsExpired]).toEqual([1, 100]);
    const read = await api.getMember(suspended.id);
    expect([read.availablePoints, read.status]).toEqual([0, "Suspended"]);
  });

  it("records who ran it, and its runs can be listed", async () => {
    const first = await api.runJob();
    moveTo(addDays(Today, 1));
    const second = await api.as("user9").runJob();
    const ids = async (query: string) => (await api.page(`/api/jobs/daily-runs${query}`)).items.map((r: any) => r.id);
    expect(await ids("")).toEqual([second.id, first.id]);
    expect([second.runBy, second.runDate]).toEqual(["user9", addDays(Today, 1)]);
    expect(await ids(`?from=${addDays(Today, 1)}`)).toEqual([second.id]);
    expect(await ids("?hasChanges=false")).toEqual([second.id, first.id]);
    expect(await ids("?hasChanges=true")).toEqual([]);
    expect((await api.client.getOk(`/api/jobs/daily-runs/${first.id}`)).summary).toBe(first.summary);
    expect(first.summary).toBe("2026-03-16: 0 members checked; 0 points expired from 0 lots of 0 members; 0 expiry notices for 0 points; 0 tier upgrades and 0 downgrades.");
    expect([first.startedAt, first.completedAt]).toEqual([StartTime.toISOString(), StartTime.toISOString()]);
  });
});

describe("the scheduled job", () => {
  it("runs on start-up and then daily at the set time", async () => {
    const job = createDailyPointsJob({ dailyJob: t.app.services.dailyJob, clock: t.clock, runAtMinutes: 120 });
    job.start();
    await t.clock.advance(0);
    const startUp = (await api.page("/api/jobs/daily-runs")).items;
    expect(startUp.map((r: any) => [r.runDate, r.runBy])).toEqual([[Today, "system"]]);
    await t.clock.advance(16 * 3_600_000);
    expect((await api.page("/api/jobs/daily-runs")).totalCount).toBe(1);
    await t.clock.advance(3_600_000);
    const runs = (await api.page("/api/jobs/daily-runs")).items;
    expect(runs.map((r: any) => [r.runDate, r.startedAt])).toEqual([
      [addDays(Today, 1), "2026-03-17T02:00:00.000Z"],
      [Today, StartTime.toISOString()],
    ]);
    job.stop();
    expect(t.clock.pendingTimers).toBe(0);
  });

  it("does not run again on a day that already had a run", async () => {
    await api.runJob();
    const job = createDailyPointsJob({ dailyJob: t.app.services.dailyJob, clock: t.clock, runAtMinutes: 120 });
    job.start();
    await t.clock.advance(0);
    expect((await api.page("/api/jobs/daily-runs")).totalCount).toBe(1);
    job.stop();
  });
});

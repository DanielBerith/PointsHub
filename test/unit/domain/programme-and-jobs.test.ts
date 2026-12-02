import { describe, expect, it } from "vitest";
import { addDays, addMonths, addYears } from "../../../src/domain/common/dates.js";
import { DailyMaintenance, DailySchedule } from "../../../src/domain/jobs/daily-maintenance.js";
import { DailyRun, hasChanges, type MemberDailyResult } from "../../../src/domain/jobs/daily-run.js";
import { Redemption } from "../../../src/domain/redemptions/redemption.js";
import { ProgramSettings, type SettingsTerms } from "../../../src/domain/settings/program-settings.js";
import { accountWith, codeOf, member, Now, ruleError, settings, tiers, Today } from "../support/test-data.js";

function terms(expiryMonths: number, expiryNoticeDays: number, minimumRedemption: number, redemptionStep: number, claimWindowDays: number): SettingsTerms {
  return { expiryMonths, expiryNoticeDays, minimumRedemption, redemptionStep, claimWindowDays };
}

describe("programme settings", () => {
  it("default to a year to use points with a month of notice", () => {
    expect(settings().terms).toEqual(terms(12, 30, 100, 10, 90));
  });

  it.each([
    [0, 30, 100, 10, 20],
    [61, 30, 100, 10, 20],
    [12, -1, 100, 10, 20],
    [12, 91, 100, 10, 20],
    [12, 30, 0, 10, 20],
    [12, 30, 100, 0, 20],
    [12, 30, 100, 10, -1],
    [12, 30, 100, 10, 366],
    [12.5, 30, 100, 10, 20],
  ])("refuse values out of range: %d, %d, %d, %d, %d", (...values) => {
    expect(codeOf(() => ProgramSettings.of(terms(...values)))).toBe("out_of_range");
  });

  it("need the minimum redemption to be a whole number of steps", () => {
    const error = ruleError(() => ProgramSettings.of(terms(12, 30, 105, 10, 90)));
    expect(error.code).toBe("minimum_not_in_steps");
    expect(error.message).toBe("The minimum redemption of 105 points is not a multiple of the redemption step of 10 points.");
    expect(ProgramSettings.of(terms(12, 30, 150, 50, 90)).minimumRedemption).toBe(150);
  });

  it.each([
    [1, 28, false],
    [1, 27, true],
    [3, 83, true],
    [3, 84, false],
  ])("end the claim window before points could expire: %d months, %d days", (months, window, allowed) => {
    const create = () => ProgramSettings.of(terms(months, 10, 100, 10, window));
    if (allowed) {
      expect(create().claimWindowDays).toBe(window);
    } else {
      expect(codeOf(create)).toBe("claim_window_too_long");
    }
  });

  it("keep their old values when an update is refused", () => {
    const current = settings();
    expect(codeOf(() => current.update(terms(12, 30, 105, 10, 90)))).toBe("minimum_not_in_steps");
    current.update(terms(6, 14, 200, 50, 30));
    expect(current.terms).toEqual(terms(6, 14, 200, 50, 30));
  });

  it.each([
    ["2026-03-16", "2027-03-16"],
    ["2024-02-29", "2025-02-28"],
    ["2026-01-31", "2027-01-31"],
  ])("expire points earned on %s on %s", (earned, expires) => {
    expect(settings().expiryFor(earned)).toBe(expires);
  });

  it("allow a purchase from the last day of the claim window up to today", () => {
    const current = settings();
    current.ensureClaimable(Today, Today);
    current.ensureClaimable(addDays(Today, -90), Today);
    expect(current.oldestClaimableDate(Today)).toBe(addDays(Today, -90));
    expect(ruleError(() => current.ensureClaimable(addDays(Today, -91), Today)).message).toBe(
      "Purchases can be recorded up to 90 days after they are made; this one was made on 2025-12-15.",
    );
    expect(codeOf(() => current.ensureClaimable(addDays(Today, 1), Today))).toBe("purchase_in_future");
  });

  it.each([
    [90, "redemption_below_minimum"],
    [105, "redemption_not_in_steps"],
    [1_001, "redemption_not_in_steps"],
  ])("refuse a redemption of %d points: %s", (points, code) => {
    expect(codeOf(() => settings().ensureRedeemable(points))).toBe(code);
  });

  it.each([100, 110, 5_000])("allow a redemption of %d points", (points) => {
    expect(() => settings().ensureRedeemable(points)).not.toThrow();
  });
});

describe("redemptions", () => {
  it("record the lots they used and the balance after", () => {
    const { member: owner, account } = accountWith(["2026-01-05", 120], ["2026-02-05", 500]);
    const redemption = Redemption.redeem(
      owner,
      account,
      settings(),
      { points: 200, description: " Reward: Sample Gift 1 ", reference: " till-7 ", today: Today, recordedBy: "user2" },
      Now,
    );
    const s = redemption.state;
    expect([s.points, s.description, s.reference, s.balanceAfter, s.recordedBy, s.redeemedOn]).toEqual([200, "Reward: Sample Gift 1", "TILL-7", 420, "user2", Today]);
    expect(s.allocations.map((a) => [a.lotId, a.points])).toEqual([
      [1, 120],
      [2, 80],
    ]);
    expect(account.entries.at(-1)!.state.description).toBe("Redeemed: Reward: Sample Gift 1");
  });

  it.each([
    [50, "redemption_below_minimum"],
    [155, "redemption_not_in_steps"],
    [700, "insufficient_points"],
  ])("are limited by the programme and the balance: %d gives %s", (points, code) => {
    const { member: owner, account } = accountWith(["2026-01-05", 620]);
    const redeem = () => Redemption.redeem(owner, account, settings(), { points, description: "Gift", reference: null, today: Today, recordedBy: "user2" }, Now);
    expect(codeOf(redeem)).toBe(code);
    expect(owner.availablePoints).toBe(620);
  });

  it("need a description and an active member", () => {
    const { member: owner, account } = accountWith(["2026-01-05", 620]);
    const redeem = (description: string) =>
      Redemption.redeem(owner, account, settings(), { points: 100, description, reference: null, today: Today, recordedBy: "user2" }, Now);
    expect(codeOf(() => redeem(" "))).toBe("required");
    owner.suspend(null, Today);
    expect(codeOf(() => redeem("Gift"))).toBe("member_suspended");
  });
});

describe("the daily work for one member", () => {
  it("expires, gives notice and then settles the tier", () => {
    const { member: owner, account } = accountWith([addYears(Today, -1), 400], [addDays(addYears(Today, -1), 20), 300], [addMonths(Today, -2), 1_200]);
    const result = DailyMaintenance.apply(owner, account, 1_500, tiers(), settings(), Today, Now);
    expect([result.lotsExpired, result.pointsExpired]).toEqual([1, 400]);
    expect(result.notices).toEqual([{ expiresOn: addDays(Today, 20), points: 300 }]);
    expect([result.tierFrom, result.tierTo, result.isUpgrade]).toEqual(["MEMBER", "SILVER", true]);
    expect([owner.availablePoints, owner.tierCode]).toEqual([1_500, "SILVER"]);
    expect(hasChanges(result)).toBe(true);
  });

  it("only settles the tier without an account", () => {
    const result = DailyMaintenance.apply(member(), null, 0, tiers(), settings(), Today, Now);
    expect(result).toEqual({ memberId: 1, memberNumber: "M-0001", lotsExpired: 0, pointsExpired: 0, notices: [], tierFrom: null, tierTo: null, isUpgrade: null });
    expect(hasChanges(result)).toBe(false);
  });

  it("is not done for a closed membership", () => {
    const closed = member();
    closed.close(null, Today);
    expect(() => DailyMaintenance.apply(closed, null, 0, tiers(), settings(), Today, Now)).toThrow("A closed membership is not maintained.");
  });
});

describe("a daily run", () => {
  const result = (memberId: number, changes: Partial<MemberDailyResult> = {}): MemberDailyResult => ({
    memberId,
    memberNumber: `M-000${memberId}`,
    lotsExpired: 0,
    pointsExpired: 0,
    notices: [],
    tierFrom: null,
    tierTo: null,
    isUpgrade: null,
    ...changes,
  });

  it("adds up the changes and keeps only members with changes", () => {
    const run = DailyRun.start(Today, "system", Now);
    run.add(result(1, { lotsExpired: 2, pointsExpired: 300, notices: [{ expiresOn: addDays(Today, 5), points: 40 }], tierFrom: "GOLD", tierTo: "SILVER", isUpgrade: false }));
    run.add(result(2));
    run.add(result(3, { tierFrom: "MEMBER", tierTo: "SILVER", isUpgrade: true }));
    run.complete(new Date(Now.getTime() + 2_000));
    const s = run.state;
    expect([s.membersChecked, s.lotsExpired, s.pointsExpired, s.membersWithExpiry, s.noticesGiven, s.pointsNoticed, s.upgrades, s.downgrades]).toEqual([
      3, 2, 300, 1, 1, 40, 1, 1,
    ]);
    expect(s.changes.map((c) => c.memberNumber)).toEqual(["M-0001", "M-0003"]);
    expect(s.summary).toBe("2026-03-16: 3 members checked; 300 points expired from 2 lots of 1 member; 1 expiry notice for 40 points; 1 tier upgrade and 1 downgrade.");
    expect(() => run.add(result(4))).toThrow("The run has already completed.");
  });

  it("sums up a run with nothing to do", () => {
    const run = DailyRun.start(Today, "system", Now);
    run.add(result(1));
    run.complete(Now);
    expect(run.state.summary).toBe("2026-03-16: 1 member checked; 0 points expired from 0 lots of 0 members; 0 expiry notices for 0 points; 0 tier upgrades and 0 downgrades.");
  });

  it.each([
    ["2026-03-16T01:00:00Z", 120, 1],
    ["2026-03-16T02:00:00Z", 120, 24],
    ["2026-03-16T09:00:00Z", 120, 17],
    ["2026-03-16T23:30:00Z", 0, 0.5],
  ])("is next due at the set time today or tomorrow: from %s", (now, runAt, hours) => {
    expect(DailySchedule.delayUntilNext(new Date(now), runAt)).toBe(hours * 3_600_000);
  });
});

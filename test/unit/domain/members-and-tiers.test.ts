import { describe, expect, it } from "vitest";
import { addDays } from "../../../src/domain/common/dates.js";
import { InvalidStatusTransitionError } from "../../../src/domain/common/errors.js";
import { Member } from "../../../src/domain/members/member.js";
import type { TierChanged } from "../../../src/domain/points/points-events.js";
import { TierLadder, TierLevel } from "../../../src/domain/tiers/tier-level.js";
import { codeOf, member, Now, ruleError, tier, tiers, Today } from "../support/test-data.js";

describe("a member", () => {
  it("starts active in the base tier with no points", () => {
    const created = Member.create(" m-0001 ", " Member 001 ", Today, tiers()[0]!, Now);
    expect([created.number, created.name, created.status, created.tierCode, created.state.tierSince]).toEqual(["M-0001", "Member 001", "Active", "MEMBER", Today]);
    expect([created.availablePoints, created.owedPoints]).toEqual([0, 0]);
    expect(() => Member.create("M-1", "Member 001", Today, tiers()[1]!, Now)).toThrow("A new member starts in the base tier.");
  });

  it("can be suspended, reactivated and closed", () => {
    const m = member();
    m.suspend(" Card reported lost ", Today);
    expect([m.status, m.state.statusReason, m.state.statusChangedOn]).toEqual(["Suspended", "Card reported lost", Today]);
    expect(m.allowedTransitions).toEqual(["Active", "Closed"]);
    m.reactivate(addDays(Today, 1));
    expect([m.status, m.state.statusReason]).toEqual(["Active", null]);
    m.close("Moved away", addDays(Today, 2));
    expect([m.status, m.state.statusChangedOn]).toEqual(["Closed", addDays(Today, 2)]);
    expect(m.allowedTransitions).toEqual([]);
  });

  it("refuses invalid status changes", () => {
    const m = member();
    expect(() => m.reactivate(Today)).toThrow(InvalidStatusTransitionError);
    m.close(null, Today);
    expect(() => m.reactivate(Today)).toThrow("Member cannot move from Closed to Active.");
    expect(() => m.suspend(null, Today)).toThrow(InvalidStatusTransitionError);
  });

  it("can only earn and redeem while active", () => {
    const m = member();
    m.ensureActive("earn points");
    m.suspend(null, Today);
    expect(ruleError(() => m.ensureActive("earn points")).message).toBe("Member M-0001 is suspended and cannot earn points.");
    m.close(null, Today);
    expect(codeOf(() => m.ensureActive("redeem points"))).toBe("member_closed");
  });

  it("raises TierChanged as an upgrade when moving up", () => {
    const m = member();
    const ladder = tiers();
    expect(m.moveToTier(ladder[2]!, 2_600, ladder, Today, Now)).toEqual({ from: "MEMBER", to: "GOLD", isUpgrade: true });
    expect([m.tierCode, m.tierId, m.state.tierSince]).toEqual(["GOLD", 3, Today]);
    expect(m.dequeueEvents()).toEqual([
      { type: "TierChanged", occurredAt: Now, memberId: 1, memberNumber: "M-0001", fromTier: "MEMBER", toTier: "GOLD", earnedLast12Months: 2_600, isUpgrade: true },
    ]);
  });

  it("moves down as a downgrade, and staying put changes nothing", () => {
    const m = member();
    const ladder = tiers();
    m.moveToTier(ladder[2]!, 3_000, ladder, Today, Now);
    m.clearEvents();
    expect(m.moveToTier(ladder[2]!, 2_800, ladder, Today, Now)).toBeNull();
    expect(m.hasEvents).toBe(false);
    expect(m.moveToTier(TierLadder.tierFor(900, ladder), 900, ladder, addDays(Today, 1), Now)).toEqual({ from: "GOLD", to: "MEMBER", isUpgrade: false });
    expect((m.dequeueEvents()[0] as TierChanged).isUpgrade).toBe(false);
  });

  it("is reassigned without announcing a tier change once closed", () => {
    const m = member();
    const ladder = tiers();
    expect(() => m.reassignClosed(ladder[1]!, Today)).toThrow("Only a closed membership is reassigned without a tier change.");
    m.close(null, Today);
    m.reassignClosed(ladder[1]!, Today);
    expect(m.tierCode).toBe("SILVER");
    expect(m.hasEvents).toBe(false);
  });

  it("raises PointsExpiring when given notice", () => {
    const m = member();
    m.noticeExpiring(250, addDays(Today, 20), Now);
    expect(m.dequeueEvents()).toEqual([{ type: "PointsExpiring", occurredAt: Now, memberId: 1, memberNumber: "M-0001", points: 250, expiresOn: addDays(Today, 20) }]);
  });

  it.each([
    ["", "Member", "required"],
    ["M 1", "Member", "invalid_code"],
    ["M-1", "", "required"],
    ["M-1", "x".repeat(101), "too_long"],
  ])("checks the number %j and name", (number, name, code) => {
    expect(codeOf(() => Member.create(number, name, Today, tiers()[0]!, Now))).toBe(code);
  });

  it("can be renamed and keeps a short reason", () => {
    const m = member();
    m.rename("  Member 002 ");
    expect(m.name).toBe("Member 002");
    expect(codeOf(() => m.suspend("x".repeat(301), Today))).toBe("too_long");
    expect(m.status).toBe("Active");
  });
});

describe("tiers", () => {
  it.each([
    [0, "MEMBER"],
    [999, "MEMBER"],
    [1_000, "SILVER"],
    [2_499, "SILVER"],
    [2_500, "GOLD"],
    [1_000_000, "GOLD"],
  ])("put %d points in the highest tier they reach: %s", (points, code) => {
    expect(TierLadder.tierFor(points, tiers()).code).toBe(code);
  });

  it.each([
    [0, "SILVER", 1_000],
    [1_200, "GOLD", 1_300],
    [2_500, null, 0],
  ])("give the lowest tier not yet reached from %d points", (points, next, needed) => {
    const result = TierLadder.nextTier(points, tiers());
    expect([result.next?.code ?? null, result.pointsNeeded]).toEqual([next, needed]);
  });

  it("have exactly one starting at zero", () => {
    expect(codeOf(() => TierLadder.validate([tier(1, "SILVER", 1_000)]))).toBe("base_tier_required");
    expect(codeOf(() => TierLadder.validate([tier(1, "A", 0), tier(2, "B", 0)]))).toBe("base_tier_required");
    TierLadder.validate(tiers());
    expect(() => TierLadder.tierFor(10, [tier(1, "SILVER", 1_000)])).toThrow("The programme has no base tier.");
  });

  it("cannot share a threshold", () => {
    const error = ruleError(() => TierLadder.validate([...tiers(), tier(4, "BRONZE", 1_000)]));
    expect(error.code).toBe("duplicate_threshold");
    expect(error.message).toBe("Tiers BRONZE and SILVER both start at 1,000 points.");
  });

  it("number at most ten", () => {
    const many = Array.from({ length: 11 }, (_, i) => tier(i + 1, `T${i}`, i * 100));
    expect(codeOf(() => TierLadder.validate(many))).toBe("too_many_tiers");
    TierLadder.validate(many.slice(0, 10));
  });

  it("have a code, a name and a threshold in range", () => {
    const gold = TierLevel.create(" gold ", " Gold ", 2_500);
    gold.change("Gold plus", 3_000);
    expect([gold.code, gold.name, gold.minPoints, gold.isBase]).toEqual(["GOLD", "Gold plus", 3_000, false]);
    expect(codeOf(() => gold.change("Gold", -1))).toBe("out_of_range");
    expect(codeOf(() => gold.change("Gold", 10.5))).toBe("out_of_range");
    expect(codeOf(() => gold.change(" ", 10))).toBe("required");
    expect([gold.name, gold.minPoints]).toEqual(["Gold plus", 3_000]);
    expect(codeOf(() => TierLevel.create("GOLD 1", "Gold", 10))).toBe("invalid_code");
  });
});

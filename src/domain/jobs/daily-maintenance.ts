import { addDays, dateOf, startOfDay, type DateOnly } from "../common/dates.js";
import type { Member } from "../members/member.js";
import type { PointsAccount } from "../points/points-account.js";
import type { ProgramSettings } from "../settings/program-settings.js";
import { TierLadder, type TierLevel } from "../tiers/tier-level.js";
import type { MemberDailyResult } from "./daily-run.js";

/** The daily job's work for one member, in order: expire, give notice, then settle the tier. */
export const DailyMaintenance = {
  apply(
    member: Member,
    account: PointsAccount | null,
    earnedLast12Months: number,
    tiers: readonly TierLevel[],
    settings: ProgramSettings,
    today: DateOnly,
    now: Date,
  ): MemberDailyResult {
    if (member.status === "Closed") {
      throw new Error("A closed membership is not maintained.");
    }
    const expired = account?.expireDue(today, now) ?? { lots: 0, points: 0 };
    const notices = account?.giveExpiryNotices(today, settings.expiryNoticeDays, now) ?? [];
    const move = member.moveToTier(TierLadder.tierFor(earnedLast12Months, tiers), earnedLast12Months, tiers, today, now);
    return {
      memberId: member.id,
      memberNumber: member.number,
      lotsExpired: expired.lots,
      pointsExpired: expired.points,
      notices,
      tierFrom: move?.from ?? null,
      tierTo: move?.to ?? null,
      isUpgrade: move?.isUpgrade ?? null,
    };
  },
};

export const DailySchedule = {
  /** Milliseconds from <now> to the next run at <runAtMinutes> after midnight UTC, today or tomorrow. */
  delayUntilNext(now: Date, runAtMinutes: number): number {
    const today = dateOf(now);
    const todayRun = startOfDay(today).getTime() + runAtMinutes * 60_000;
    const next = todayRun > now.getTime() ? todayRun : startOfDay(addDays(today, 1)).getTime() + runAtMinutes * 60_000;
    return next - now.getTime();
  },
};

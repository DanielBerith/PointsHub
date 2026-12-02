import { dateOf, type DateOnly } from "../../domain/common/dates.js";
import type { Member, TierMove } from "../../domain/members/member.js";
import { PointsAccount } from "../../domain/points/points-account.js";
import { EarningWindow } from "../../domain/points/points-lot.js";
import { TierLadder, type TierLevel } from "../../domain/tiers/tier-level.js";
import type { Transaction } from "../common/ports.js";
import type { Repositories } from "../repositories.js";

export type Tx = Transaction<Repositories>;

export function todayOf(tx: Tx): DateOnly {
  return dateOf(tx.now);
}

/**
 * The member's points account with every lot that has points left. Lots whose expiry date has come are expired first,
 * so points past their date are never spent even when the daily job has not run yet.
 */
export function accountFor(tx: Tx, member: Member): PointsAccount {
  const account = new PointsAccount(member, tx.lots.open(member.id));
  account.expireDue(todayOf(tx), tx.now);
  return account;
}

export function storeAccount(tx: Tx, account: PointsAccount): void {
  account.createdLots.forEach((lot) => tx.lots.add(lot));
  account.entries.forEach((entry) => tx.ledger.add(entry));
}

export function earnedLast12Months(tx: Tx, memberIds: readonly number[] | null): Map<number, number> {
  tx.save();
  return tx.lots.earnedAfter(EarningWindow.closedBefore(todayOf(tx)), memberIds);
}

/** Saves the changes so far, then moves the member to the tier their points now reach. A closed membership keeps its tier. */
export function settleTier(tx: Tx, member: Member): TierMove | null {
  tx.save();
  if (member.status === "Closed") {
    return null;
  }
  const earned = earnedLast12Months(tx, [member.id]).get(member.id) ?? 0;
  const tiers = tx.tiers.all();
  return member.moveToTier(TierLadder.tierFor(earned, tiers), earned, tiers, todayOf(tx), tx.now);
}

export function settleAllTiers(tx: Tx, tiers: readonly TierLevel[]): number {
  const earned = earnedLast12Months(tx, null);
  let moved = 0;
  for (const member of tx.members.notClosed()) {
    const points = earned.get(member.id) ?? 0;
    moved += member.moveToTier(TierLadder.tierFor(points, tiers), points, tiers, todayOf(tx), tx.now) ? 1 : 0;
  }
  return moved;
}

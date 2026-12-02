import { addDays, type DateOnly } from "../common/dates.js";
import { BusinessRuleError } from "../common/errors.js";
import { Money } from "../common/money.js";
import type { Member } from "../members/member.js";
import { LedgerEntry, type LedgerEntryType } from "./ledger-entry.js";
import { PointsLot } from "./points-lot.js";

export interface LotAllocation {
  lotId: number;
  earnedOn: DateOnly;
  expiresOn: DateOnly;
  points: number;
}

export interface ReversalResult {
  reversed: number;
  fromPurchase: number;
  writtenOff: number;
  fromOtherPoints: number;
  owed: number;
}

export const NoReversal: Readonly<ReversalResult> = { reversed: 0, fromPurchase: 0, writtenOff: 0, fromOtherPoints: 0, owed: 0 };

export interface ExpiryResult {
  lots: number;
  points: number;
}

export interface ExpiryNotice {
  expiresOn: DateOnly;
  points: number;
}

/**
 * A member's points: their open lots and the ledger entries each change writes. Points are always used oldest first,
 * by the date they were earned. The account keeps the member's balance in step with the lots, so it must be given
 * every lot of the member with points left.
 */
export class PointsAccount {
  readonly #member: Member;
  readonly #lots: PointsLot[];
  readonly #entries: LedgerEntry[] = [];
  readonly #created: PointsLot[] = [];

  constructor(member: Member, lots: Iterable<PointsLot>) {
    this.#member = member;
    this.#lots = [...new Set(lots)];
    if (this.#lots.some((l) => l.memberId !== member.id)) {
      throw new Error("Every lot must belong to the member.");
    }
    if (this.available !== member.availablePoints) {
      throw new Error(
        `Member ${member.number} has a balance of ${member.availablePoints} but the lots given hold ${this.available}; every open lot must be loaded.`,
      );
    }
  }

  get available(): number {
    return this.#lots.reduce((total, l) => total + l.remaining, 0);
  }

  get entries(): readonly LedgerEntry[] {
    return this.#entries;
  }

  get lots(): readonly PointsLot[] {
    return this.#lots;
  }

  get createdLots(): readonly PointsLot[] {
    return this.#created;
  }

  earn(points: number, purchaseId: number | null, earnedOn: DateOnly, expiresOn: DateOnly, reference: string, now: Date): PointsLot {
    this.#member.ensureActive("earn points");
    if (!Number.isInteger(points) || points <= 0) {
      throw new RangeError("Only purchases that earn points create a lot.");
    }
    const lot = PointsLot.create(this.#member.id, purchaseId, earnedOn, expiresOn, points, now);
    this.#lots.push(lot);
    this.#created.push(lot);
    const owed = this.#member.owedPoints;
    this.#record("Earned", points, owed, earnedOn, reference, `Earned on purchase ${reference}; usable until ${addDays(expiresOn, -1)}`, now);
    if (owed > 0) {
      const settled = Math.min(owed, points);
      lot.take(settled);
      this.#record("Settled", -settled, owed - settled, earnedOn, reference, `${Money.points(settled)} owed from returns settled from purchase ${reference}`, now);
    }
    return lot;
  }

  redeem(points: number, today: DateOnly, reference: string | null, description: string, now: Date): LotAllocation[] {
    this.#member.ensureActive("redeem points");
    if (!Number.isInteger(points) || points <= 0) {
      throw new RangeError("A redemption spends at least one point.");
    }
    if (points > this.available) {
      throw new BusinessRuleError(
        "insufficient_points",
        `Member ${this.#member.number} has ${Money.points(this.available)} available; ${Money.points(points)} cannot be redeemed.`,
      );
    }
    const allocations = this.#takeOldestFirst(points);
    this.#record("Redeemed", -points, this.#member.owedPoints, today, reference, description, now);
    return allocations;
  }

  /**
   * Takes back points earned on a returned purchase: from what is left of its own lot, then by writing off what of
   * that lot has expired, then from the member's other points, oldest first. The rest is owed and settled from the
   * next points earned. A closed membership owes nothing.
   */
  reverse(points: number, purchaseLot: PointsLot | undefined, today: DateOnly, reference: string, now: Date): ReversalResult {
    if (points <= 0) {
      return { ...NoReversal };
    }
    if (!purchaseLot) {
      throw new Error("Points can only be reversed from the lot they were earned in.");
    }
    if (purchaseLot.memberId !== this.#member.id) {
      throw new Error("The lot belongs to another member.");
    }
    if (!this.#lots.includes(purchaseLot)) {
      this.#lots.push(purchaseLot);
    }
    purchaseLot.markReversed(points);
    const fromPurchase = Math.min(points, purchaseLot.remaining);
    purchaseLot.take(fromPurchase);
    const writtenOff = purchaseLot.writeOffExpired(points - fromPurchase);
    const spent = points - fromPurchase - writtenOff;
    const closed = this.#member.status === "Closed";
    const fromOtherPoints = closed ? 0 : Math.min(spent, this.available);
    this.#takeOldestFirst(fromOtherPoints);
    const owed = closed ? 0 : spent - fromOtherPoints;
    const result: ReversalResult = { reversed: points, fromPurchase, writtenOff, fromOtherPoints, owed };
    const recovered = fromPurchase + fromOtherPoints;
    this.#record("Reversed", -recovered, this.#member.owedPoints + owed, today, reference, describeReversal(result, reference, closed), now);
    return result;
  }

  expireDue(today: DateOnly, now: Date): ExpiryResult {
    const due = this.#oldestFirst(this.#lots.filter((l) => l.remaining > 0 && l.expiresOn <= today));
    let total = 0;
    for (const lot of due) {
      const points = lot.expire();
      total += points;
      const usableUntil = addDays(lot.expiresOn, -1);
      this.#record("Expired", -points, this.#member.owedPoints, today, null, `${Money.points(points)} earned on ${lot.earnedOn} expired at the end of ${usableUntil}`, now);
    }
    return { lots: due.length, points: total };
  }

  giveExpiryNotices(today: DateOnly, noticeDays: number, now: Date): ExpiryNotice[] {
    if (noticeDays === 0) {
      return [];
    }
    const until = addDays(today, noticeDays);
    const groups = new Map<DateOnly, PointsLot[]>();
    for (const lot of this.#lots) {
      if (lot.remaining > 0 && lot.noticeSentOn === null && lot.expiresOn > today && lot.expiresOn <= until) {
        groups.set(lot.expiresOn, [...(groups.get(lot.expiresOn) ?? []), lot]);
      }
    }
    const notices: ExpiryNotice[] = [];
    for (const expiresOn of [...groups.keys()].sort()) {
      const lots = groups.get(expiresOn) ?? [];
      const points = lots.reduce((total, l) => total + l.remaining, 0);
      lots.forEach((l) => l.markNoticeSent(today));
      this.#member.noticeExpiring(points, expiresOn, now);
      notices.push({ expiresOn, points });
    }
    return notices;
  }

  forfeitAll(today: DateOnly, reason: string, now: Date): number {
    const total = this.available;
    const owed = this.#member.owedPoints;
    if (total === 0 && owed === 0) {
      return 0;
    }
    this.#takeOldestFirst(total);
    const description =
      owed === 0 ? `${Money.points(total)} forfeited: ${reason}` : `${Money.points(total)} forfeited and ${Money.points(owed)} owed written off: ${reason}`;
    this.#record("Forfeited", -total, 0, today, null, description, now);
    return total;
  }

  #oldestFirst(lots: PointsLot[]): PointsLot[] {
    const order = (lot: PointsLot) => (lot.isNew ? Number.MAX_SAFE_INTEGER : lot.id);
    return lots.sort((a, b) => (a.earnedOn < b.earnedOn ? -1 : a.earnedOn > b.earnedOn ? 1 : order(a) - order(b)));
  }

  #takeOldestFirst(points: number): LotAllocation[] {
    const allocations: LotAllocation[] = [];
    let left = points;
    for (const lot of this.#oldestFirst(this.#lots.filter((l) => l.remaining > 0))) {
      if (left === 0) {
        break;
      }
      const taken = Math.min(left, lot.remaining);
      lot.take(taken);
      left -= taken;
      allocations.push({ lotId: lot.id, earnedOn: lot.earnedOn, expiresOn: lot.expiresOn, points: taken });
    }
    return allocations;
  }

  #record(type: LedgerEntryType, points: number, owedAfter: number, occurredOn: DateOnly, reference: string | null, description: string, now: Date): void {
    this.#member.setBalance(this.available, owedAfter);
    this.#entries.push(
      LedgerEntry.create({
        memberId: this.#member.id,
        type,
        points: points === 0 ? 0 : points,
        balanceAfter: this.available,
        owedAfter,
        occurredOn,
        reference,
        description,
        recordedAt: now,
      }),
    );
  }
}

function describeReversal(result: ReversalResult, reference: string, closed: boolean): string {
  const parts: string[] = [];
  if (result.fromPurchase > 0) {
    parts.push(`${Money.points(result.fromPurchase)} unused from the purchase`);
  }
  if (result.writtenOff > 0) {
    parts.push(`${Money.points(result.writtenOff)} had already expired`);
  }
  if (result.fromOtherPoints > 0) {
    parts.push(`${Money.points(result.fromOtherPoints)} from other points`);
  }
  if (result.owed > 0) {
    parts.push(`${Money.points(result.owed)} already spent are owed`);
  }
  const spentWhileClosed = result.reversed - result.fromPurchase - result.writtenOff;
  if (closed && spentWhileClosed > 0) {
    parts.push(`${Money.points(spentWhileClosed)} already spent are not owed as the membership is closed`);
  }
  return `${Money.points(result.reversed)} reversed for a return on purchase ${reference}: ${parts.join("; ")}`;
}

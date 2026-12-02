import type { DateOnly } from "../../domain/common/dates.js";
import type { Member, MemberStatus } from "../../domain/members/member.js";
import { TierLadder } from "../../domain/tiers/tier-level.js";
import { earnedLast12Months, type Tx } from "../points/points-records.js";

export interface MemberDto {
  id: number;
  number: string;
  name: string;
  status: MemberStatus;
  allowedTransitions: MemberStatus[];
  statusReason: string | null;
  statusChangedOn: DateOnly | null;
  joinedOn: DateOnly;
  tierId: number;
  tierCode: string;
  tierName: string;
  tierSince: DateOnly;
  availablePoints: number;
  owedPoints: number;
  earnedLast12Months: number;
  nextTierCode: string | null;
  pointsToNextTier: number;
  nextExpiryOn: DateOnly | null;
  nextExpiryPoints: number;
  createdAt: Date;
}

export function memberDtos(tx: Tx, members: readonly Member[]): MemberDto[] {
  const ids = members.map((m) => m.id);
  const tiers = tx.tiers.all();
  const earned = earnedLast12Months(tx, ids);
  const nextExpiry = new Map<number, { expiresOn: DateOnly; points: number }>();
  for (const row of tx.lots.expiring(ids)) {
    if (!nextExpiry.has(row.memberId)) {
      nextExpiry.set(row.memberId, row);
    }
  }
  return members.map((m) => {
    const s = m.state;
    const points = earned.get(m.id) ?? 0;
    const next = m.status === "Closed" ? { next: null, pointsNeeded: 0 } : TierLadder.nextTier(points, tiers);
    const expiry = nextExpiry.get(m.id);
    return {
      id: m.id,
      number: m.number,
      name: s.name,
      status: s.status,
      allowedTransitions: m.allowedTransitions,
      statusReason: s.statusReason,
      statusChangedOn: s.statusChangedOn,
      joinedOn: m.joinedOn,
      tierId: s.tierId,
      tierCode: s.tierCode,
      tierName: tiers.find((t) => t.id === s.tierId)?.name ?? s.tierCode,
      tierSince: s.tierSince,
      availablePoints: s.availablePoints,
      owedPoints: s.owedPoints,
      earnedLast12Months: points,
      nextTierCode: next.next?.code ?? null,
      pointsToNextTier: next.pointsNeeded,
      nextExpiryOn: expiry?.expiresOn ?? null,
      nextExpiryPoints: expiry?.points ?? 0,
      createdAt: m.createdAt,
    };
  });
}

export function memberDto(tx: Tx, member: Member): MemberDto {
  return memberDtos(tx, [member])[0]!;
}

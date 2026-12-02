import { z } from "zod";
import type { DateOnly } from "../../domain/common/dates.js";
import { NotFoundError } from "../../domain/common/errors.js";
import { Member, MemberStatuses } from "../../domain/members/member.js";
import { LedgerEntry, LedgerEntryTypes, type LedgerEntryType } from "../../domain/points/ledger-entry.js";
import type { PointsLot } from "../../domain/points/points-lot.js";
import { ConflictError } from "../common/errors.js";
import { mapPage, type Paged } from "../common/paging.js";
import { checkDateRange, code, object, optionalText, pagingShape, parse, query, text } from "../common/validation.js";
import { Entities } from "../names.js";
import { accountFor, earnedLast12Months, storeAccount, todayOf, type Tx } from "../points/points-records.js";
import { found, type AppUnitOfWork } from "../repositories.js";
import { memberDto, memberDtos, type MemberDto } from "./member-views.js";

export const createMemberRequest = object({ number: code(Member.NumberMaxLength), name: text(Member.NameMaxLength) });
export const renameMemberRequest = object({ name: text(Member.NameMaxLength) });
export const memberStatusRequest = object({ reason: optionalText(Member.ReasonMaxLength) });

export const memberQuery = z.object({
  search: query.text(),
  status: query.oneOf(MemberStatuses),
  tierId: query.id(),
  minPoints: query.integer(0, 2_147_483_647),
  hasOwedPoints: query.boolean(),
  ...pagingShape,
});

export const ledgerQuery = z
  .object({
    type: query.oneOf(LedgerEntryTypes),
    from: query.date(),
    to: query.date(),
    reference: query.text(LedgerEntry.ReferenceMaxLength),
    ...pagingShape,
  })
  .superRefine((value, ctx) => checkDateRange(value.from, value.to, ctx, "to", "from"));

export const lotQuery = z.object({ open: query.boolean(), expiresBy: query.date(), ...pagingShape });

export interface ExpiringPointsDto {
  expiresOn: DateOnly;
  points: number;
}

export interface BalanceDto {
  memberId: number;
  number: string;
  tierCode: string;
  availablePoints: number;
  owedPoints: number;
  earnedLast12Months: number;
  totalEarned: number;
  totalRedeemed: number;
  totalExpired: number;
  totalReversed: number;
  totalSettled: number;
  totalForfeited: number;
  expiring: ExpiringPointsDto[];
}

export interface LedgerEntryDto {
  id: number;
  type: LedgerEntryType;
  points: number;
  balanceAfter: number;
  owedAfter: number;
  occurredOn: DateOnly;
  reference: string | null;
  description: string;
  recordedAt: Date;
}

export interface PointsLotDto {
  id: number;
  purchaseId: number | null;
  earnedOn: DateOnly;
  expiresOn: DateOnly;
  points: number;
  remaining: number;
  expiredPoints: number;
  reversedPoints: number;
  writtenOffPoints: number;
  noticeSentOn: DateOnly | null;
}

export interface CloseResultDto {
  member: MemberDto;
  pointsForfeited: number;
  owedPointsWrittenOff: number;
}

export const ClosedReason = "membership closed";

export class MemberService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<MemberDto> {
    const filter = parse(memberQuery, input);
    return this.#uow.read((tx) => {
      const page = tx.members.list(filter);
      return { ...page, items: memberDtos(tx, page.items) };
    });
  }

  get(id: number): MemberDto {
    return this.#uow.read((tx) => memberDto(tx, found(tx.members.get(id), Entities.member, id)));
  }

  create(actor: string, input: unknown): Promise<MemberDto> {
    const request = parse(createMemberRequest, input);
    return this.#uow.write(actor, (tx) => {
      const baseTier = tx.tiers.all().find((t) => t.isBase);
      if (!baseTier) {
        throw new Error("The programme has no base tier.");
      }
      const member = Member.create(request.number, request.name, todayOf(tx), baseTier, tx.now);
      if (tx.members.numberTaken(member.number)) {
        throw new ConflictError(`Member number ${member.number} is already in use.`);
      }
      tx.members.add(member);
      tx.save();
      return memberDto(tx, member);
    });
  }

  rename(actor: string, id: number, input: unknown): Promise<MemberDto> {
    const request = parse(renameMemberRequest, input);
    return this.#change(actor, id, (member) => member.rename(request.name));
  }

  /** Stops earning and redeeming until reactivated; the points keep running down to expiry. */
  suspend(actor: string, id: number, input: unknown): Promise<MemberDto> {
    const request = parse(memberStatusRequest, input);
    return this.#change(actor, id, (member, today) => member.suspend(request.reason, today));
  }

  reactivate(actor: string, id: number): Promise<MemberDto> {
    return this.#change(actor, id, (member, today) => member.reactivate(today));
  }

  /** Ends the membership for good: every point left is forfeited and anything owed is written off. */
  close(actor: string, id: number, input: unknown): Promise<CloseResultDto> {
    const request = parse(memberStatusRequest, input);
    return this.#uow.write(actor, (tx) => {
      const member = found(tx.members.get(id), Entities.member, id);
      const today = todayOf(tx);
      const account = accountFor(tx, member);
      const owed = member.owedPoints;
      member.close(request.reason, today);
      const reason = request.reason === null ? ClosedReason : `${ClosedReason} (${request.reason})`;
      const pointsForfeited = account.forfeitAll(today, reason, tx.now);
      storeAccount(tx, account);
      tx.save();
      return { member: memberDto(tx, member), pointsForfeited, owedPointsWrittenOff: owed };
    });
  }

  balance(id: number): BalanceDto {
    return this.#uow.read((tx) => {
      const member = found(tx.members.get(id), Entities.member, id);
      const totals = tx.ledger.totals(id);
      return {
        memberId: member.id,
        number: member.number,
        tierCode: member.tierCode,
        availablePoints: member.availablePoints,
        owedPoints: member.owedPoints,
        earnedLast12Months: earnedLast12Months(tx, [id]).get(id) ?? 0,
        totalEarned: totals.get("Earned") ?? 0,
        totalRedeemed: totals.get("Redeemed") ?? 0,
        totalExpired: totals.get("Expired") ?? 0,
        totalReversed: tx.lots.reversedTotal(id),
        totalSettled: totals.get("Settled") ?? 0,
        totalForfeited: totals.get("Forfeited") ?? 0,
        expiring: tx.lots.expiring([id]).map((e) => ({ expiresOn: e.expiresOn, points: e.points })),
      };
    });
  }

  ledger(id: number, input: unknown): Paged<LedgerEntryDto> {
    const filter = parse(ledgerQuery, input);
    return this.#uow.read((tx) => {
      ensureExists(tx, id);
      return mapPage(tx.ledger.list(id, filter), ledgerEntryDto);
    });
  }

  lots(id: number, input: unknown): Paged<PointsLotDto> {
    const filter = parse(lotQuery, input);
    return this.#uow.read((tx) => {
      ensureExists(tx, id);
      return mapPage(tx.lots.list(id, filter), lotDto);
    });
  }

  #change(actor: string, id: number, change: (member: Member, today: DateOnly) => void): Promise<MemberDto> {
    return this.#uow.write(actor, (tx) => {
      const member = found(tx.members.get(id), Entities.member, id);
      change(member, todayOf(tx));
      tx.save();
      return memberDto(tx, member);
    });
  }
}

function ensureExists(tx: Tx, id: number): void {
  if (!tx.members.exists(id)) {
    throw new NotFoundError(Entities.member, id);
  }
}

export function ledgerEntryDto(entry: LedgerEntry): LedgerEntryDto {
  const s = entry.state;
  return {
    id: entry.id,
    type: s.type,
    points: s.points,
    balanceAfter: s.balanceAfter,
    owedAfter: s.owedAfter,
    occurredOn: s.occurredOn,
    reference: s.reference,
    description: s.description,
    recordedAt: s.recordedAt,
  };
}

function lotDto(lot: PointsLot): PointsLotDto {
  const s = lot.state;
  return {
    id: lot.id,
    purchaseId: s.purchaseId,
    earnedOn: s.earnedOn,
    expiresOn: s.expiresOn,
    points: s.points,
    remaining: s.remaining,
    expiredPoints: s.expiredPoints,
    reversedPoints: s.reversedPoints,
    writtenOffPoints: s.writtenOffPoints,
    noticeSentOn: s.noticeSentOn,
  };
}

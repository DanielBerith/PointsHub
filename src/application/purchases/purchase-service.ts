import { z } from "zod";
import type { DateOnly } from "../../domain/common/dates.js";
import { NotFoundError } from "../../domain/common/errors.js";
import { Money } from "../../domain/common/money.js";
import { EarningCalculator, type SpendLine } from "../../domain/earning/earning-calculator.js";
import { Purchase, PurchaseStatuses, type PurchaseStatus } from "../../domain/purchases/purchase.js";
import { PurchaseReturn, type ReturnedLine } from "../../domain/purchases/purchase-line.js";
import { ConflictError } from "../common/errors.js";
import { mapPage, type Paged } from "../common/paging.js";
import {
  checkDateRange,
  code,
  date,
  id,
  integer,
  list,
  number,
  object,
  optionalDate,
  optionalText,
  pagingShape,
  parse,
  query,
} from "../common/validation.js";
import { Entities } from "../names.js";
import { accountFor, settleTier, storeAccount, todayOf, type Tx } from "../points/points-records.js";
import { found, type AppUnitOfWork } from "../repositories.js";
import { describeReturn } from "./return-outcome.js";

const amount = number({ min: 0, max: Money.MaxAmount, decimals: Money.Decimals });
const lines = list(object({ categoryId: id(), amount }), { min: 1, max: Purchase.MaxLines, minMessage: "Must have at least one line." });

export const createPurchaseRequest = object({ memberId: id(), reference: code(Purchase.ReferenceMaxLength), purchaseDate: date(), lines });
export const quoteRequest = object({ purchaseDate: optionalDate(), lines });

export const createReturnRequest = object({
  returnDate: date(),
  reason: optionalText(PurchaseReturn.ReasonMaxLength),
  lines: list(object({ lineNumber: integer(1, Purchase.MaxLines), amount }), { max: Purchase.MaxLines })
    .nullish()
    .transform((value) => value ?? null),
}).superRefine((value, ctx) => {
  const numbers = (value.lines ?? []).map((l) => l.lineNumber);
  if (new Set(numbers).size !== numbers.length) {
    ctx.addIssue({ code: "custom", message: "Must not repeat a line.", path: ["lines"] });
  }
});

export const purchaseQuery = z
  .object({
    memberId: query.id(),
    search: query.text(),
    from: query.date(),
    to: query.date(),
    status: query.oneOf(PurchaseStatuses),
    categoryId: query.id(),
    hasReturns: query.boolean(),
    ...pagingShape,
  })
  .superRefine((value, ctx) => checkDateRange(value.from, value.to, ctx, "to", "from"));

export interface PurchaseLineDto {
  lineNumber: number;
  categoryId: number;
  categoryCode: string;
  amount: number;
  returnedAmount: number;
  ruleCode: string | null;
  spendPerPoint: number | null;
  multiplier: number | null;
  points: number;
  reversedPoints: number;
  explanation: string;
}

export interface PurchaseReturnDto {
  id: number;
  returnDate: DateOnly;
  reason: string | null;
  amount: number;
  lines: ReturnedLine[];
  pointsReversed: number;
  pointsFromPurchase: number;
  pointsWrittenOff: number;
  pointsFromOtherPoints: number;
  pointsOwed: number;
  recordedBy: string;
  recordedAt: Date;
}

export interface PurchaseDto {
  id: number;
  memberId: number;
  memberNumber: string;
  reference: string;
  purchaseDate: DateOnly;
  status: PurchaseStatus;
  allowedTransitions: PurchaseStatus[];
  totalAmount: number;
  returnedAmount: number;
  pointsEarned: number;
  pointsReversed: number;
  netPoints: number;
  expiresOn: DateOnly;
  lines: PurchaseLineDto[];
  returns: PurchaseReturnDto[];
  recordedBy: string;
  createdAt: Date;
}

export interface ReturnResultDto {
  purchase: PurchaseDto;
  return: PurchaseReturnDto;
  availablePoints: number;
  owedPoints: number;
  tierCode: string;
  outcome: string;
}

export interface QuoteLineDto {
  lineNumber: number;
  categoryId: number;
  categoryCode: string;
  amount: number;
  ruleCode: string | null;
  points: number;
  explanation: string;
}

export interface QuoteDto {
  purchaseDate: DateOnly;
  lines: QuoteLineDto[];
  points: number;
  expiresOn: DateOnly;
}

export class PurchaseService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<PurchaseDto> {
    const filter = parse(purchaseQuery, input);
    return this.#uow.read((tx) => mapPage(tx.purchases.list(filter), purchaseDto));
  }

  get(id: number): PurchaseDto {
    return this.#uow.read((tx) => purchaseDto(found(tx.purchases.get(id), Entities.purchase, id)));
  }

  quote(input: unknown): QuoteDto {
    const request = parse(quoteRequest, input);
    return this.#uow.read((tx) => {
      const purchaseDate = request.purchaseDate ?? todayOf(tx);
      const { spend, codes } = spendLines(tx, request.lines);
      const earnings = EarningCalculator.calculate(spend, purchaseDate, tx.earningRules.applicable(), codes);
      return {
        purchaseDate,
        lines: earnings.map((e) => ({
          lineNumber: e.lineNumber,
          categoryId: e.categoryId,
          categoryCode: codes.get(e.categoryId) ?? "",
          amount: e.amount,
          ruleCode: e.rule?.code ?? null,
          points: e.points,
          explanation: e.explanation,
        })),
        points: earnings.reduce((total, e) => total + e.points, 0),
        expiresOn: tx.settings.get().expiryFor(purchaseDate),
      };
    });
  }

  record(actor: string, input: unknown): Promise<PurchaseDto> {
    const request = parse(createPurchaseRequest, input);
    return this.#uow.write(actor, (tx) => {
      const today = todayOf(tx);
      const member = found(tx.members.get(request.memberId), Entities.member, request.memberId);
      const settings = tx.settings.get();
      settings.ensureClaimable(request.purchaseDate, today);
      const { spend, codes } = spendLines(tx, request.lines);
      const earnings = EarningCalculator.calculate(spend, request.purchaseDate, tx.earningRules.applicable(), codes);
      const purchase = Purchase.record(
        member,
        {
          reference: request.reference,
          purchaseDate: request.purchaseDate,
          earnings,
          categoryCodes: codes,
          expiresOn: settings.expiryFor(request.purchaseDate),
          recordedBy: actor,
        },
        tx.now,
      );
      if (tx.purchases.referenceTaken(purchase.reference)) {
        throw new ConflictError(`Purchase reference ${purchase.reference} is already recorded.`);
      }
      tx.purchases.add(purchase);
      tx.save();
      const account = accountFor(tx, member);
      if (purchase.pointsEarned > 0) {
        account.earn(purchase.pointsEarned, purchase.id, request.purchaseDate, purchase.expiresOn, purchase.reference, tx.now);
      }
      storeAccount(tx, account);
      settleTier(tx, member);
      return purchaseDto(purchase);
    });
  }

  return(actor: string, id: number, input: unknown): Promise<ReturnResultDto> {
    const request = parse(createReturnRequest, input);
    return this.#uow.write(actor, (tx) => {
      const today = todayOf(tx);
      const purchase = found(tx.purchases.get(id), Entities.purchase, id);
      const member = found(tx.members.get(purchase.memberId), Entities.member, purchase.memberId);
      const purchaseReturn = purchase.recordReturn(request.lines, request.returnDate, request.reason, today, actor, tx.now);
      const lot = tx.lots.ofPurchase(purchase.id);
      const account = accountFor(tx, member);
      purchaseReturn.settle(account.reverse(purchaseReturn.pointsReversed, lot, today, purchase.reference, tx.now));
      storeAccount(tx, account);
      settleTier(tx, member);
      tx.save();
      return {
        purchase: purchaseDto(purchase),
        return: returnDto(purchaseReturn),
        availablePoints: member.availablePoints,
        owedPoints: member.owedPoints,
        tierCode: member.tierCode,
        outcome: describeReturn(purchase, purchaseReturn, member),
      };
    });
  }
}

function spendLines(tx: Tx, requested: readonly { categoryId: number; amount: number }[]): { spend: SpendLine[]; codes: Map<number, string> } {
  const spend = requested.map((l) => ({ categoryId: l.categoryId, amount: l.amount }));
  const ids = [...new Set(spend.map((l) => l.categoryId))];
  const codes = tx.categories.codes(ids);
  const missing = ids.find((categoryId) => !codes.has(categoryId));
  if (missing !== undefined) {
    throw new NotFoundError(Entities.category, missing);
  }
  return { spend, codes };
}

function returnDto(purchaseReturn: PurchaseReturn): PurchaseReturnDto {
  const s = purchaseReturn.state;
  return {
    id: purchaseReturn.id,
    returnDate: s.returnDate,
    reason: s.reason,
    amount: s.amount,
    lines: s.lines.map((l) => ({ ...l })),
    pointsReversed: s.pointsReversed,
    pointsFromPurchase: s.pointsFromPurchase,
    pointsWrittenOff: s.pointsWrittenOff,
    pointsFromOtherPoints: s.pointsFromOtherPoints,
    pointsOwed: s.pointsOwed,
    recordedBy: s.recordedBy,
    recordedAt: s.recordedAt,
  };
}

function purchaseDto(purchase: Purchase): PurchaseDto {
  const s = purchase.state;
  return {
    id: purchase.id,
    memberId: s.memberId,
    memberNumber: s.memberNumber,
    reference: s.reference,
    purchaseDate: s.purchaseDate,
    status: s.status,
    allowedTransitions: purchase.allowedTransitions,
    totalAmount: s.totalAmount,
    returnedAmount: s.returnedAmount,
    pointsEarned: s.pointsEarned,
    pointsReversed: s.pointsReversed,
    netPoints: purchase.netPoints,
    expiresOn: s.expiresOn,
    lines: [...purchase.lines]
      .sort((a, b) => a.lineNumber - b.lineNumber)
      .map((l) => ({
        lineNumber: l.lineNumber,
        categoryId: l.state.categoryId,
        categoryCode: l.state.categoryCode,
        amount: l.amount,
        returnedAmount: l.returnedAmount,
        ruleCode: l.state.ruleCode,
        spendPerPoint: l.state.spendPerPoint,
        multiplier: l.state.multiplier,
        points: l.points,
        reversedPoints: l.reversedPoints,
        explanation: l.state.explanation,
      })),
    returns: [...purchase.returns].sort((a, b) => a.id - b.id).map(returnDto),
    recordedBy: s.recordedBy,
    createdAt: s.createdAt,
  };
}

import { Category } from "../../domain/catalogue/category.js";
import { EarningRule, type RuleStatus } from "../../domain/earning/earning-rule.js";
import { DailyRun } from "../../domain/jobs/daily-run.js";
import { Member, type MemberStatus } from "../../domain/members/member.js";
import { LedgerEntry, type LedgerEntryType } from "../../domain/points/ledger-entry.js";
import { PointsLot } from "../../domain/points/points-lot.js";
import { Purchase, type PurchaseStatus } from "../../domain/purchases/purchase.js";
import { PurchaseLine, PurchaseReturn } from "../../domain/purchases/purchase-line.js";
import { Redemption } from "../../domain/redemptions/redemption.js";
import { ProgramSettings } from "../../domain/settings/program-settings.js";
import { TierLevel } from "../../domain/tiers/tier-level.js";
import type { AggregateMapping, ChildMapping } from "./change-tracker.js";
import {
  categories,
  dailyRuns,
  earningRules,
  ledgerEntries,
  members,
  pointsLots,
  programSettings,
  purchaseLines,
  purchaseReturns,
  purchases,
  redemptions,
  tiers,
} from "./schema.js";

export type PurchaseRow = typeof purchases.$inferSelect;
export type LineRow = typeof purchaseLines.$inferSelect;
export type ReturnRow = typeof purchaseReturns.$inferSelect;

function iso(moment: Date | null): string | null {
  return moment === null ? null : moment.toISOString();
}

function moment(text: string | null): Date | null {
  return text === null ? null : new Date(text);
}

export const settingsMapping: AggregateMapping<ProgramSettings> = {
  entityType: "ProgramSettings",
  table: programSettings,
  row: (s) => ({ ...s.terms }),
};

export function restoreSettings(row: typeof programSettings.$inferSelect): ProgramSettings {
  return ProgramSettings.restore(row);
}

export const categoryMapping: AggregateMapping<Category> = {
  entityType: "Category",
  table: categories,
  row: (c) => ({ code: c.code, name: c.name }),
};

export function restoreCategory(row: typeof categories.$inferSelect): Category {
  return Category.restore(row);
}

export const tierMapping: AggregateMapping<TierLevel> = {
  entityType: "TierLevel",
  table: tiers,
  row: (t) => ({ code: t.code, name: t.name, minPoints: t.minPoints }),
};

export function restoreTier(row: typeof tiers.$inferSelect): TierLevel {
  return TierLevel.restore(row);
}

export const earningRuleMapping: AggregateMapping<EarningRule> = {
  entityType: "EarningRule",
  table: earningRules,
  row: (r) => {
    const s = r.state;
    return {
      code: r.code,
      name: s.name,
      categoryId: s.categoryId,
      spendPerPoint: s.spendPerPoint,
      multiplier: s.multiplier,
      validFrom: s.validFrom,
      validTo: s.validTo,
      status: s.status,
      createdAt: r.createdAt.toISOString(),
      activatedAt: iso(s.activatedAt),
      retiredOn: s.retiredOn,
    };
  },
};

export function restoreEarningRule(row: typeof earningRules.$inferSelect): EarningRule {
  return EarningRule.restore({
    ...row,
    status: row.status as RuleStatus,
    createdAt: new Date(row.createdAt),
    activatedAt: moment(row.activatedAt),
  });
}

export const memberMapping: AggregateMapping<Member> = {
  entityType: "Member",
  table: members,
  row: (m) => {
    const s = m.state;
    return {
      number: m.number,
      name: s.name,
      joinedOn: m.joinedOn,
      status: s.status,
      statusReason: s.statusReason,
      statusChangedOn: s.statusChangedOn,
      tierId: s.tierId,
      tierCode: s.tierCode,
      tierSince: s.tierSince,
      availablePoints: s.availablePoints,
      owedPoints: s.owedPoints,
      createdAt: m.createdAt.toISOString(),
    };
  },
};

export function restoreMember(row: typeof members.$inferSelect): Member {
  return Member.restore({ ...row, status: row.status as MemberStatus, createdAt: new Date(row.createdAt) });
}

export const lotMapping: AggregateMapping<PointsLot> = {
  entityType: "PointsLot",
  table: pointsLots,
  row: (l) => {
    const s = l.state;
    return {
      memberId: s.memberId,
      purchaseId: s.purchaseId,
      earnedOn: s.earnedOn,
      expiresOn: s.expiresOn,
      points: s.points,
      remaining: s.remaining,
      expiredPoints: s.expiredPoints,
      reversedPoints: s.reversedPoints,
      writtenOffPoints: s.writtenOffPoints,
      noticeSentOn: s.noticeSentOn,
      createdAt: s.createdAt.toISOString(),
    };
  },
};

export function restoreLot(row: typeof pointsLots.$inferSelect): PointsLot {
  return PointsLot.restore({ ...row, createdAt: new Date(row.createdAt) });
}

export const ledgerMapping: AggregateMapping<LedgerEntry> = {
  entityType: "LedgerEntry",
  table: ledgerEntries,
  row: (e) => {
    const s = e.state;
    return {
      memberId: s.memberId,
      type: s.type,
      points: s.points,
      balanceAfter: s.balanceAfter,
      owedAfter: s.owedAfter,
      occurredOn: s.occurredOn,
      reference: s.reference,
      description: s.description,
      recordedAt: s.recordedAt.toISOString(),
    };
  },
};

export function restoreLedgerEntry(row: typeof ledgerEntries.$inferSelect): LedgerEntry {
  return LedgerEntry.restore({ ...row, type: row.type as LedgerEntryType, recordedAt: new Date(row.recordedAt) });
}

const lineMapping: ChildMapping<Purchase> = {
  entityType: "PurchaseLine",
  table: purchaseLines,
  rows: (p) =>
    p.lines.map((l) => ({
      entity: l,
      row: { purchaseId: p.id, ...l.state, returnedAmount: l.returnedAmount, reversedPoints: l.reversedPoints },
    })),
};

const returnMapping: ChildMapping<Purchase> = {
  entityType: "PurchaseReturn",
  table: purchaseReturns,
  rows: (p) =>
    p.returns.map((r) => {
      const s = r.state;
      return { entity: r, row: { purchaseId: p.id, ...s, lines: s.lines.map((l) => ({ ...l })), recordedAt: s.recordedAt.toISOString() } };
    }),
};

export const purchaseMapping: AggregateMapping<Purchase> = {
  entityType: "Purchase",
  table: purchases,
  row: (p) => {
    const { id: _id, version: _version, ...s } = p.state;
    return { ...s, createdAt: s.createdAt.toISOString() };
  },
  children: [lineMapping, returnMapping],
};

export function restorePurchase(row: PurchaseRow, lines: readonly LineRow[], returns: readonly ReturnRow[]): Purchase {
  return Purchase.restore(
    { ...row, status: row.status as PurchaseStatus, createdAt: new Date(row.createdAt) },
    lines.map(({ id, purchaseId: _purchase, ...line }) => new PurchaseLine(id, line)),
    returns.map(({ id, purchaseId: _purchase, ...r }) => new PurchaseReturn(id, { ...r, recordedAt: new Date(r.recordedAt) })),
  );
}

export const redemptionMapping: AggregateMapping<Redemption> = {
  entityType: "Redemption",
  table: redemptions,
  row: (r) => {
    const { id: _id, version: _version, ...s } = r.state;
    return { ...s, allocations: s.allocations.map((a) => ({ ...a })), createdAt: s.createdAt.toISOString() };
  },
};

export function restoreRedemption(row: typeof redemptions.$inferSelect): Redemption {
  return Redemption.restore({ ...row, createdAt: new Date(row.createdAt) });
}

export const dailyRunMapping: AggregateMapping<DailyRun> = {
  entityType: "DailyRun",
  table: dailyRuns,
  row: (r) => {
    const { id: _id, version: _version, ...s } = r.state;
    return { ...s, changes: s.changes.map((c) => ({ ...c })), startedAt: s.startedAt.toISOString(), completedAt: iso(s.completedAt) };
  },
};

export function restoreDailyRun(row: typeof dailyRuns.$inferSelect): DailyRun {
  return DailyRun.restore({ ...row, startedAt: new Date(row.startedAt), completedAt: moment(row.completedAt) });
}

import { and, asc, desc, eq, exists, gt, gte, inArray, isNull, lte, ne, or, sql, sum, type SQL } from "drizzle-orm";
import { paged, pageWindow, type Paged } from "../../application/common/paging.js";
import type {
  CategoryRepository,
  DailyRunFilter,
  DailyRunRepository,
  EarningRuleFilter,
  EarningRuleRepository,
  ExpiringPoints,
  LedgerFilter,
  LedgerRepository,
  LotFilter,
  LotRepository,
  MemberFilter,
  MemberRepository,
  PurchaseFilter,
  PurchaseRepository,
  RedemptionFilter,
  RedemptionRepository,
  Repositories,
  SearchFilter,
  SettingsRepository,
  TierRepository,
} from "../../application/repositories.js";
import type { Category } from "../../domain/catalogue/category.js";
import type { DateOnly } from "../../domain/common/dates.js";
import type { EarningRule } from "../../domain/earning/earning-rule.js";
import type { DailyRun } from "../../domain/jobs/daily-run.js";
import type { Member } from "../../domain/members/member.js";
import type { LedgerEntry, LedgerEntryType } from "../../domain/points/ledger-entry.js";
import type { PointsLot } from "../../domain/points/points-lot.js";
import type { Purchase } from "../../domain/purchases/purchase.js";
import type { Redemption } from "../../domain/redemptions/redemption.js";
import { ProgramSettings } from "../../domain/settings/program-settings.js";
import type { TierLevel } from "../../domain/tiers/tier-level.js";
import { SqliteAuditRepository } from "./audit-repository.js";
import {
  categoryMapping,
  dailyRunMapping,
  earningRuleMapping,
  ledgerMapping,
  lotMapping,
  memberMapping,
  purchaseMapping,
  redemptionMapping,
  restoreCategory,
  restoreDailyRun,
  restoreEarningRule,
  restoreLedgerEntry,
  restoreLot,
  restoreMember,
  restorePurchase,
  restoreRedemption,
  restoreSettings,
  restoreTier,
  settingsMapping,
  tierMapping,
  type PurchaseRow,
} from "./mappings.js";
import { contains, countRows, equalsIgnoringCase, groupBy, Repository } from "./repository.js";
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
import type { RepositoryContext } from "./unit-of-work.js";

function where(conditions: (SQL | undefined)[]): SQL | undefined {
  const present = conditions.filter((c): c is SQL => c !== undefined);
  return present.length > 0 ? and(...present) : undefined;
}

export class SqliteSettingsRepository extends Repository<ProgramSettings> implements SettingsRepository {
  protected readonly mapping = settingsMapping;

  get(): ProgramSettings {
    const row = this.db.select().from(programSettings).where(eq(programSettings.id, ProgramSettings.SingletonId)).get();
    if (!row) {
      throw new Error("The programme settings are missing; apply the migrations.");
    }
    return this.loaded(row.id, () => restoreSettings(row));
  }
}

export class SqliteCategoryRepository extends Repository<Category> implements CategoryRepository {
  protected readonly mapping = categoryMapping;

  get(id: number): Category | undefined {
    const row = this.db.select().from(categories).where(eq(categories.id, id)).get();
    return row ? this.loaded(row.id, () => restoreCategory(row)) : undefined;
  }

  codeTaken(code: string): boolean {
    return countRows(this.db, categories, eq(categories.code, code)) > 0;
  }

  list(filter: SearchFilter): Paged<Category> {
    const condition = filter.search ? or(contains(categories.code, filter.search), contains(categories.name, filter.search)) : undefined;
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(categories).where(condition).orderBy(asc(categories.code)).limit(size).offset(offset).all();
    return paged(
      rows.map((row) => this.loaded(row.id, () => restoreCategory(row))),
      page,
      size,
      countRows(this.db, categories, condition),
    );
  }

  codes(ids: readonly number[]): Map<number, string> {
    if (ids.length === 0) {
      return new Map();
    }
    const rows = this.db.select({ id: categories.id, code: categories.code }).from(categories).where(inArray(categories.id, [...ids])).all();
    return new Map(rows.map((r) => [r.id, r.code]));
  }
}

export class SqliteTierRepository extends Repository<TierLevel> implements TierRepository {
  protected readonly mapping = tierMapping;

  all(): TierLevel[] {
    return this.db
      .select()
      .from(tiers)
      .orderBy(asc(tiers.minPoints))
      .all()
      .map((row) => this.loaded(row.id, () => restoreTier(row)));
  }

  get(id: number): TierLevel | undefined {
    const row = this.db.select().from(tiers).where(eq(tiers.id, id)).get();
    return row ? this.loaded(row.id, () => restoreTier(row)) : undefined;
  }

  list(filter: SearchFilter): Paged<TierLevel> {
    const condition = filter.search ? or(contains(tiers.code, filter.search), contains(tiers.name, filter.search)) : undefined;
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(tiers).where(condition).orderBy(asc(tiers.minPoints)).limit(size).offset(offset).all();
    return paged(
      rows.map((row) => this.loaded(row.id, () => restoreTier(row))),
      page,
      size,
      countRows(this.db, tiers, condition),
    );
  }
}

export class SqliteEarningRuleRepository extends Repository<EarningRule> implements EarningRuleRepository {
  protected readonly mapping = earningRuleMapping;

  get(id: number): EarningRule | undefined {
    const row = this.db.select().from(earningRules).where(eq(earningRules.id, id)).get();
    return row ? this.loaded(row.id, () => restoreEarningRule(row)) : undefined;
  }

  codeTaken(code: string): boolean {
    return countRows(this.db, earningRules, eq(earningRules.code, code)) > 0;
  }

  list(filter: EarningRuleFilter): Paged<EarningRule> {
    const r = earningRules;
    const date = filter.appliesOn;
    const condition = where([
      filter.search ? or(contains(r.code, filter.search), contains(r.name, filter.search)) : undefined,
      filter.status === undefined ? undefined : eq(r.status, filter.status),
      filter.categoryId === undefined ? undefined : eq(r.categoryId, filter.categoryId),
      filter.allCategories === undefined ? undefined : filter.allCategories ? isNull(r.categoryId) : sql`${r.categoryId} IS NOT NULL`,
      date === undefined
        ? undefined
        : and(
            lte(r.validFrom, date),
            or(isNull(r.validTo), gte(r.validTo, date)),
            or(eq(r.status, "Active"), and(eq(r.status, "Retired"), gt(r.retiredOn, date))),
          ),
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db
      .select()
      .from(r)
      .where(condition)
      .orderBy(sql`${r.categoryId} IS NULL`, asc(r.categoryId), desc(r.validFrom), asc(r.code))
      .limit(size)
      .offset(offset)
      .all();
    return paged(
      rows.map((row) => this.loaded(row.id, () => restoreEarningRule(row))),
      page,
      size,
      countRows(this.db, r, condition),
    );
  }

  active(categoryId: number | null): EarningRule[] {
    const category = categoryId === null ? isNull(earningRules.categoryId) : eq(earningRules.categoryId, categoryId);
    return this.#rows(and(eq(earningRules.status, "Active"), category));
  }

  applicable(): EarningRule[] {
    return this.#rows(ne(earningRules.status, "Draft"));
  }

  activeCodes(categoryIds: readonly number[]): Map<number, string[]> {
    if (categoryIds.length === 0) {
      return new Map();
    }
    const rows = this.db
      .select({ categoryId: earningRules.categoryId, code: earningRules.code })
      .from(earningRules)
      .where(and(eq(earningRules.status, "Active"), inArray(earningRules.categoryId, [...categoryIds])))
      .orderBy(asc(earningRules.code))
      .all();
    const codes = new Map<number, string[]>();
    for (const [categoryId, group] of groupBy(rows, (row) => row.categoryId ?? 0)) {
      codes.set(categoryId, group.map((row) => row.code));
    }
    return codes;
  }

  #rows(condition: SQL | undefined): EarningRule[] {
    return this.db
      .select()
      .from(earningRules)
      .where(condition)
      .orderBy(asc(earningRules.id))
      .all()
      .map((row) => this.loaded(row.id, () => restoreEarningRule(row)));
  }
}

export class SqliteMemberRepository extends Repository<Member> implements MemberRepository {
  protected readonly mapping = memberMapping;

  get(id: number): Member | undefined {
    const row = this.db.select().from(members).where(eq(members.id, id)).get();
    return row ? this.loaded(row.id, () => restoreMember(row)) : undefined;
  }

  exists(id: number): boolean {
    return countRows(this.db, members, eq(members.id, id)) > 0;
  }

  numberTaken(number: string): boolean {
    return countRows(this.db, members, eq(members.number, number)) > 0;
  }

  list(filter: MemberFilter): Paged<Member> {
    const m = members;
    const condition = where([
      filter.search ? or(contains(m.number, filter.search), contains(m.name, filter.search)) : undefined,
      filter.status === undefined ? undefined : eq(m.status, filter.status),
      filter.tierId === undefined ? undefined : eq(m.tierId, filter.tierId),
      filter.minPoints === undefined ? undefined : gte(m.availablePoints, filter.minPoints),
      filter.hasOwedPoints === undefined ? undefined : filter.hasOwedPoints ? gt(m.owedPoints, 0) : eq(m.owedPoints, 0),
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(m).where(condition).orderBy(asc(m.number)).limit(size).offset(offset).all();
    return paged(
      rows.map((row) => this.loaded(row.id, () => restoreMember(row))),
      page,
      size,
      countRows(this.db, m, condition),
    );
  }

  notClosed(): Member[] {
    return this.#rows(ne(members.status, "Closed"));
  }

  closedInTier(tierId: number): Member[] {
    return this.#rows(and(eq(members.status, "Closed"), eq(members.tierId, tierId)));
  }

  countsByTier(): Map<number, number> {
    const rows = this.db
      .select({ tierId: members.tierId, count: sql<number>`count(*)` })
      .from(members)
      .where(ne(members.status, "Closed"))
      .groupBy(members.tierId)
      .all();
    return new Map(rows.map((r) => [r.tierId, r.count]));
  }

  #rows(condition: SQL | undefined): Member[] {
    return this.db
      .select()
      .from(members)
      .where(condition)
      .orderBy(asc(members.number))
      .all()
      .map((row) => this.loaded(row.id, () => restoreMember(row)));
  }
}

export class SqliteLotRepository extends Repository<PointsLot> implements LotRepository {
  protected readonly mapping = lotMapping;

  open(memberId: number): PointsLot[] {
    return this.#rows(and(eq(pointsLots.memberId, memberId), gt(pointsLots.remaining, 0)));
  }

  openFor(memberIds: readonly number[]): Map<number, PointsLot[]> {
    if (memberIds.length === 0) {
      return new Map();
    }
    return groupBy(this.#rows(and(inArray(pointsLots.memberId, [...memberIds]), gt(pointsLots.remaining, 0))), (lot) => lot.memberId);
  }

  ofPurchase(purchaseId: number): PointsLot | undefined {
    return this.#rows(eq(pointsLots.purchaseId, purchaseId))[0];
  }

  earnedAfter(cutOff: DateOnly, memberIds: readonly number[] | null): Map<number, number> {
    if (memberIds !== null && memberIds.length === 0) {
      return new Map();
    }
    const rows = this.db
      .select({ memberId: pointsLots.memberId, points: sql<number>`sum(${pointsLots.points} - ${pointsLots.reversedPoints})` })
      .from(pointsLots)
      .where(and(gt(pointsLots.earnedOn, cutOff), memberIds === null ? undefined : inArray(pointsLots.memberId, [...memberIds])))
      .groupBy(pointsLots.memberId)
      .all();
    return new Map(rows.map((r) => [r.memberId, Number(r.points)]));
  }

  dueMemberIds(today: DateOnly, noticeUntil: DateOnly): number[] {
    const l = pointsLots;
    return this.db
      .selectDistinct({ memberId: l.memberId })
      .from(l)
      .where(and(gt(l.remaining, 0), or(lte(l.expiresOn, today), and(isNull(l.noticeSentOn), lte(l.expiresOn, noticeUntil)))))
      .orderBy(asc(l.memberId))
      .all()
      .map((r) => r.memberId);
  }

  expiring(memberIds: readonly number[]): ExpiringPoints[] {
    if (memberIds.length === 0) {
      return [];
    }
    return this.db
      .select({ memberId: pointsLots.memberId, expiresOn: pointsLots.expiresOn, points: sql<number>`sum(${pointsLots.remaining})` })
      .from(pointsLots)
      .where(and(inArray(pointsLots.memberId, [...memberIds]), gt(pointsLots.remaining, 0)))
      .groupBy(pointsLots.memberId, pointsLots.expiresOn)
      .orderBy(asc(pointsLots.memberId), asc(pointsLots.expiresOn))
      .all()
      .map((r) => ({ memberId: r.memberId, expiresOn: r.expiresOn, points: Number(r.points) }));
  }

  reversedTotal(memberId: number): number {
    const row = this.db.select({ value: sum(pointsLots.reversedPoints) }).from(pointsLots).where(eq(pointsLots.memberId, memberId)).get();
    return Number(row?.value ?? 0);
  }

  list(memberId: number, filter: LotFilter): Paged<PointsLot> {
    const l = pointsLots;
    const condition = where([
      eq(l.memberId, memberId),
      filter.open === undefined ? undefined : filter.open ? gt(l.remaining, 0) : eq(l.remaining, 0),
      filter.expiresBy === undefined ? undefined : lte(l.expiresOn, filter.expiresBy),
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(l).where(condition).orderBy(asc(l.earnedOn), asc(l.id)).limit(size).offset(offset).all();
    return paged(
      rows.map((row) => this.loaded(row.id, () => restoreLot(row))),
      page,
      size,
      countRows(this.db, l, condition),
    );
  }

  #rows(condition: SQL | undefined): PointsLot[] {
    return this.db
      .select()
      .from(pointsLots)
      .where(condition)
      .orderBy(asc(pointsLots.earnedOn), asc(pointsLots.id))
      .all()
      .map((row) => this.loaded(row.id, () => restoreLot(row)));
  }
}

export class SqliteLedgerRepository extends Repository<LedgerEntry> implements LedgerRepository {
  protected readonly mapping = ledgerMapping;

  list(memberId: number, filter: LedgerFilter): Paged<LedgerEntry> {
    const e = ledgerEntries;
    const condition = where([
      eq(e.memberId, memberId),
      filter.type === undefined ? undefined : eq(e.type, filter.type),
      filter.from === undefined ? undefined : gte(e.occurredOn, filter.from),
      filter.to === undefined ? undefined : lte(e.occurredOn, filter.to),
      filter.reference ? equalsIgnoringCase(e.reference, filter.reference) : undefined,
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(e).where(condition).orderBy(desc(e.id)).limit(size).offset(offset).all();
    return paged(
      rows.map((row) => this.loaded(row.id, () => restoreLedgerEntry(row))),
      page,
      size,
      countRows(this.db, e, condition),
    );
  }

  totals(memberId: number): Map<LedgerEntryType, number> {
    const rows = this.db
      .select({ type: ledgerEntries.type, points: sql<number>`sum(${ledgerEntries.points})` })
      .from(ledgerEntries)
      .where(eq(ledgerEntries.memberId, memberId))
      .groupBy(ledgerEntries.type)
      .all();
    return new Map(rows.map((r) => [r.type as LedgerEntryType, Math.abs(Number(r.points))]));
  }
}

export class SqlitePurchaseRepository extends Repository<Purchase> implements PurchaseRepository {
  protected readonly mapping = purchaseMapping;

  get(id: number): Purchase | undefined {
    const row = this.db.select().from(purchases).where(eq(purchases.id, id)).get();
    return row ? this.#restore([row])[0] : undefined;
  }

  referenceTaken(reference: string): boolean {
    return countRows(this.db, purchases, eq(purchases.reference, reference)) > 0;
  }

  list(filter: PurchaseFilter): Paged<Purchase> {
    const p = purchases;
    const condition = where([
      filter.memberId === undefined ? undefined : eq(p.memberId, filter.memberId),
      filter.search ? or(contains(p.reference, filter.search), contains(p.memberNumber, filter.search)) : undefined,
      filter.from === undefined ? undefined : gte(p.purchaseDate, filter.from),
      filter.to === undefined ? undefined : lte(p.purchaseDate, filter.to),
      filter.status === undefined ? undefined : eq(p.status, filter.status),
      filter.categoryId === undefined
        ? undefined
        : exists(
            this.db
              .select({ one: sql`1` })
              .from(purchaseLines)
              .where(and(eq(purchaseLines.purchaseId, p.id), eq(purchaseLines.categoryId, filter.categoryId))),
          ),
      filter.hasReturns === undefined
        ? undefined
        : sql`${exists(this.db.select({ one: sql`1` }).from(purchaseReturns).where(eq(purchaseReturns.purchaseId, p.id)))} = ${filter.hasReturns ? 1 : 0}`,
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(p).where(condition).orderBy(desc(p.purchaseDate), desc(p.id)).limit(size).offset(offset).all();
    return paged(this.#restore(rows), page, size, countRows(this.db, p, condition));
  }

  #restore(rows: readonly PurchaseRow[]): Purchase[] {
    if (rows.length === 0) {
      return [];
    }
    const ids = rows.map((r) => r.id);
    const lines = groupBy(
      this.db.select().from(purchaseLines).where(inArray(purchaseLines.purchaseId, ids)).orderBy(asc(purchaseLines.lineNumber)).all(),
      (l) => l.purchaseId,
    );
    const returns = groupBy(
      this.db.select().from(purchaseReturns).where(inArray(purchaseReturns.purchaseId, ids)).orderBy(asc(purchaseReturns.id)).all(),
      (r) => r.purchaseId,
    );
    return rows.map((row) => this.loaded(row.id, () => restorePurchase(row, lines.get(row.id) ?? [], returns.get(row.id) ?? [])));
  }
}

export class SqliteRedemptionRepository extends Repository<Redemption> implements RedemptionRepository {
  protected readonly mapping = redemptionMapping;

  get(id: number): Redemption | undefined {
    const row = this.db.select().from(redemptions).where(eq(redemptions.id, id)).get();
    return row ? this.loaded(row.id, () => restoreRedemption(row)) : undefined;
  }

  referenceTaken(reference: string): boolean {
    return countRows(this.db, redemptions, eq(redemptions.reference, reference)) > 0;
  }

  list(filter: RedemptionFilter): Paged<Redemption> {
    const r = redemptions;
    const condition = where([
      filter.memberId === undefined ? undefined : eq(r.memberId, filter.memberId),
      filter.search ? or(contains(r.description, filter.search), contains(r.reference, filter.search), contains(r.memberNumber, filter.search)) : undefined,
      filter.from === undefined ? undefined : gte(r.redeemedOn, filter.from),
      filter.to === undefined ? undefined : lte(r.redeemedOn, filter.to),
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(r).where(condition).orderBy(desc(r.id)).limit(size).offset(offset).all();
    return paged(
      rows.map((row) => this.loaded(row.id, () => restoreRedemption(row))),
      page,
      size,
      countRows(this.db, r, condition),
    );
  }
}

export class SqliteDailyRunRepository extends Repository<DailyRun> implements DailyRunRepository {
  protected readonly mapping = dailyRunMapping;

  get(id: number): DailyRun | undefined {
    const row = this.db.select().from(dailyRuns).where(eq(dailyRuns.id, id)).get();
    return row ? this.loaded(row.id, () => restoreDailyRun(row)) : undefined;
  }

  ranOn(date: DateOnly): boolean {
    return countRows(this.db, dailyRuns, eq(dailyRuns.runDate, date)) > 0;
  }

  list(filter: DailyRunFilter): Paged<DailyRun> {
    const r = dailyRuns;
    const changed = sql`(${r.lotsExpired} + ${r.noticesGiven} + ${r.upgrades} + ${r.downgrades}) > 0`;
    const condition = where([
      filter.from === undefined ? undefined : gte(r.runDate, filter.from),
      filter.to === undefined ? undefined : lte(r.runDate, filter.to),
      filter.hasChanges === undefined ? undefined : filter.hasChanges ? changed : sql`NOT ${changed}`,
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(r).where(condition).orderBy(desc(r.id)).limit(size).offset(offset).all();
    return paged(
      rows.map((row) => this.loaded(row.id, () => restoreDailyRun(row))),
      page,
      size,
      countRows(this.db, r, condition),
    );
  }
}

export function createRepositories(context: RepositoryContext): Repositories {
  return {
    settings: new SqliteSettingsRepository(context),
    categories: new SqliteCategoryRepository(context),
    tiers: new SqliteTierRepository(context),
    earningRules: new SqliteEarningRuleRepository(context),
    members: new SqliteMemberRepository(context),
    lots: new SqliteLotRepository(context),
    ledger: new SqliteLedgerRepository(context),
    purchases: new SqlitePurchaseRepository(context),
    redemptions: new SqliteRedemptionRepository(context),
    dailyRuns: new SqliteDailyRunRepository(context),
    audit: new SqliteAuditRepository(context.db),
  };
}

import type { Category } from "../domain/catalogue/category.js";
import type { DateOnly } from "../domain/common/dates.js";
import { NotFoundError } from "../domain/common/errors.js";
import type { EarningRule, RuleStatus } from "../domain/earning/earning-rule.js";
import type { DailyRun } from "../domain/jobs/daily-run.js";
import type { Member, MemberStatus } from "../domain/members/member.js";
import type { LedgerEntry, LedgerEntryType } from "../domain/points/ledger-entry.js";
import type { PointsLot } from "../domain/points/points-lot.js";
import type { Purchase, PurchaseStatus } from "../domain/purchases/purchase.js";
import type { Redemption } from "../domain/redemptions/redemption.js";
import type { ProgramSettings } from "../domain/settings/program-settings.js";
import type { TierLevel } from "../domain/tiers/tier-level.js";
import type { AuditRepositories } from "./audit/audit-service.js";
import type { PageRequest, Paged } from "./common/paging.js";
import type { UnitOfWork } from "./common/ports.js";

export interface SearchFilter extends PageRequest {
  search?: string | undefined;
}

export interface DateFilter extends PageRequest {
  from?: DateOnly | undefined;
  to?: DateOnly | undefined;
}

export interface SettingsRepository {
  get(): ProgramSettings;
}

export interface CategoryRepository {
  get(id: number): Category | undefined;
  codeTaken(code: string): boolean;
  list(filter: SearchFilter): Paged<Category>;
  codes(ids: readonly number[]): Map<number, string>;
  add(category: Category): Category;
}

export interface TierRepository {
  all(): TierLevel[];
  get(id: number): TierLevel | undefined;
  list(filter: SearchFilter): Paged<TierLevel>;
  add(tier: TierLevel): TierLevel;
  remove(tier: TierLevel): void;
}

export interface EarningRuleFilter extends SearchFilter {
  status?: RuleStatus | undefined;
  categoryId?: number | undefined;
  allCategories?: boolean | undefined;
  appliesOn?: DateOnly | undefined;
}

export interface EarningRuleRepository {
  get(id: number): EarningRule | undefined;
  codeTaken(code: string): boolean;
  list(filter: EarningRuleFilter): Paged<EarningRule>;
  active(categoryId: number | null): EarningRule[];
  /** Active rules and retired ones, which still apply to purchases dated before they retired. */
  applicable(): EarningRule[];
  activeCodes(categoryIds: readonly number[]): Map<number, string[]>;
  add(rule: EarningRule): EarningRule;
}

export interface MemberFilter extends SearchFilter {
  status?: MemberStatus | undefined;
  tierId?: number | undefined;
  minPoints?: number | undefined;
  hasOwedPoints?: boolean | undefined;
}

export interface MemberRepository {
  get(id: number): Member | undefined;
  exists(id: number): boolean;
  numberTaken(number: string): boolean;
  list(filter: MemberFilter): Paged<Member>;
  notClosed(): Member[];
  closedInTier(tierId: number): Member[];
  countsByTier(): Map<number, number>;
  add(member: Member): Member;
}

export interface LotFilter extends PageRequest {
  open?: boolean | undefined;
  expiresBy?: DateOnly | undefined;
}

export interface ExpiringPoints {
  memberId: number;
  expiresOn: DateOnly;
  points: number;
}

export interface LotRepository {
  open(memberId: number): PointsLot[];
  openFor(memberIds: readonly number[]): Map<number, PointsLot[]>;
  ofPurchase(purchaseId: number): PointsLot | undefined;
  earnedAfter(cutOff: DateOnly, memberIds: readonly number[] | null): Map<number, number>;
  /** Members with points whose expiry date has come, or that expire by <noticeUntil> without notice given. */
  dueMemberIds(today: DateOnly, noticeUntil: DateOnly): number[];
  expiring(memberIds: readonly number[]): ExpiringPoints[];
  reversedTotal(memberId: number): number;
  list(memberId: number, filter: LotFilter): Paged<PointsLot>;
  add(lot: PointsLot): PointsLot;
}

export interface LedgerFilter extends DateFilter {
  type?: LedgerEntryType | undefined;
  reference?: string | undefined;
}

export interface LedgerRepository {
  list(memberId: number, filter: LedgerFilter): Paged<LedgerEntry>;
  /** The points moved by each kind of entry, as positive numbers. */
  totals(memberId: number): Map<LedgerEntryType, number>;
  add(entry: LedgerEntry): LedgerEntry;
}

export interface PurchaseFilter extends DateFilter {
  memberId?: number | undefined;
  search?: string | undefined;
  status?: PurchaseStatus | undefined;
  categoryId?: number | undefined;
  hasReturns?: boolean | undefined;
}

export interface PurchaseRepository {
  get(id: number): Purchase | undefined;
  referenceTaken(reference: string): boolean;
  list(filter: PurchaseFilter): Paged<Purchase>;
  add(purchase: Purchase): Purchase;
}

export interface RedemptionFilter extends DateFilter {
  memberId?: number | undefined;
  search?: string | undefined;
}

export interface RedemptionRepository {
  get(id: number): Redemption | undefined;
  referenceTaken(reference: string): boolean;
  list(filter: RedemptionFilter): Paged<Redemption>;
  add(redemption: Redemption): Redemption;
}

export interface DailyRunFilter extends DateFilter {
  hasChanges?: boolean | undefined;
}

export interface DailyRunRepository {
  get(id: number): DailyRun | undefined;
  ranOn(date: DateOnly): boolean;
  list(filter: DailyRunFilter): Paged<DailyRun>;
  add(run: DailyRun): DailyRun;
}

export interface Repositories extends AuditRepositories {
  settings: SettingsRepository;
  categories: CategoryRepository;
  tiers: TierRepository;
  earningRules: EarningRuleRepository;
  members: MemberRepository;
  lots: LotRepository;
  ledger: LedgerRepository;
  purchases: PurchaseRepository;
  redemptions: RedemptionRepository;
  dailyRuns: DailyRunRepository;
}

export type AppUnitOfWork = UnitOfWork<Repositories>;

export function found<T>(value: T | undefined, entityName: string, id: number): T {
  if (value === undefined) {
    throw new NotFoundError(entityName, id);
  }
  return value;
}

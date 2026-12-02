import { index, integer, real, sqliteTable, text, uniqueIndex } from "drizzle-orm/sqlite-core";
import type { MemberDailyResult } from "../../domain/jobs/daily-run.js";
import type { LotAllocation } from "../../domain/points/points-account.js";
import type { ReturnedLine } from "../../domain/purchases/purchase-line.js";

export const programSettings = sqliteTable("program_settings", {
  id: integer("id").primaryKey(),
  version: integer("version").notNull(),
  expiryMonths: integer("expiry_months").notNull(),
  expiryNoticeDays: integer("expiry_notice_days").notNull(),
  minimumRedemption: integer("minimum_redemption").notNull(),
  redemptionStep: integer("redemption_step").notNull(),
  claimWindowDays: integer("claim_window_days").notNull(),
});

export const categories = sqliteTable(
  "categories",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    code: text("code").notNull(),
    name: text("name").notNull(),
  },
  (t) => [uniqueIndex("ux_categories_code").on(t.code)],
);

export const tiers = sqliteTable(
  "tiers",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    code: text("code").notNull(),
    name: text("name").notNull(),
    minPoints: integer("min_points").notNull(),
  },
  (t) => [uniqueIndex("ux_tiers_code").on(t.code), uniqueIndex("ux_tiers_min_points").on(t.minPoints)],
);

export const earningRules = sqliteTable(
  "earning_rules",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    code: text("code").notNull(),
    name: text("name").notNull(),
    categoryId: integer("category_id").references(() => categories.id),
    spendPerPoint: real("spend_per_point").notNull(),
    multiplier: real("multiplier").notNull(),
    validFrom: text("valid_from").notNull(),
    validTo: text("valid_to"),
    status: text("status").notNull(),
    createdAt: text("created_at").notNull(),
    activatedAt: text("activated_at"),
    retiredOn: text("retired_on"),
  },
  (t) => [uniqueIndex("ux_earning_rules_code").on(t.code), index("ix_earning_rules_status_category").on(t.status, t.categoryId)],
);

export const members = sqliteTable(
  "members",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    number: text("number").notNull(),
    name: text("name").notNull(),
    joinedOn: text("joined_on").notNull(),
    status: text("status").notNull(),
    statusReason: text("status_reason"),
    statusChangedOn: text("status_changed_on"),
    tierId: integer("tier_id")
      .notNull()
      .references(() => tiers.id),
    tierCode: text("tier_code").notNull(),
    tierSince: text("tier_since").notNull(),
    availablePoints: integer("available_points").notNull(),
    owedPoints: integer("owed_points").notNull(),
    createdAt: text("created_at").notNull(),
  },
  (t) => [uniqueIndex("ux_members_number").on(t.number), index("ix_members_status_tier").on(t.status, t.tierId)],
);

export const purchases = sqliteTable(
  "purchases",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    memberId: integer("member_id")
      .notNull()
      .references(() => members.id),
    memberNumber: text("member_number").notNull(),
    reference: text("reference").notNull(),
    purchaseDate: text("purchase_date").notNull(),
    status: text("status").notNull(),
    totalAmount: real("total_amount").notNull(),
    returnedAmount: real("returned_amount").notNull(),
    pointsEarned: integer("points_earned").notNull(),
    pointsReversed: integer("points_reversed").notNull(),
    expiresOn: text("expires_on").notNull(),
    recordedBy: text("recorded_by").notNull(),
    createdAt: text("created_at").notNull(),
  },
  (t) => [uniqueIndex("ux_purchases_reference").on(t.reference), index("ix_purchases_member_date").on(t.memberId, t.purchaseDate)],
);

export const purchaseLines = sqliteTable(
  "purchase_lines",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    purchaseId: integer("purchase_id")
      .notNull()
      .references(() => purchases.id),
    lineNumber: integer("line_number").notNull(),
    categoryId: integer("category_id")
      .notNull()
      .references(() => categories.id),
    categoryCode: text("category_code").notNull(),
    amount: real("amount").notNull(),
    returnedAmount: real("returned_amount").notNull(),
    ruleId: integer("rule_id"),
    ruleCode: text("rule_code"),
    spendPerPoint: real("spend_per_point"),
    multiplier: real("multiplier"),
    points: integer("points").notNull(),
    reversedPoints: integer("reversed_points").notNull(),
    explanation: text("explanation").notNull(),
  },
  (t) => [uniqueIndex("ux_purchase_lines_number").on(t.purchaseId, t.lineNumber), index("ix_purchase_lines_category").on(t.categoryId)],
);

export const purchaseReturns = sqliteTable(
  "purchase_returns",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    purchaseId: integer("purchase_id")
      .notNull()
      .references(() => purchases.id),
    returnDate: text("return_date").notNull(),
    reason: text("reason"),
    lines: text("lines", { mode: "json" }).notNull().$type<ReturnedLine[]>(),
    amount: real("amount").notNull(),
    pointsReversed: integer("points_reversed").notNull(),
    pointsFromPurchase: integer("points_from_purchase").notNull(),
    pointsWrittenOff: integer("points_written_off").notNull(),
    pointsFromOtherPoints: integer("points_from_other_points").notNull(),
    pointsOwed: integer("points_owed").notNull(),
    recordedBy: text("recorded_by").notNull(),
    recordedAt: text("recorded_at").notNull(),
  },
  (t) => [index("ix_purchase_returns_purchase").on(t.purchaseId)],
);

export const pointsLots = sqliteTable(
  "points_lots",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    memberId: integer("member_id")
      .notNull()
      .references(() => members.id),
    purchaseId: integer("purchase_id").references(() => purchases.id),
    earnedOn: text("earned_on").notNull(),
    expiresOn: text("expires_on").notNull(),
    points: integer("points").notNull(),
    remaining: integer("remaining").notNull(),
    expiredPoints: integer("expired_points").notNull(),
    reversedPoints: integer("reversed_points").notNull(),
    writtenOffPoints: integer("written_off_points").notNull(),
    noticeSentOn: text("notice_sent_on"),
    createdAt: text("created_at").notNull(),
  },
  (t) => [
    uniqueIndex("ux_points_lots_purchase").on(t.purchaseId),
    index("ix_points_lots_member_remaining").on(t.memberId, t.remaining),
    index("ix_points_lots_remaining_expires").on(t.remaining, t.expiresOn),
    index("ix_points_lots_member_earned").on(t.memberId, t.earnedOn),
  ],
);

export const ledgerEntries = sqliteTable(
  "ledger_entries",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    memberId: integer("member_id")
      .notNull()
      .references(() => members.id),
    type: text("type").notNull(),
    points: integer("points").notNull(),
    balanceAfter: integer("balance_after").notNull(),
    owedAfter: integer("owed_after").notNull(),
    occurredOn: text("occurred_on").notNull(),
    reference: text("reference"),
    description: text("description").notNull(),
    recordedAt: text("recorded_at").notNull(),
  },
  (t) => [index("ix_ledger_entries_member_type").on(t.memberId, t.type)],
);

export const redemptions = sqliteTable(
  "redemptions",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    memberId: integer("member_id")
      .notNull()
      .references(() => members.id),
    memberNumber: text("member_number").notNull(),
    points: integer("points").notNull(),
    description: text("description").notNull(),
    reference: text("reference"),
    redeemedOn: text("redeemed_on").notNull(),
    balanceAfter: integer("balance_after").notNull(),
    allocations: text("allocations", { mode: "json" }).notNull().$type<LotAllocation[]>(),
    recordedBy: text("recorded_by").notNull(),
    createdAt: text("created_at").notNull(),
  },
  (t) => [uniqueIndex("ux_redemptions_reference").on(t.reference), index("ix_redemptions_member_date").on(t.memberId, t.redeemedOn)],
);

export const dailyRuns = sqliteTable(
  "daily_runs",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    runDate: text("run_date").notNull(),
    runBy: text("run_by").notNull(),
    startedAt: text("started_at").notNull(),
    completedAt: text("completed_at"),
    membersChecked: integer("members_checked").notNull(),
    lotsExpired: integer("lots_expired").notNull(),
    pointsExpired: integer("points_expired").notNull(),
    membersWithExpiry: integer("members_with_expiry").notNull(),
    noticesGiven: integer("notices_given").notNull(),
    pointsNoticed: integer("points_noticed").notNull(),
    upgrades: integer("upgrades").notNull(),
    downgrades: integer("downgrades").notNull(),
    summary: text("summary").notNull(),
    changes: text("changes", { mode: "json" }).notNull().$type<MemberDailyResult[]>(),
  },
  (t) => [index("ix_daily_runs_run_date").on(t.runDate)],
);

export const auditEntries = sqliteTable(
  "audit_entries",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    entityType: text("entity_type").notNull(),
    entityId: text("entity_id").notNull(),
    action: text("action").notNull(),
    summary: text("summary").notNull(),
    changes: text("changes").notNull(),
    actor: text("actor").notNull(),
    occurredAt: text("occurred_at").notNull(),
  },
  (t) => [index("ix_audit_entries_entity").on(t.entityType, t.entityId), index("ix_audit_entries_occurred_at").on(t.occurredAt)],
);

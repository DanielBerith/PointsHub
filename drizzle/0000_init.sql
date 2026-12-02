CREATE TABLE `audit_entries` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`entity_type` text NOT NULL,
	`entity_id` text NOT NULL,
	`action` text NOT NULL,
	`summary` text NOT NULL,
	`changes` text NOT NULL,
	`actor` text NOT NULL,
	`occurred_at` text NOT NULL
);
--> statement-breakpoint
CREATE INDEX `ix_audit_entries_entity` ON `audit_entries` (`entity_type`,`entity_id`);--> statement-breakpoint
CREATE INDEX `ix_audit_entries_occurred_at` ON `audit_entries` (`occurred_at`);--> statement-breakpoint
CREATE TABLE `categories` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`code` text NOT NULL,
	`name` text NOT NULL
);
--> statement-breakpoint
CREATE UNIQUE INDEX `ux_categories_code` ON `categories` (`code`);--> statement-breakpoint
CREATE TABLE `daily_runs` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`run_date` text NOT NULL,
	`run_by` text NOT NULL,
	`started_at` text NOT NULL,
	`completed_at` text,
	`members_checked` integer NOT NULL,
	`lots_expired` integer NOT NULL,
	`points_expired` integer NOT NULL,
	`members_with_expiry` integer NOT NULL,
	`notices_given` integer NOT NULL,
	`points_noticed` integer NOT NULL,
	`upgrades` integer NOT NULL,
	`downgrades` integer NOT NULL,
	`summary` text NOT NULL,
	`changes` text NOT NULL
);
--> statement-breakpoint
CREATE INDEX `ix_daily_runs_run_date` ON `daily_runs` (`run_date`);--> statement-breakpoint
CREATE TABLE `earning_rules` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`code` text NOT NULL,
	`name` text NOT NULL,
	`category_id` integer,
	`spend_per_point` real NOT NULL,
	`multiplier` real NOT NULL,
	`valid_from` text NOT NULL,
	`valid_to` text,
	`status` text NOT NULL,
	`created_at` text NOT NULL,
	`activated_at` text,
	`retired_on` text,
	FOREIGN KEY (`category_id`) REFERENCES `categories`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE UNIQUE INDEX `ux_earning_rules_code` ON `earning_rules` (`code`);--> statement-breakpoint
CREATE INDEX `ix_earning_rules_status_category` ON `earning_rules` (`status`,`category_id`);--> statement-breakpoint
CREATE TABLE `ledger_entries` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`member_id` integer NOT NULL,
	`type` text NOT NULL,
	`points` integer NOT NULL,
	`balance_after` integer NOT NULL,
	`owed_after` integer NOT NULL,
	`occurred_on` text NOT NULL,
	`reference` text,
	`description` text NOT NULL,
	`recorded_at` text NOT NULL,
	FOREIGN KEY (`member_id`) REFERENCES `members`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE INDEX `ix_ledger_entries_member_type` ON `ledger_entries` (`member_id`,`type`);--> statement-breakpoint
CREATE TABLE `members` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`number` text NOT NULL,
	`name` text NOT NULL,
	`joined_on` text NOT NULL,
	`status` text NOT NULL,
	`status_reason` text,
	`status_changed_on` text,
	`tier_id` integer NOT NULL,
	`tier_code` text NOT NULL,
	`tier_since` text NOT NULL,
	`available_points` integer NOT NULL,
	`owed_points` integer NOT NULL,
	`created_at` text NOT NULL,
	FOREIGN KEY (`tier_id`) REFERENCES `tiers`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE UNIQUE INDEX `ux_members_number` ON `members` (`number`);--> statement-breakpoint
CREATE INDEX `ix_members_status_tier` ON `members` (`status`,`tier_id`);--> statement-breakpoint
CREATE TABLE `points_lots` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`member_id` integer NOT NULL,
	`purchase_id` integer,
	`earned_on` text NOT NULL,
	`expires_on` text NOT NULL,
	`points` integer NOT NULL,
	`remaining` integer NOT NULL,
	`expired_points` integer NOT NULL,
	`reversed_points` integer NOT NULL,
	`written_off_points` integer NOT NULL,
	`notice_sent_on` text,
	`created_at` text NOT NULL,
	FOREIGN KEY (`member_id`) REFERENCES `members`(`id`) ON UPDATE no action ON DELETE no action,
	FOREIGN KEY (`purchase_id`) REFERENCES `purchases`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE UNIQUE INDEX `ux_points_lots_purchase` ON `points_lots` (`purchase_id`);--> statement-breakpoint
CREATE INDEX `ix_points_lots_member_remaining` ON `points_lots` (`member_id`,`remaining`);--> statement-breakpoint
CREATE INDEX `ix_points_lots_remaining_expires` ON `points_lots` (`remaining`,`expires_on`);--> statement-breakpoint
CREATE INDEX `ix_points_lots_member_earned` ON `points_lots` (`member_id`,`earned_on`);--> statement-breakpoint
CREATE TABLE `program_settings` (
	`id` integer PRIMARY KEY NOT NULL,
	`version` integer NOT NULL,
	`expiry_months` integer NOT NULL,
	`expiry_notice_days` integer NOT NULL,
	`minimum_redemption` integer NOT NULL,
	`redemption_step` integer NOT NULL,
	`claim_window_days` integer NOT NULL
);
--> statement-breakpoint
CREATE TABLE `purchase_lines` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`purchase_id` integer NOT NULL,
	`line_number` integer NOT NULL,
	`category_id` integer NOT NULL,
	`category_code` text NOT NULL,
	`amount` real NOT NULL,
	`returned_amount` real NOT NULL,
	`rule_id` integer,
	`rule_code` text,
	`spend_per_point` real,
	`multiplier` real,
	`points` integer NOT NULL,
	`reversed_points` integer NOT NULL,
	`explanation` text NOT NULL,
	FOREIGN KEY (`purchase_id`) REFERENCES `purchases`(`id`) ON UPDATE no action ON DELETE no action,
	FOREIGN KEY (`category_id`) REFERENCES `categories`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE UNIQUE INDEX `ux_purchase_lines_number` ON `purchase_lines` (`purchase_id`,`line_number`);--> statement-breakpoint
CREATE INDEX `ix_purchase_lines_category` ON `purchase_lines` (`category_id`);--> statement-breakpoint
CREATE TABLE `purchase_returns` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`purchase_id` integer NOT NULL,
	`return_date` text NOT NULL,
	`reason` text,
	`lines` text NOT NULL,
	`amount` real NOT NULL,
	`points_reversed` integer NOT NULL,
	`points_from_purchase` integer NOT NULL,
	`points_written_off` integer NOT NULL,
	`points_from_other_points` integer NOT NULL,
	`points_owed` integer NOT NULL,
	`recorded_by` text NOT NULL,
	`recorded_at` text NOT NULL,
	FOREIGN KEY (`purchase_id`) REFERENCES `purchases`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE INDEX `ix_purchase_returns_purchase` ON `purchase_returns` (`purchase_id`);--> statement-breakpoint
CREATE TABLE `purchases` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`member_id` integer NOT NULL,
	`member_number` text NOT NULL,
	`reference` text NOT NULL,
	`purchase_date` text NOT NULL,
	`status` text NOT NULL,
	`total_amount` real NOT NULL,
	`returned_amount` real NOT NULL,
	`points_earned` integer NOT NULL,
	`points_reversed` integer NOT NULL,
	`expires_on` text NOT NULL,
	`recorded_by` text NOT NULL,
	`created_at` text NOT NULL,
	FOREIGN KEY (`member_id`) REFERENCES `members`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE UNIQUE INDEX `ux_purchases_reference` ON `purchases` (`reference`);--> statement-breakpoint
CREATE INDEX `ix_purchases_member_date` ON `purchases` (`member_id`,`purchase_date`);--> statement-breakpoint
CREATE TABLE `redemptions` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`member_id` integer NOT NULL,
	`member_number` text NOT NULL,
	`points` integer NOT NULL,
	`description` text NOT NULL,
	`reference` text,
	`redeemed_on` text NOT NULL,
	`balance_after` integer NOT NULL,
	`allocations` text NOT NULL,
	`recorded_by` text NOT NULL,
	`created_at` text NOT NULL,
	FOREIGN KEY (`member_id`) REFERENCES `members`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE UNIQUE INDEX `ux_redemptions_reference` ON `redemptions` (`reference`);--> statement-breakpoint
CREATE INDEX `ix_redemptions_member_date` ON `redemptions` (`member_id`,`redeemed_on`);--> statement-breakpoint
CREATE TABLE `tiers` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`code` text NOT NULL,
	`name` text NOT NULL,
	`min_points` integer NOT NULL
);
--> statement-breakpoint
CREATE UNIQUE INDEX `ux_tiers_code` ON `tiers` (`code`);--> statement-breakpoint
CREATE UNIQUE INDEX `ux_tiers_min_points` ON `tiers` (`min_points`);
INSERT INTO `program_settings` (`id`, `version`, `expiry_months`, `expiry_notice_days`, `minimum_redemption`, `redemption_step`, `claim_window_days`) VALUES (1, 1, 12, 30, 100, 10, 90);
--> statement-breakpoint
INSERT INTO `tiers` (`code`, `name`, `min_points`, `version`) VALUES ('MEMBER', 'Member', 0, 1);

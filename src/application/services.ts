import { AuditService } from "./audit/audit-service.js";
import { CategoryService } from "./catalogue/category-service.js";
import { EarningRuleService } from "./earning/earning-rule-service.js";
import { DailyJobService } from "./jobs/daily-job-service.js";
import { MemberService } from "./members/member-service.js";
import { PurchaseService } from "./purchases/purchase-service.js";
import { RedemptionService } from "./redemptions/redemption-service.js";
import type { AppUnitOfWork, Repositories } from "./repositories.js";
import { SettingsService } from "./settings/settings-service.js";
import { TierService } from "./tiers/tier-service.js";

export interface Services {
  settings: SettingsService;
  categories: CategoryService;
  tiers: TierService;
  earningRules: EarningRuleService;
  members: MemberService;
  purchases: PurchaseService;
  redemptions: RedemptionService;
  dailyJob: DailyJobService;
  audit: AuditService<Repositories>;
}

export function createServices(uow: AppUnitOfWork): Services {
  return {
    settings: new SettingsService(uow),
    categories: new CategoryService(uow),
    tiers: new TierService(uow),
    earningRules: new EarningRuleService(uow),
    members: new MemberService(uow),
    purchases: new PurchaseService(uow),
    redemptions: new RedemptionService(uow),
    dailyJob: new DailyJobService(uow),
    audit: new AuditService(uow),
  };
}

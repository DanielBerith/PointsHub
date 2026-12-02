import type { DateOnly } from "../../domain/common/dates.js";
import { ProgramSettings } from "../../domain/settings/program-settings.js";
import { integer, object, parse } from "../common/validation.js";
import type { AppUnitOfWork } from "../repositories.js";
import { todayOf } from "../points/points-records.js";

export const updateSettingsRequest = object({
  expiryMonths: integer(1, ProgramSettings.MaxExpiryMonths),
  expiryNoticeDays: integer(0, ProgramSettings.MaxNoticeDays),
  minimumRedemption: integer(1, ProgramSettings.MaxRedemption),
  redemptionStep: integer(1, ProgramSettings.MaxRedemption),
  claimWindowDays: integer(0, ProgramSettings.MaxClaimWindowDays),
});

export interface SettingsDto {
  expiryMonths: number;
  expiryNoticeDays: number;
  minimumRedemption: number;
  redemptionStep: number;
  claimWindowDays: number;
  pointsEarnedTodayExpireOn: DateOnly;
  oldestClaimableDate: DateOnly;
}

export class SettingsService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  get(): SettingsDto {
    return this.#uow.read((tx) => toDto(tx.settings.get(), todayOf(tx)));
  }

  update(actor: string, input: unknown): Promise<SettingsDto> {
    const request = parse(updateSettingsRequest, input);
    return this.#uow.write(actor, (tx) => {
      const settings = tx.settings.get();
      settings.update(request);
      return toDto(settings, todayOf(tx));
    });
  }
}

function toDto(settings: ProgramSettings, today: DateOnly): SettingsDto {
  return { ...settings.terms, pointsEarnedTodayExpireOn: settings.expiryFor(today), oldestClaimableDate: settings.oldestClaimableDate(today) };
}

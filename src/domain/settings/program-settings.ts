import { addDays, addMonths, type DateOnly } from "../common/dates.js";
import { AggregateRoot } from "../common/entity.js";
import { BusinessRuleError } from "../common/errors.js";
import { Guard } from "../common/guard.js";
import { Money } from "../common/money.js";

export interface SettingsTerms {
  expiryMonths: number;
  expiryNoticeDays: number;
  minimumRedemption: number;
  redemptionStep: number;
  claimWindowDays: number;
}

export interface SettingsState extends SettingsTerms {
  id: number;
  version: number;
}

/** Changes apply from then on: points already earned keep the expiry date they were given. */
export class ProgramSettings extends AggregateRoot {
  static readonly SingletonId = 1;
  static readonly MaxExpiryMonths = 60;
  static readonly MaxNoticeDays = 90;
  static readonly MaxRedemption = 1_000_000;
  static readonly MaxClaimWindowDays = 365;
  static readonly ShortestMonthDays = 28;
  static readonly Defaults: Readonly<SettingsTerms> = {
    expiryMonths: 12,
    expiryNoticeDays: 30,
    minimumRedemption: 100,
    redemptionStep: 10,
    claimWindowDays: 90,
  };

  #terms: SettingsTerms;

  private constructor(state: SettingsState) {
    super(state.id, state.version);
    this.#terms = ProgramSettings.#checked(state);
  }

  static restore(state: SettingsState): ProgramSettings {
    return new ProgramSettings(state);
  }

  static of(terms: SettingsTerms = ProgramSettings.Defaults): ProgramSettings {
    return new ProgramSettings({ id: ProgramSettings.SingletonId, version: 0, ...terms });
  }

  get terms(): Readonly<SettingsTerms> {
    return this.#terms;
  }

  get expiryMonths(): number {
    return this.#terms.expiryMonths;
  }

  get expiryNoticeDays(): number {
    return this.#terms.expiryNoticeDays;
  }

  get minimumRedemption(): number {
    return this.#terms.minimumRedemption;
  }

  get redemptionStep(): number {
    return this.#terms.redemptionStep;
  }

  get claimWindowDays(): number {
    return this.#terms.claimWindowDays;
  }

  update(terms: SettingsTerms): void {
    this.#terms = ProgramSettings.#checked(terms);
  }

  expiryFor(earnedOn: DateOnly): DateOnly {
    return addMonths(earnedOn, this.expiryMonths);
  }

  oldestClaimableDate(today: DateOnly): DateOnly {
    return addDays(today, -this.claimWindowDays);
  }

  ensureClaimable(purchaseDate: DateOnly, today: DateOnly): void {
    if (purchaseDate > today) {
      throw new BusinessRuleError("purchase_in_future", "A purchase cannot be dated in the future.");
    }
    if (purchaseDate < this.oldestClaimableDate(today)) {
      throw new BusinessRuleError(
        "purchase_too_old",
        `Purchases can be recorded up to ${this.claimWindowDays} days after they are made; this one was made on ${purchaseDate}.`,
      );
    }
  }

  ensureRedeemable(points: number): void {
    if (points < this.minimumRedemption) {
      throw new BusinessRuleError("redemption_below_minimum", `At least ${Money.points(this.minimumRedemption)} must be redeemed at a time.`);
    }
    if (points % this.redemptionStep !== 0) {
      throw new BusinessRuleError("redemption_not_in_steps", `Points are redeemed in multiples of ${this.redemptionStep}.`);
    }
  }

  static #checked(terms: SettingsTerms): SettingsTerms {
    const expiryMonths = whole(terms.expiryMonths, "Expiry months", 1, ProgramSettings.MaxExpiryMonths);
    const expiryNoticeDays = whole(terms.expiryNoticeDays, "Expiry notice days", 0, ProgramSettings.MaxNoticeDays);
    const redemptionStep = whole(terms.redemptionStep, "Redemption step", 1, ProgramSettings.MaxRedemption);
    const minimumRedemption = whole(terms.minimumRedemption, "Minimum redemption", 1, ProgramSettings.MaxRedemption);
    if (minimumRedemption % redemptionStep !== 0) {
      throw new BusinessRuleError(
        "minimum_not_in_steps",
        `The minimum redemption of ${Money.points(minimumRedemption)} is not a multiple of the redemption step of ${Money.points(redemptionStep)}.`,
      );
    }
    const claimWindowDays = whole(terms.claimWindowDays, "Claim window days", 0, ProgramSettings.MaxClaimWindowDays);
    const longest = expiryMonths * ProgramSettings.ShortestMonthDays;
    if (claimWindowDays >= longest) {
      throw new BusinessRuleError(
        "claim_window_too_long",
        `A claim window of ${claimWindowDays} days could record purchases whose points had already expired; keep it under ${longest} days.`,
      );
    }
    return { expiryMonths, expiryNoticeDays, minimumRedemption, redemptionStep, claimWindowDays };
  }
}

function whole(value: number, field: string, min: number, max: number): number {
  return Guard.range(Number.isInteger(value) ? value : Number.NaN, field, min, max);
}

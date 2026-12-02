import type { DateOnly } from "../common/dates.js";
import { AggregateRoot } from "../common/entity.js";
import { BusinessRuleError } from "../common/errors.js";
import { Formats } from "../common/formats.js";
import { Guard } from "../common/guard.js";
import { Money } from "../common/money.js";
import { hasAtMostDecimals } from "../common/numbers.js";
import { StatusTransitions } from "../common/status-transitions.js";

export const RuleStatuses = ["Draft", "Active", "Retired"] as const;
export type RuleStatus = (typeof RuleStatuses)[number];

export const EarningRate = {
  /**
   * Whole points: amount x multiplier / spend per point, rounded down. It is worked out in cents and hundredths, so an
   * exact result stays exact: 100.00 at one point per 3.00 x 3 is 100 points, not 99.
   */
  points(amount: number, spendPerPoint: number, multiplier: number): number {
    if (amount <= 0) {
      return 0;
    }
    const numerator = Math.round(amount * 100) * Math.round(multiplier * 100);
    const denominator = Math.round(spendPerPoint * 100) * 100;
    return (numerator - (numerator % denominator)) / denominator;
  },

  describe(spendPerPoint: number, multiplier: number): string {
    return multiplier === 0 ? "earns no points" : `1 point per ${Money.format(spendPerPoint)} x ${Formats.number(multiplier)}`;
  },
};

export interface RuleTerms {
  name: string;
  categoryId: number | null;
  spendPerPoint: number;
  multiplier: number;
  validFrom: DateOnly;
  validTo: DateOnly | null;
}

export interface EarningRuleState extends RuleTerms {
  id: number;
  version: number;
  code: string;
  status: RuleStatus;
  createdAt: Date;
  activatedAt: Date | null;
  retiredOn: DateOnly | null;
}

/**
 * One point for every <spendPerPoint> spent, times the <multiplier>, for one category or for all. A retired rule still
 * applies to purchases made before the day it was retired, so late claims earn what they would have then.
 */
export class EarningRule extends AggregateRoot {
  static readonly CodeMaxLength = 30;
  static readonly NameMaxLength = 100;
  static readonly MaxSpendPerPoint = 1_000;
  static readonly MaxMultiplier = 10;
  static readonly Transitions = new StatusTransitions<RuleStatus>("Earning rule", RuleStatuses).allow("Draft", "Active").allow("Active", "Retired");

  readonly code: string;
  readonly createdAt: Date;
  #state: EarningRuleState;

  private constructor(state: EarningRuleState) {
    super(state.id, state.version);
    this.code = state.code;
    this.createdAt = state.createdAt;
    this.#state = { ...state };
  }

  static create(code: string, terms: RuleTerms, now: Date): EarningRule {
    const checkedCode = Guard.code(code, "Code", EarningRule.CodeMaxLength);
    return new EarningRule({
      id: 0,
      version: 0,
      code: checkedCode,
      ...checkTerms(terms),
      status: "Draft",
      createdAt: now,
      activatedAt: null,
      retiredOn: null,
    });
  }

  static restore(state: EarningRuleState): EarningRule {
    return new EarningRule(state);
  }

  get state(): Readonly<EarningRuleState> {
    return this.#state;
  }

  get name(): string {
    return this.#state.name;
  }

  get categoryId(): number | null {
    return this.#state.categoryId;
  }

  get spendPerPoint(): number {
    return this.#state.spendPerPoint;
  }

  get multiplier(): number {
    return this.#state.multiplier;
  }

  get validFrom(): DateOnly {
    return this.#state.validFrom;
  }

  get validTo(): DateOnly | null {
    return this.#state.validTo;
  }

  get status(): RuleStatus {
    return this.#state.status;
  }

  get isGeneral(): boolean {
    return this.#state.categoryId === null;
  }

  get allowedTransitions(): RuleStatus[] {
    return EarningRule.Transitions.allowedFrom(this.status);
  }

  appliesOn(date: DateOnly): boolean {
    const { validFrom, validTo, status, retiredOn } = this.#state;
    return (
      date >= validFrom && (validTo === null || date <= validTo) && (status === "Active" || (status === "Retired" && retiredOn !== null && date < retiredOn))
    );
  }

  pointsFor(amount: number): number {
    return EarningRate.points(amount, this.spendPerPoint, this.multiplier);
  }

  describe(): string {
    return EarningRate.describe(this.spendPerPoint, this.multiplier);
  }

  update(terms: RuleTerms): void {
    if (this.status !== "Draft") {
      throw new BusinessRuleError("rule_not_draft", `Earning rule ${this.code} is ${this.status}; only a draft can be changed.`);
    }
    Object.assign(this.#state, checkTerms(terms));
  }

  /** <active> are the other active rules; one for the same categories starting the same day would leave purchases without a clear rule. */
  activate(active: readonly EarningRule[], today: DateOnly, now: Date): void {
    EarningRule.Transitions.ensureCanTransition(this.status, "Active");
    const end = this.validTo;
    if (end !== null && end < today) {
      throw new BusinessRuleError("rule_expired", `Earning rule ${this.code} ended on ${end} and cannot be activated.`);
    }
    const clash = active.find((r) => r !== this && r.id !== this.id && r.categoryId === this.categoryId && r.validFrom === this.validFrom);
    if (clash) {
      throw new BusinessRuleError(
        "rule_conflict",
        `Earning rule ${clash.code} is already active for the same ${this.isGeneral ? "categories" : "category"} from ${this.validFrom}.`,
      );
    }
    this.#state.status = "Active";
    this.#state.activatedAt = now;
  }

  retire(today: DateOnly): void {
    EarningRule.Transitions.ensureCanTransition(this.status, "Retired");
    this.#state.status = "Retired";
    this.#state.retiredOn = today;
  }
}

function checkTerms(terms: RuleTerms): RuleTerms {
  if (terms.validTo !== null && terms.validTo < terms.validFrom) {
    throw new BusinessRuleError("invalid_validity", "The end date must be on or after the start date.");
  }
  const spend = terms.spendPerPoint;
  if (!(spend >= 0.01 && spend <= EarningRule.MaxSpendPerPoint) || !hasAtMostDecimals(spend, Money.Decimals)) {
    throw new BusinessRuleError(
      "invalid_spend_per_point",
      `The spend per point must be from 0.01 to ${Money.format(EarningRule.MaxSpendPerPoint)}, in cents.`,
    );
  }
  const multiplier = terms.multiplier;
  if (!(multiplier >= 0 && multiplier <= EarningRule.MaxMultiplier) || !hasAtMostDecimals(multiplier, 2)) {
    throw new BusinessRuleError("invalid_multiplier", `The multiplier must be from 0 to ${EarningRule.MaxMultiplier}, with at most 2 decimals.`);
  }
  return {
    name: Guard.text(terms.name, "Name", EarningRule.NameMaxLength),
    categoryId: terms.categoryId,
    spendPerPoint: spend,
    multiplier,
    validFrom: terms.validFrom,
    validTo: terms.validTo,
  };
}

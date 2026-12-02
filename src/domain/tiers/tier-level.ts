import { AggregateRoot } from "../common/entity.js";
import { BusinessRuleError } from "../common/errors.js";
import { Guard } from "../common/guard.js";
import { Money } from "../common/money.js";

export interface TierState {
  id: number;
  version: number;
  code: string;
  name: string;
  minPoints: number;
}

export class TierLevel extends AggregateRoot {
  static readonly CodeMaxLength = 20;
  static readonly NameMaxLength = 100;
  static readonly MaxThreshold = 10_000_000;

  readonly code: string;
  #name: string;
  #minPoints: number;

  private constructor(state: TierState) {
    super(state.id, state.version);
    this.code = state.code;
    this.#name = state.name;
    this.#minPoints = state.minPoints;
  }

  static create(code: string, name: string, minPoints: number): TierLevel {
    const tier = new TierLevel({ id: 0, version: 0, code: Guard.code(code, "Code", TierLevel.CodeMaxLength), name: "", minPoints: 0 });
    tier.change(name, minPoints);
    return tier;
  }

  static restore(state: TierState): TierLevel {
    return new TierLevel(state);
  }

  get name(): string {
    return this.#name;
  }

  get minPoints(): number {
    return this.#minPoints;
  }

  get isBase(): boolean {
    return this.#minPoints === 0;
  }

  change(name: string, minPoints: number): void {
    const text = Guard.text(name, "Name", TierLevel.NameMaxLength);
    this.#minPoints = Guard.range(Number.isInteger(minPoints) ? minPoints : Number.NaN, "Minimum points", 0, TierLevel.MaxThreshold);
    this.#name = text;
  }
}

export interface NextTier {
  next: TierLevel | null;
  pointsNeeded: number;
}

export const TierLadder = {
  MaxTiers: 10,

  validate(tiers: readonly TierLevel[]): void {
    if (tiers.length > TierLadder.MaxTiers) {
      throw new BusinessRuleError("too_many_tiers", `The programme has at most ${TierLadder.MaxTiers} tiers.`);
    }
    if (tiers.filter((t) => t.isBase).length !== 1) {
      throw new BusinessRuleError("base_tier_required", "Exactly one tier starts at 0 points; it is the tier every member starts in.");
    }
    const seen = new Map<number, TierLevel>();
    for (const tier of tiers) {
      const other = seen.get(tier.minPoints);
      if (other) {
        const codes = [other.code, tier.code].sort();
        throw new BusinessRuleError("duplicate_threshold", `Tiers ${codes.join(" and ")} both start at ${Money.points(tier.minPoints)}.`);
      }
      seen.set(tier.minPoints, tier);
    }
  },

  tierFor(earnedLast12Months: number, tiers: readonly TierLevel[]): TierLevel {
    let best: TierLevel | undefined;
    for (const tier of tiers) {
      if (tier.minPoints <= earnedLast12Months && (!best || tier.minPoints > best.minPoints)) {
        best = tier;
      }
    }
    if (!best) {
      throw new Error("The programme has no base tier.");
    }
    return best;
  },

  nextTier(earnedLast12Months: number, tiers: readonly TierLevel[]): NextTier {
    let next: TierLevel | null = null;
    for (const tier of tiers) {
      if (tier.minPoints > earnedLast12Months && (!next || tier.minPoints < next.minPoints)) {
        next = tier;
      }
    }
    return { next, pointsNeeded: next ? next.minPoints - earnedLast12Months : 0 };
  },
};

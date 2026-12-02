import { Entity } from "../common/entity.js";
import { Money } from "../common/money.js";
import { EarningRate } from "../earning/earning-rule.js";
import type { LineEarning } from "../earning/earning-calculator.js";
import type { ReversalResult } from "../points/points-account.js";

export interface PurchaseLineState {
  lineNumber: number;
  categoryId: number;
  categoryCode: string;
  amount: number;
  returnedAmount: number;
  ruleId: number | null;
  ruleCode: string | null;
  spendPerPoint: number | null;
  multiplier: number | null;
  points: number;
  reversedPoints: number;
  explanation: string;
}

/**
 * A category and an amount, with a copy of the earning rate that applied. Keeping the rate means a return reverses
 * exactly what the line earned, even after the rule has changed or been retired.
 */
export class PurchaseLine extends Entity {
  static readonly ExplanationMaxLength = 300;

  readonly state: Readonly<PurchaseLineState>;
  #returnedAmount: number;
  #reversedPoints: number;

  constructor(id: number, state: PurchaseLineState) {
    super(id);
    this.state = { ...state };
    this.#returnedAmount = state.returnedAmount;
    this.#reversedPoints = state.reversedPoints;
  }

  static fromEarning(earning: LineEarning, categoryCode: string): PurchaseLine {
    const max = PurchaseLine.ExplanationMaxLength;
    return new PurchaseLine(0, {
      lineNumber: earning.lineNumber,
      categoryId: earning.categoryId,
      categoryCode,
      amount: earning.amount,
      returnedAmount: 0,
      ruleId: earning.rule?.id ?? null,
      ruleCode: earning.rule?.code ?? null,
      spendPerPoint: earning.rule?.spendPerPoint ?? null,
      multiplier: earning.rule?.multiplier ?? null,
      points: earning.points,
      reversedPoints: 0,
      explanation: earning.explanation.length > max ? earning.explanation.slice(0, max) : earning.explanation,
    });
  }

  get lineNumber(): number {
    return this.state.lineNumber;
  }

  get amount(): number {
    return this.state.amount;
  }

  get points(): number {
    return this.state.points;
  }

  get returnedAmount(): number {
    return this.#returnedAmount;
  }

  get reversedPoints(): number {
    return this.#reversedPoints;
  }

  get remainingAmount(): number {
    return Money.round(this.amount - this.#returnedAmount);
  }

  get netPoints(): number {
    return this.points - this.#reversedPoints;
  }

  pointsFor(amount: number): number {
    const { spendPerPoint, multiplier } = this.state;
    return spendPerPoint === null || multiplier === null ? 0 : EarningRate.points(amount, spendPerPoint, multiplier);
  }

  recordReturn(amount: number, points: number): void {
    this.#returnedAmount = Money.round(this.#returnedAmount + amount);
    this.#reversedPoints += points;
  }
}

export interface ReturnedLine {
  lineNumber: number;
  categoryCode: string;
  amount: number;
  points: number;
}

export interface PurchaseReturnState {
  returnDate: string;
  reason: string | null;
  lines: readonly ReturnedLine[];
  amount: number;
  pointsReversed: number;
  pointsFromPurchase: number;
  pointsWrittenOff: number;
  pointsFromOtherPoints: number;
  pointsOwed: number;
  recordedBy: string;
  recordedAt: Date;
}

export class PurchaseReturn extends Entity {
  static readonly ReasonMaxLength = 300;

  #state: PurchaseReturnState;

  constructor(id: number, state: PurchaseReturnState) {
    super(id);
    this.#state = { ...state, lines: state.lines.map((l) => ({ ...l })) };
  }

  static record(returnDate: string, reason: string | null, lines: readonly ReturnedLine[], recordedBy: string, now: Date): PurchaseReturn {
    return new PurchaseReturn(0, {
      returnDate,
      reason,
      lines,
      amount: Money.round(lines.reduce((total, l) => total + l.amount, 0)),
      pointsReversed: lines.reduce((total, l) => total + l.points, 0),
      pointsFromPurchase: 0,
      pointsWrittenOff: 0,
      pointsFromOtherPoints: 0,
      pointsOwed: 0,
      recordedBy,
      recordedAt: now,
    });
  }

  get state(): Readonly<PurchaseReturnState> {
    return this.#state;
  }

  get amount(): number {
    return this.#state.amount;
  }

  get pointsReversed(): number {
    return this.#state.pointsReversed;
  }

  settle(result: ReversalResult): void {
    if (result.reversed !== this.pointsReversed) {
      throw new Error(`The return reverses ${this.pointsReversed} points, not ${result.reversed}.`);
    }
    this.#state.pointsFromPurchase = result.fromPurchase;
    this.#state.pointsWrittenOff = result.writtenOff;
    this.#state.pointsFromOtherPoints = result.fromOtherPoints;
    this.#state.pointsOwed = result.owed;
  }
}

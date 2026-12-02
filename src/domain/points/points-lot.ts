import { addMonths, type DateOnly } from "../common/dates.js";
import { AggregateRoot } from "../common/entity.js";

export interface LotState {
  id: number;
  version: number;
  memberId: number;
  purchaseId: number | null;
  earnedOn: DateOnly;
  expiresOn: DateOnly;
  points: number;
  remaining: number;
  expiredPoints: number;
  reversedPoints: number;
  writtenOffPoints: number;
  noticeSentOn: DateOnly | null;
  createdAt: Date;
}

export class PointsLot extends AggregateRoot {
  readonly memberId: number;
  readonly purchaseId: number | null;
  readonly earnedOn: DateOnly;
  /** The first day the points can no longer be used. */
  readonly expiresOn: DateOnly;
  readonly points: number;
  #state: LotState;

  private constructor(state: LotState) {
    super(state.id, state.version);
    this.memberId = state.memberId;
    this.purchaseId = state.purchaseId;
    this.earnedOn = state.earnedOn;
    this.expiresOn = state.expiresOn;
    this.points = state.points;
    this.#state = { ...state };
  }

  static create(memberId: number, purchaseId: number | null, earnedOn: DateOnly, expiresOn: DateOnly, points: number, now: Date): PointsLot {
    return new PointsLot({
      id: 0,
      version: 0,
      memberId,
      purchaseId,
      earnedOn,
      expiresOn,
      points,
      remaining: points,
      expiredPoints: 0,
      reversedPoints: 0,
      writtenOffPoints: 0,
      noticeSentOn: null,
      createdAt: now,
    });
  }

  static restore(state: LotState): PointsLot {
    return new PointsLot(state);
  }

  get state(): Readonly<LotState> {
    return this.#state;
  }

  get remaining(): number {
    return this.#state.remaining;
  }

  get expiredPoints(): number {
    return this.#state.expiredPoints;
  }

  get reversedPoints(): number {
    return this.#state.reversedPoints;
  }

  get noticeSentOn(): DateOnly | null {
    return this.#state.noticeSentOn;
  }

  get netPoints(): number {
    return this.points - this.#state.reversedPoints;
  }

  take(points: number): void {
    if (points < 0 || points > this.remaining) {
      throw new Error(`Cannot take ${points} points from a lot with ${this.remaining} left.`);
    }
    this.#state.remaining -= points;
  }

  expire(): number {
    const points = this.remaining;
    this.#state.expiredPoints += points;
    this.#state.remaining = 0;
    return points;
  }

  markReversed(points: number): void {
    if (points < 0 || this.#state.reversedPoints + points > this.points) {
      throw new Error(`Cannot reverse ${points} more points of a lot of ${this.points}.`);
    }
    this.#state.reversedPoints += points;
  }

  writeOffExpired(points: number): number {
    const written = Math.min(points, this.#state.expiredPoints - this.#state.writtenOffPoints);
    this.#state.writtenOffPoints += written;
    return written;
  }

  markNoticeSent(today: DateOnly): void {
    this.#state.noticeSentOn = today;
  }
}

export const EarningWindow = {
  Months: 12,

  /** The last day before the window: points earned on or before it no longer count. */
  closedBefore(today: DateOnly): DateOnly {
    return addMonths(today, -EarningWindow.Months);
  },

  earnedLast12Months(lots: readonly PointsLot[], today: DateOnly): number {
    const cutOff = EarningWindow.closedBefore(today);
    return lots.filter((l) => l.earnedOn > cutOff).reduce((total, l) => total + l.netPoints, 0);
  },
};

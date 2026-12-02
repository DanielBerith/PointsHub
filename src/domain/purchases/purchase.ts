import type { DateOnly } from "../common/dates.js";
import { AggregateRoot } from "../common/entity.js";
import { BusinessRuleError, InvalidStatusTransitionError, NotFoundError } from "../common/errors.js";
import { Guard } from "../common/guard.js";
import { Money } from "../common/money.js";
import { StatusTransitions } from "../common/status-transitions.js";
import type { LineEarning } from "../earning/earning-calculator.js";
import type { Member } from "../members/member.js";
import type { PointsEarned } from "../points/points-events.js";
import { PurchaseLine, PurchaseReturn } from "./purchase-line.js";
import { ReturnCalculator, type ReturnLineRequest } from "./return-calculator.js";

export const PurchaseStatuses = ["Recorded", "PartlyReturned", "Returned"] as const;
export type PurchaseStatus = (typeof PurchaseStatuses)[number];

export interface PurchaseState {
  id: number;
  version: number;
  memberId: number;
  memberNumber: string;
  reference: string;
  purchaseDate: DateOnly;
  status: PurchaseStatus;
  totalAmount: number;
  returnedAmount: number;
  pointsEarned: number;
  pointsReversed: number;
  expiresOn: DateOnly;
  recordedBy: string;
  createdAt: Date;
}

export interface NewPurchase {
  reference: string;
  purchaseDate: DateOnly;
  earnings: readonly LineEarning[];
  categoryCodes: ReadonlyMap<number, string>;
  expiresOn: DateOnly;
  recordedBy: string;
}

export class Purchase extends AggregateRoot {
  static readonly ReferenceMaxLength = 40;
  static readonly MaxLines = 50;
  static readonly Transitions = new StatusTransitions<PurchaseStatus>("Purchase", PurchaseStatuses)
    .allow("Recorded", "PartlyReturned", "Returned")
    .allow("PartlyReturned", "PartlyReturned", "Returned");

  #state: PurchaseState;
  readonly #lines: PurchaseLine[];
  readonly #returns: PurchaseReturn[];

  private constructor(state: PurchaseState, lines: PurchaseLine[], returns: PurchaseReturn[]) {
    super(state.id, state.version);
    this.#state = { ...state };
    this.#lines = lines;
    this.#returns = returns;
  }

  static record(member: Member, purchase: NewPurchase, now: Date): Purchase {
    member.ensureActive("earn points");
    const { earnings, categoryCodes } = purchase;
    if (earnings.length === 0 || earnings.length > Purchase.MaxLines) {
      throw new BusinessRuleError("invalid_lines", `A purchase has from 1 to ${Purchase.MaxLines} lines.`);
    }
    const reference = Guard.code(purchase.reference, "Reference", Purchase.ReferenceMaxLength);
    const lines = earnings.map((earning) => {
      Money.amount(earning.amount, `The amount of line ${earning.lineNumber}`);
      const code = categoryCodes.get(earning.categoryId);
      if (code === undefined) {
        throw new NotFoundError("Category", earning.categoryId);
      }
      return PurchaseLine.fromEarning(earning, code);
    });
    const created = new Purchase(
      {
        id: 0,
        version: 0,
        memberId: member.id,
        memberNumber: member.number,
        reference,
        purchaseDate: purchase.purchaseDate,
        status: "Recorded",
        totalAmount: Money.round(lines.reduce((total, l) => total + l.amount, 0)),
        returnedAmount: 0,
        pointsEarned: lines.reduce((total, l) => total + l.points, 0),
        pointsReversed: 0,
        expiresOn: purchase.expiresOn,
        recordedBy: purchase.recordedBy,
        createdAt: now,
      },
      lines,
      [],
    );
    if (created.pointsEarned > 0) {
      const s = created.#state;
      created.raise(
        (): PointsEarned => ({
          type: "PointsEarned",
          occurredAt: now,
          purchaseId: created.id,
          memberId: s.memberId,
          memberNumber: s.memberNumber,
          reference: s.reference,
          points: s.pointsEarned,
          expiresOn: s.expiresOn,
        }),
      );
    }
    return created;
  }

  static restore(state: PurchaseState, lines: PurchaseLine[], returns: PurchaseReturn[]): Purchase {
    return new Purchase(state, lines, returns);
  }

  get state(): Readonly<PurchaseState> {
    return this.#state;
  }

  get memberId(): number {
    return this.#state.memberId;
  }

  get reference(): string {
    return this.#state.reference;
  }

  get status(): PurchaseStatus {
    return this.#state.status;
  }

  get pointsEarned(): number {
    return this.#state.pointsEarned;
  }

  get expiresOn(): DateOnly {
    return this.#state.expiresOn;
  }

  get lines(): readonly PurchaseLine[] {
    return this.#lines;
  }

  get returns(): readonly PurchaseReturn[] {
    return this.#returns;
  }

  get netPoints(): number {
    return this.#state.pointsEarned - this.#state.pointsReversed;
  }

  get allowedTransitions(): PurchaseStatus[] {
    return Purchase.Transitions.allowedFrom(this.status);
  }

  /**
   * Records goods taken back: the given amounts, or everything not yet returned. The caller reverses the new
   * return's points on the member's points account and settles it.
   */
  recordReturn(lines: readonly ReturnLineRequest[] | null, returnDate: DateOnly, reason: string | null, today: DateOnly, recordedBy: string, now: Date): PurchaseReturn {
    if (Purchase.Transitions.isFinal(this.status)) {
      throw new InvalidStatusTransitionError(Purchase.Transitions.entityName, this.status, "Returned");
    }
    if (returnDate < this.#state.purchaseDate) {
      throw new BusinessRuleError("return_before_purchase", `A return cannot be dated before the purchase on ${this.#state.purchaseDate}.`);
    }
    if (returnDate > today) {
      throw new BusinessRuleError("return_in_future", "A return cannot be dated in the future.");
    }
    const returned = ReturnCalculator.calculate(this.#lines, this.reference, lines);
    const purchaseReturn = PurchaseReturn.record(returnDate, Guard.optionalText(reason, "Reason", PurchaseReturn.ReasonMaxLength), returned, recordedBy, now);
    for (const item of returned) {
      this.#lines.find((l) => l.lineNumber === item.lineNumber)?.recordReturn(item.amount, item.points);
    }
    this.#returns.push(purchaseReturn);
    this.#state.returnedAmount = Money.round(this.#state.returnedAmount + purchaseReturn.amount);
    this.#state.pointsReversed += purchaseReturn.pointsReversed;
    const status: PurchaseStatus = this.#lines.every((l) => l.remainingAmount === 0) ? "Returned" : "PartlyReturned";
    Purchase.Transitions.ensureCanTransition(this.status, status);
    this.#state.status = status;
    return purchaseReturn;
  }
}

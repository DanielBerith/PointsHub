import type { DateOnly } from "../common/dates.js";
import { AggregateRoot } from "../common/entity.js";
import { BusinessRuleError } from "../common/errors.js";
import { Guard } from "../common/guard.js";
import { StatusTransitions } from "../common/status-transitions.js";
import type { PointsExpiring, TierChanged } from "../points/points-events.js";
import type { TierLevel } from "../tiers/tier-level.js";

export const MemberStatuses = ["Active", "Suspended", "Closed"] as const;
export type MemberStatus = (typeof MemberStatuses)[number];

export interface TierMove {
  from: string;
  to: string;
  isUpgrade: boolean;
}

export interface MemberState {
  id: number;
  version: number;
  number: string;
  name: string;
  joinedOn: DateOnly;
  status: MemberStatus;
  statusReason: string | null;
  statusChangedOn: DateOnly | null;
  tierId: number;
  tierCode: string;
  tierSince: DateOnly;
  availablePoints: number;
  owedPoints: number;
  createdAt: Date;
}

/** The points themselves are held in lots, one per purchase, used and expired oldest first. */
export class Member extends AggregateRoot {
  static readonly NumberMaxLength = 20;
  static readonly NameMaxLength = 100;
  static readonly ReasonMaxLength = 300;
  static readonly Transitions = new StatusTransitions<MemberStatus>("Member", MemberStatuses)
    .allow("Active", "Suspended", "Closed")
    .allow("Suspended", "Active", "Closed");

  readonly number: string;
  readonly joinedOn: DateOnly;
  readonly createdAt: Date;
  #state: MemberState;

  private constructor(state: MemberState) {
    super(state.id, state.version);
    this.number = state.number;
    this.joinedOn = state.joinedOn;
    this.createdAt = state.createdAt;
    this.#state = { ...state };
  }

  static create(number: string, name: string, joinedOn: DateOnly, baseTier: TierLevel, now: Date): Member {
    if (!baseTier.isBase) {
      throw new Error("A new member starts in the base tier.");
    }
    const checkedNumber = Guard.code(number, "Number", Member.NumberMaxLength);
    return new Member({
      id: 0,
      version: 0,
      number: checkedNumber,
      name: Guard.text(name, "Name", Member.NameMaxLength),
      joinedOn,
      status: "Active",
      statusReason: null,
      statusChangedOn: null,
      tierId: baseTier.id,
      tierCode: baseTier.code,
      tierSince: joinedOn,
      availablePoints: 0,
      owedPoints: 0,
      createdAt: now,
    });
  }

  static restore(state: MemberState): Member {
    return new Member(state);
  }

  get state(): Readonly<MemberState> {
    return this.#state;
  }

  get name(): string {
    return this.#state.name;
  }

  get status(): MemberStatus {
    return this.#state.status;
  }

  get tierId(): number {
    return this.#state.tierId;
  }

  get tierCode(): string {
    return this.#state.tierCode;
  }

  get availablePoints(): number {
    return this.#state.availablePoints;
  }

  /** Points reversed by returns after they had been spent; the next points earned settle them first. */
  get owedPoints(): number {
    return this.#state.owedPoints;
  }

  get allowedTransitions(): MemberStatus[] {
    return Member.Transitions.allowedFrom(this.status);
  }

  rename(name: string): void {
    this.#state.name = Guard.text(name, "Name", Member.NameMaxLength);
  }

  suspend(reason: string | null, today: DateOnly): void {
    this.#changeStatus("Suspended", reason, today);
  }

  reactivate(today: DateOnly): void {
    this.#changeStatus("Active", null, today);
  }

  close(reason: string | null, today: DateOnly): void {
    this.#changeStatus("Closed", reason, today);
  }

  ensureActive(action: string): void {
    if (this.status === "Suspended") {
      throw new BusinessRuleError("member_suspended", `Member ${this.number} is suspended and cannot ${action}.`);
    }
    if (this.status === "Closed") {
      throw new BusinessRuleError("member_closed", `Member ${this.number} is closed and cannot ${action}.`);
    }
  }

  moveToTier(tier: TierLevel, earnedLast12Months: number, tiers: readonly TierLevel[], today: DateOnly, now: Date): TierMove | null {
    if (tier.id === this.tierId) {
      return null;
    }
    const from = tiers.find((t) => t.id === this.tierId);
    const move: TierMove = { from: this.tierCode, to: tier.code, isUpgrade: !from || tier.minPoints > from.minPoints };
    this.#setTier(tier, today);
    this.raise(
      (): TierChanged => ({
        type: "TierChanged",
        occurredAt: now,
        memberId: this.id,
        memberNumber: this.number,
        fromTier: move.from,
        toTier: move.to,
        earnedLast12Months,
        isUpgrade: move.isUpgrade,
      }),
    );
    return move;
  }

  /** A closed membership whose tier was removed moves without a tier change being announced. */
  reassignClosed(tier: TierLevel, today: DateOnly): void {
    if (this.status !== "Closed") {
      throw new Error("Only a closed membership is reassigned without a tier change.");
    }
    this.#setTier(tier, today);
  }

  noticeExpiring(points: number, expiresOn: DateOnly, now: Date): void {
    this.raise(
      (): PointsExpiring => ({ type: "PointsExpiring", occurredAt: now, memberId: this.id, memberNumber: this.number, points, expiresOn }),
    );
  }

  setBalance(available: number, owed: number): void {
    this.#state.availablePoints = available;
    this.#state.owedPoints = owed;
  }

  #setTier(tier: TierLevel, today: DateOnly): void {
    this.#state.tierId = tier.id;
    this.#state.tierCode = tier.code;
    this.#state.tierSince = today;
  }

  #changeStatus(to: MemberStatus, reason: string | null, today: DateOnly): void {
    Member.Transitions.ensureCanTransition(this.status, to);
    const checked = Guard.optionalText(reason, "Reason", Member.ReasonMaxLength);
    this.#state.status = to;
    this.#state.statusReason = checked;
    this.#state.statusChangedOn = today;
  }
}

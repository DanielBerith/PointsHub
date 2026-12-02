import type { DateOnly } from "../common/dates.js";
import { AggregateRoot } from "../common/entity.js";
import { Guard } from "../common/guard.js";
import type { Member } from "../members/member.js";
import type { LotAllocation, PointsAccount } from "../points/points-account.js";
import type { ProgramSettings } from "../settings/program-settings.js";

export interface RedemptionState {
  id: number;
  version: number;
  memberId: number;
  memberNumber: string;
  points: number;
  description: string;
  reference: string | null;
  redeemedOn: DateOnly;
  balanceAfter: number;
  allocations: readonly LotAllocation[];
  recordedBy: string;
  createdAt: Date;
}

export interface RedeemRequest {
  points: number;
  description: string;
  reference: string | null;
  today: DateOnly;
  recordedBy: string;
}

export class Redemption extends AggregateRoot {
  static readonly DescriptionMaxLength = 200;
  static readonly ReferenceMaxLength = 40;

  readonly state: Readonly<RedemptionState>;

  private constructor(state: RedemptionState) {
    super(state.id, state.version);
    this.state = { ...state, allocations: state.allocations.map((a) => ({ ...a })) };
  }

  static redeem(member: Member, account: PointsAccount, settings: ProgramSettings, request: RedeemRequest, now: Date): Redemption {
    member.ensureActive("redeem points");
    settings.ensureRedeemable(request.points);
    const description = Guard.text(request.description, "Description", Redemption.DescriptionMaxLength);
    const reference = request.reference === null ? null : Guard.code(request.reference, "Reference", Redemption.ReferenceMaxLength);
    const allocations = account.redeem(request.points, request.today, reference, `Redeemed: ${description}`, now);
    return new Redemption({
      id: 0,
      version: 0,
      memberId: member.id,
      memberNumber: member.number,
      points: request.points,
      description,
      reference,
      redeemedOn: request.today,
      balanceAfter: member.availablePoints,
      allocations,
      recordedBy: request.recordedBy,
      createdAt: now,
    });
  }

  static restore(state: RedemptionState): Redemption {
    return new Redemption(state);
  }

  get reference(): string | null {
    return this.state.reference;
  }
}

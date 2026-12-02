import type { DateOnly } from "../common/dates.js";
import type { DomainEvent } from "../common/entity.js";

export interface PointsEarned extends DomainEvent {
  readonly type: "PointsEarned";
  readonly purchaseId: number;
  readonly memberId: number;
  readonly memberNumber: string;
  readonly reference: string;
  readonly points: number;
  readonly expiresOn: DateOnly;
}

export interface PointsExpiring extends DomainEvent {
  readonly type: "PointsExpiring";
  readonly memberId: number;
  readonly memberNumber: string;
  readonly points: number;
  readonly expiresOn: DateOnly;
}

export interface TierChanged extends DomainEvent {
  readonly type: "TierChanged";
  readonly memberId: number;
  readonly memberNumber: string;
  readonly fromTier: string;
  readonly toTier: string;
  readonly earnedLast12Months: number;
  readonly isUpgrade: boolean;
}

import { z } from "zod";
import type { DateOnly } from "../../domain/common/dates.js";
import type { LotAllocation } from "../../domain/points/points-account.js";
import { Redemption } from "../../domain/redemptions/redemption.js";
import { ProgramSettings } from "../../domain/settings/program-settings.js";
import { ConflictError } from "../common/errors.js";
import { mapPage, type Paged } from "../common/paging.js";
import { checkDateRange, id, integer, object, optionalText, pagingShape, parse, query, text } from "../common/validation.js";
import { Entities } from "../names.js";
import { accountFor, storeAccount, todayOf } from "../points/points-records.js";
import { found, type AppUnitOfWork } from "../repositories.js";

export const createRedemptionRequest = object({
  memberId: id(),
  points: integer(1, ProgramSettings.MaxRedemption),
  description: text(Redemption.DescriptionMaxLength),
  reference: optionalText(Redemption.ReferenceMaxLength),
});

export const redemptionQuery = z
  .object({ memberId: query.id(), search: query.text(), from: query.date(), to: query.date(), ...pagingShape })
  .superRefine((value, ctx) => checkDateRange(value.from, value.to, ctx, "to", "from"));

export interface RedemptionDto {
  id: number;
  memberId: number;
  memberNumber: string;
  points: number;
  description: string;
  reference: string | null;
  redeemedOn: DateOnly;
  balanceAfter: number;
  allocations: LotAllocation[];
  recordedBy: string;
  createdAt: Date;
}

export class RedemptionService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<RedemptionDto> {
    const filter = parse(redemptionQuery, input);
    return this.#uow.read((tx) => mapPage(tx.redemptions.list(filter), toDto));
  }

  get(id: number): RedemptionDto {
    return this.#uow.read((tx) => toDto(found(tx.redemptions.get(id), Entities.redemption, id)));
  }

  redeem(actor: string, input: unknown): Promise<RedemptionDto> {
    const request = parse(createRedemptionRequest, input);
    return this.#uow.write(actor, (tx) => {
      const member = found(tx.members.get(request.memberId), Entities.member, request.memberId);
      const settings = tx.settings.get();
      const account = accountFor(tx, member);
      const redemption = Redemption.redeem(
        member,
        account,
        settings,
        { points: request.points, description: request.description, reference: request.reference, today: todayOf(tx), recordedBy: actor },
        tx.now,
      );
      if (redemption.reference !== null && tx.redemptions.referenceTaken(redemption.reference)) {
        throw new ConflictError(`Redemption reference ${redemption.reference} is already recorded.`);
      }
      tx.redemptions.add(redemption);
      storeAccount(tx, account);
      tx.save();
      return toDto(redemption);
    });
  }
}

function toDto(redemption: Redemption): RedemptionDto {
  const s = redemption.state;
  return {
    id: redemption.id,
    memberId: s.memberId,
    memberNumber: s.memberNumber,
    points: s.points,
    description: s.description,
    reference: s.reference,
    redeemedOn: s.redeemedOn,
    balanceAfter: s.balanceAfter,
    allocations: s.allocations.map((a) => ({ ...a })),
    recordedBy: s.recordedBy,
    createdAt: s.createdAt,
  };
}

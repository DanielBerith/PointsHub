import { z } from "zod";
import { NotFoundError } from "../../domain/common/errors.js";
import { TierLadder, TierLevel } from "../../domain/tiers/tier-level.js";
import { ConflictError } from "../common/errors.js";
import type { Paged } from "../common/paging.js";
import { code, integer, object, pagingShape, parse, query, text } from "../common/validation.js";
import { Entities } from "../names.js";
import { earnedLast12Months, settleAllTiers, todayOf, type Tx } from "../points/points-records.js";
import { found, type AppUnitOfWork } from "../repositories.js";

const minPoints = integer(0, TierLevel.MaxThreshold);
export const createTierRequest = object({ code: code(TierLevel.CodeMaxLength), name: text(TierLevel.NameMaxLength), minPoints });
export const updateTierRequest = object({ name: text(TierLevel.NameMaxLength), minPoints });
export const tierQuery = z.object({ search: query.text(), ...pagingShape });

export interface TierDto {
  id: number;
  code: string;
  name: string;
  minPoints: number;
  isBase: boolean;
  memberCount: number;
}

export interface TierChangeDto {
  tier: TierDto;
  membersMoved: number;
}

/** A change to the set of tiers moves members at once: every open membership goes to the tier its points now reach. */
export class TierService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<TierDto> {
    const filter = parse(tierQuery, input);
    return this.#uow.read((tx) => {
      const page = tx.tiers.list(filter);
      const counts = tx.members.countsByTier();
      return { ...page, items: page.items.map((t) => toDto(t, counts)) };
    });
  }

  get(id: number): TierDto {
    return this.#uow.read((tx) => toDto(found(tx.tiers.get(id), Entities.tier, id), tx.members.countsByTier()));
  }

  create(actor: string, input: unknown): Promise<TierChangeDto> {
    const request = parse(createTierRequest, input);
    return this.#uow.write(actor, (tx) => {
      const tier = TierLevel.create(request.code, request.name, request.minPoints);
      const tiers = tx.tiers.all();
      if (tiers.some((t) => t.code === tier.code)) {
        throw new ConflictError(`Tier code ${tier.code} is already in use.`);
      }
      TierLadder.validate([...tiers, tier]);
      tx.tiers.add(tier);
      tx.save();
      return resettle(tx, tier, [...tiers, tier]);
    });
  }

  update(actor: string, id: number, input: unknown): Promise<TierChangeDto> {
    const request = parse(updateTierRequest, input);
    return this.#uow.write(actor, (tx) => {
      const tiers = tx.tiers.all();
      const tier = tiers.find((t) => t.id === id);
      if (!tier) {
        throw new NotFoundError(Entities.tier, id);
      }
      tier.change(request.name, request.minPoints);
      TierLadder.validate(tiers);
      return resettle(tx, tier, tiers);
    });
  }

  delete(actor: string, id: number): Promise<{ membersMoved: number }> {
    return this.#uow.write(actor, (tx) => {
      const tiers = tx.tiers.all();
      const tier = tiers.find((t) => t.id === id);
      if (!tier) {
        throw new NotFoundError(Entities.tier, id);
      }
      const remaining = tiers.filter((t) => t !== tier);
      TierLadder.validate(remaining);
      const membersMoved = settleAllTiers(tx, remaining);
      const closed = tx.members.closedInTier(id);
      const earned = earnedLast12Months(tx, closed.map((m) => m.id));
      closed.forEach((m) => m.reassignClosed(TierLadder.tierFor(earned.get(m.id) ?? 0, remaining), todayOf(tx)));
      tx.save();
      tx.tiers.remove(tier);
      return { membersMoved };
    });
  }
}

function resettle(tx: Tx, tier: TierLevel, tiers: readonly TierLevel[]): TierChangeDto {
  const membersMoved = settleAllTiers(tx, tiers);
  tx.save();
  return { tier: toDto(tier, tx.members.countsByTier()), membersMoved };
}

function toDto(tier: TierLevel, counts: ReadonlyMap<number, number>): TierDto {
  return { id: tier.id, code: tier.code, name: tier.name, minPoints: tier.minPoints, isBase: tier.isBase, memberCount: counts.get(tier.id) ?? 0 };
}

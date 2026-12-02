import { z } from "zod";
import type { DateOnly } from "../../domain/common/dates.js";
import { NotFoundError } from "../../domain/common/errors.js";
import { Money } from "../../domain/common/money.js";
import { EarningRule, RuleStatuses, type RuleStatus, type RuleTerms } from "../../domain/earning/earning-rule.js";
import { ConflictError } from "../common/errors.js";
import type { Paged } from "../common/paging.js";
import { checkDateRange, code, date, number, object, optionalDate, optionalId, pagingShape, parse, query, text } from "../common/validation.js";
import { Entities } from "../names.js";
import { todayOf, type Tx } from "../points/points-records.js";
import { found, type AppUnitOfWork } from "../repositories.js";

const termsShape = {
  name: text(EarningRule.NameMaxLength),
  categoryId: optionalId(),
  spendPerPoint: number({ min: 0.01, minInclusive: true, max: EarningRule.MaxSpendPerPoint, decimals: Money.Decimals }),
  multiplier: number({ min: 0, minInclusive: true, max: EarningRule.MaxMultiplier, decimals: 2 }),
  validFrom: date(),
  validTo: optionalDate(),
};

export const createEarningRuleRequest = object({ code: code(EarningRule.CodeMaxLength), ...termsShape }).superRefine((value, ctx) =>
  checkDateRange(value.validFrom, value.validTo, ctx, "validTo", "validFrom"),
);

export const updateEarningRuleRequest = object(termsShape).superRefine((value, ctx) =>
  checkDateRange(value.validFrom, value.validTo, ctx, "validTo", "validFrom"),
);

export const earningRuleQuery = z
  .object({
    search: query.text(),
    status: query.oneOf(RuleStatuses),
    categoryId: query.id(),
    allCategories: query.boolean(),
    appliesOn: query.date(),
    ...pagingShape,
  })
  .superRefine((value, ctx) => {
    if (value.categoryId !== undefined && value.allCategories === true) {
      ctx.addIssue({ code: "custom", message: "Cannot be true together with categoryId.", path: ["allCategories"] });
    }
  });

export interface EarningRuleDto {
  id: number;
  code: string;
  name: string;
  categoryId: number | null;
  categoryCode: string | null;
  spendPerPoint: number;
  multiplier: number;
  rate: string;
  validFrom: DateOnly;
  validTo: DateOnly | null;
  status: RuleStatus;
  allowedTransitions: RuleStatus[];
  activatedAt: Date | null;
  retiredOn: DateOnly | null;
  createdAt: Date;
}

/** Rules are drafted, activated and finally retired; only a draft can change, so earned points always trace to the rule as it was. */
export class EarningRuleService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<EarningRuleDto> {
    const filter = parse(earningRuleQuery, input);
    return this.#uow.read((tx) => {
      const page = tx.earningRules.list(filter);
      return { ...page, items: toDtos(tx, page.items) };
    });
  }

  get(id: number): EarningRuleDto {
    return this.#uow.read((tx) => dto(tx, found(tx.earningRules.get(id), Entities.earningRule, id)));
  }

  create(actor: string, input: unknown): Promise<EarningRuleDto> {
    const request = parse(createEarningRuleRequest, input);
    return this.#uow.write(actor, (tx) => {
      const rule = EarningRule.create(request.code, terms(tx, request), tx.now);
      if (tx.earningRules.codeTaken(rule.code)) {
        throw new ConflictError(`Earning rule code ${rule.code} is already in use.`);
      }
      tx.earningRules.add(rule);
      tx.save();
      return dto(tx, rule);
    });
  }

  update(actor: string, id: number, input: unknown): Promise<EarningRuleDto> {
    const request = parse(updateEarningRuleRequest, input);
    return this.#uow.write(actor, (tx) => {
      const rule = found(tx.earningRules.get(id), Entities.earningRule, id);
      rule.update(terms(tx, request));
      return dto(tx, rule);
    });
  }

  activate(actor: string, id: number): Promise<EarningRuleDto> {
    return this.#uow.write(actor, (tx) => {
      const rule = found(tx.earningRules.get(id), Entities.earningRule, id);
      rule.activate(tx.earningRules.active(rule.categoryId), todayOf(tx), tx.now);
      return dto(tx, rule);
    });
  }

  retire(actor: string, id: number): Promise<EarningRuleDto> {
    return this.#uow.write(actor, (tx) => {
      const rule = found(tx.earningRules.get(id), Entities.earningRule, id);
      rule.retire(todayOf(tx));
      return dto(tx, rule);
    });
  }
}

function terms(tx: Tx, request: z.output<typeof updateEarningRuleRequest>): RuleTerms {
  if (request.categoryId !== null && tx.categories.get(request.categoryId) === undefined) {
    throw new NotFoundError(Entities.category, request.categoryId);
  }
  return {
    name: request.name,
    categoryId: request.categoryId,
    spendPerPoint: request.spendPerPoint,
    multiplier: request.multiplier,
    validFrom: request.validFrom,
    validTo: request.validTo,
  };
}

function toDtos(tx: Tx, rules: readonly EarningRule[]): EarningRuleDto[] {
  const codes = tx.categories.codes([...new Set(rules.flatMap((r) => (r.categoryId === null ? [] : [r.categoryId])))]);
  return rules.map((r) => {
    const s = r.state;
    return {
      id: r.id,
      code: r.code,
      name: s.name,
      categoryId: s.categoryId,
      categoryCode: s.categoryId === null ? null : (codes.get(s.categoryId) ?? null),
      spendPerPoint: s.spendPerPoint,
      multiplier: s.multiplier,
      rate: r.describe(),
      validFrom: s.validFrom,
      validTo: s.validTo,
      status: s.status,
      allowedTransitions: r.allowedTransitions,
      activatedAt: s.activatedAt,
      retiredOn: s.retiredOn,
      createdAt: r.createdAt,
    };
  });
}

function dto(tx: Tx, rule: EarningRule): EarningRuleDto {
  return toDtos(tx, [rule])[0]!;
}

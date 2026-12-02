import { z } from "zod";
import { addDays } from "../../domain/common/dates.js";
import { DailyMaintenance } from "../../domain/jobs/daily-maintenance.js";
import { DailyRun, type DailyRunState, type MemberDailyResult } from "../../domain/jobs/daily-run.js";
import { PointsAccount } from "../../domain/points/points-account.js";
import { mapPage, type Paged } from "../common/paging.js";
import { checkDateRange, pagingShape, parse, query } from "../common/validation.js";
import { Entities } from "../names.js";
import { earnedLast12Months, storeAccount, todayOf, type Tx } from "../points/points-records.js";
import { found, type AppUnitOfWork } from "../repositories.js";

export const dailyRunQuery = z
  .object({ from: query.date(), to: query.date(), hasChanges: query.boolean(), ...pagingShape })
  .superRefine((value, ctx) => checkDateRange(value.from, value.to, ctx, "to", "from"));

export type DailyRunDto = Omit<DailyRunState, "version" | "changes"> & { changes: MemberDailyResult[] };

/** The job holds the write lock, so it cannot expire points a redemption is spending. */
export class DailyJobService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<DailyRunDto> {
    const filter = parse(dailyRunQuery, input);
    return this.#uow.read((tx) => mapPage(tx.dailyRuns.list(filter), toDto));
  }

  get(id: number): DailyRunDto {
    return this.#uow.read((tx) => toDto(found(tx.dailyRuns.get(id), Entities.dailyRun, id)));
  }

  run(actor: string): Promise<DailyRunDto> {
    return this.#uow.write(actor, (tx) => toDto(runJob(tx)));
  }

  /** Runs the job unless it has already run today, so restarts do not repeat it. */
  runIfDue(actor: string): Promise<DailyRunDto | null> {
    return this.#uow.write(actor, (tx) => (tx.dailyRuns.ranOn(todayOf(tx)) ? null : toDto(runJob(tx))));
  }
}

function runJob(tx: Tx): DailyRun {
  const today = todayOf(tx);
  const settings = tx.settings.get();
  const tiers = tx.tiers.all();
  const members = tx.members.notClosed();
  const due = tx.lots.dueMemberIds(today, addDays(today, settings.expiryNoticeDays));
  const lots = tx.lots.openFor(due);
  const earned = earnedLast12Months(tx, null);
  const run = DailyRun.start(today, tx.actor, tx.now);
  for (const member of members) {
    const account = due.includes(member.id) ? new PointsAccount(member, lots.get(member.id) ?? []) : null;
    run.add(DailyMaintenance.apply(member, account, earned.get(member.id) ?? 0, tiers, settings, today, tx.now));
    if (account) {
      storeAccount(tx, account);
    }
  }
  run.complete(tx.now);
  tx.dailyRuns.add(run);
  tx.save();
  return run;
}

function toDto(run: DailyRun): DailyRunDto {
  const { version: _version, changes, ...rest } = run.state;
  return { ...rest, id: run.id, changes: changes.map((c) => ({ ...c, notices: c.notices.map((n) => ({ ...n })) })) };
}

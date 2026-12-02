import { SystemActor, type Clock } from "../../application/common/ports.js";
import type { DailyJobService } from "../../application/jobs/daily-job-service.js";
import { DailySchedule } from "../../domain/jobs/daily-maintenance.js";
import { RepeatingJob, type JobLogger } from "./repeating-job.js";

export interface DailyPointsJobOptions {
  dailyJob: DailyJobService;
  clock: Clock;
  /** Minutes after midnight UTC. */
  runAtMinutes: number;
  logger?: JobLogger;
}

/** Runs on start-up unless the job already ran today, then every day at the set time. */
export function createDailyPointsJob(options: DailyPointsJobOptions): RepeatingJob {
  const { dailyJob, logger, runAtMinutes } = options;
  return new RepeatingJob({
    name: "Daily points job",
    clock: options.clock,
    firstDelayMs: () => 0,
    nextDelayMs: (now) => DailySchedule.delayUntilNext(now, runAtMinutes),
    work: async () => {
      const run = await dailyJob.runIfDue(SystemActor);
      if (run) {
        logger?.info(`Daily points job: ${run.summary}`);
      }
    },
    ...(logger ? { logger } : {}),
  });
}

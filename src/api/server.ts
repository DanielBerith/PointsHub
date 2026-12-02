import type { PointsEarned, PointsExpiring, TierChanged } from "../domain/points/points-events.js";
import { createDailyPointsJob } from "../infrastructure/jobs/daily-points-job.js";
import { applyMigrations, openDatabase } from "../infrastructure/persistence/database.js";
import { seedSampleData } from "../infrastructure/seeding/sample-data.js";
import { SystemClock } from "../infrastructure/time/clocks.js";
import { buildApp } from "./app.js";
import { readBoolean, readInteger, readText, readTimeOfDay } from "./settings.js";

const env = process.env;
const port = readInteger(env, "PORT", 5088, 1, 65535);
const host = readText(env, "HOST", "127.0.0.1");
const databasePath = readText(env, "DATABASE_PATH", "pointshub.db");
const seed = readBoolean(env, "SEED_SAMPLE_DATA", true);
const jobEnabled = readBoolean(env, "DAILY_JOB_ENABLED", true);
const jobRunAt = readTimeOfDay(env, "DAILY_JOB_RUN_AT_UTC", "02:00");
const level = readText(env, "LOG_LEVEL", "info");

const database = openDatabase(databasePath);
applyMigrations(database);
const clock = new SystemClock();
const { server, services, events, servicesAt } = buildApp({ database, clock, logger: { level } });

if (seed) {
  const seeded = await seedSampleData(servicesAt, clock);
  server.log.info(seeded ? "Sample data added." : "Sample data already present.");
}

events.register<PointsEarned>("PointsEarned", (e) => server.log.info(`${e.memberNumber} earned ${e.points} points on ${e.reference}.`));
events.register<PointsExpiring>("PointsExpiring", (e) => server.log.info(`${e.memberNumber} has ${e.points} points expiring on ${e.expiresOn}.`));
events.register<TierChanged>("TierChanged", (e) => server.log.info(`${e.memberNumber} moved from ${e.fromTier} to ${e.toTier}.`));

const job = createDailyPointsJob({
  dailyJob: services.dailyJob,
  clock,
  runAtMinutes: jobRunAt,
  logger: {
    info: (message) => server.log.info(message),
    error: (message, error) => server.log.error({ err: error }, message),
  },
});
if (jobEnabled) {
  job.start();
} else {
  server.log.info("Daily points job is disabled.");
}
server.addHook("onClose", async () => job.stop());

for (const signal of ["SIGINT", "SIGTERM"] as const) {
  process.once(signal, () => {
    void server.close().then(() => process.exit(0));
  });
}

await server.listen({ port, host });

import type { Clock } from "../../application/common/ports.js";

export interface JobLogger {
  info(message: string): void;
  error(message: string, error: unknown): void;
}

export const silentLogger: JobLogger = {
  info: () => {},
  error: () => {},
};

export interface RepeatingJobOptions {
  name: string;
  clock: Clock;
  firstDelayMs: (now: Date) => number;
  nextDelayMs: (now: Date) => number;
  work: () => Promise<void>;
  logger?: JobLogger;
}

/** Runs work on a schedule driven by the clock, logging and surviving failures. */
export class RepeatingJob {
  readonly #options: RepeatingJobOptions;
  readonly #logger: JobLogger;
  #cancel: (() => void) | null = null;
  #stopped = true;

  constructor(options: RepeatingJobOptions) {
    this.#options = options;
    this.#logger = options.logger ?? silentLogger;
  }

  get running(): boolean {
    return !this.#stopped;
  }

  start(): void {
    if (!this.#stopped) {
      return;
    }
    this.#stopped = false;
    const { clock, firstDelayMs, name } = this.#options;
    this.#logger.info(`${name} started.`);
    this.#cancel = clock.schedule(firstDelayMs(clock.now()), () => this.#run());
  }

  stop(): void {
    this.#stopped = true;
    this.#cancel?.();
    this.#cancel = null;
  }

  async #run(): Promise<void> {
    if (this.#stopped) {
      return;
    }
    const { clock, nextDelayMs, name, work } = this.#options;
    try {
      await work();
    } catch (error) {
      this.#logger.error(`${name} failed; it will try again at its next run.`, error);
    }
    if (!this.#stopped) {
      this.#cancel = clock.schedule(nextDelayMs(clock.now()), () => this.#run());
    }
  }
}

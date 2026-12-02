import { SystemActor, type Clock } from "../../application/common/ports.js";
import type { Services } from "../../application/services.js";
import { addDays, addMonths, atTime, dateOf, firstOfMonth, type DateOnly } from "../../domain/common/dates.js";
import { ManualClock } from "../time/clocks.js";

const Staff = "user1";
const Cashier = "user2";

type Lines = readonly (readonly [category: string, amount: number])[];

interface Step {
  at: Date;
  work: () => Promise<unknown>;
}

/**
 * Loads sample data into an empty database by replaying about 14 months of activity through the services on a clock
 * that moves forward, so points expire, notices go out and tiers move exactly as they would have. Returns false if
 * data exists.
 */
export async function seedSampleData(servicesAt: (clock: Clock) => Services, clock: Clock): Promise<boolean> {
  const current = servicesAt(clock);
  if (current.members.list({}).totalCount > 0 || current.categories.list({}).totalCount > 0) {
    return false;
  }
  await new Seeder(servicesAt, clock.now()).run();
  return true;
}

class Seeder {
  readonly #now: Date;
  readonly #today: DateOnly;
  readonly #clock: ManualClock;
  readonly #services: Services;
  readonly #steps: Step[] = [];
  readonly #categories = new Map<string, number>();
  readonly #rules = new Map<string, number>();
  readonly #members = new Map<string, number>();
  readonly #purchases = new Map<string, number>();
  #sequence = 10_000;

  constructor(servicesAt: (clock: Clock) => Services, now: Date) {
    this.#now = now;
    this.#today = dateOf(now);
    this.#clock = new ManualClock(atTime(this.#month(-14), 8));
    this.#services = servicesAt(this.#clock);
  }

  async run(): Promise<void> {
    const start = this.#month(-14);
    this.#plan(start);
    for (let month = addMonths(start, 1); month <= this.#today; month = addMonths(month, 1)) {
      if (atTime(month, 2) < this.#now) {
        this.#steps.push({ at: atTime(month, 2), work: () => this.#services.dailyJob.runIfDue(SystemActor) });
      }
    }
    this.#steps.push({ at: this.#now, work: () => this.#services.dailyJob.runIfDue(SystemActor) });
    for (const step of [...this.#steps].sort((a, b) => a.at.getTime() - b.at.getTime())) {
      this.#clock.set(step.at);
      await step.work();
    }
  }

  #plan(start: DateOnly): void {
    const a = (offset: number, day: number) => this.#on(offset, day);
    const recent = (daysAgo: number) => addDays(this.#today, -daysAgo);
    this.#step(start, 8, () => this.#setUpProgramme(start));

    // Member 001 shops regularly, reaches Gold, redeems oldest points first and lets part of a lot expire.
    this.#buy("M-0001", a(-13, 4), [["GROCERY", 180], ["FASHION", 90]]);
    this.#buy("M-0001", a(-11, 12), [["GROCERY", 210]]);
    this.#buy("M-0001", a(-9, 8), [["HOME", 400]]);
    this.#redeem("M-0001", a(-7, 3), 300, "Reward: Sample Gift 1");
    this.#buy("M-0001", a(-5, 15), [["GROCERY", 320], ["ELECTRONICS", 500]]);
    this.#buy("M-0001", a(-3, 20), [["GROCERY", 260]]);
    this.#buy("M-0001", a(-1, 9), [["HOME", 350]]);
    this.#buy("M-0001", recent(4), [["GROCERY", 150]]);
    this.#redeem("M-0001", recent(2), 1_000, "Discount at checkout", "TILL-20001");

    // Member 002 reached Silver over a year ago and stopped; a late return reverses points that had already expired.
    this.#buy("M-0002", a(-14, 10), [["GROCERY", 250], ["HOME", 300]], "M2-FIRST");
    this.#buy("M-0002", a(-13, 5), [["FASHION", 200]]);
    this.#return("M2-FIRST", recent(3), "Faulty item returned under warranty", [[2, 300]]);

    // Member 003 has points expiring within the notice period.
    this.#buy("M-0003", addDays(addMonths(this.#today, -12), 20), [["GROCERY", 150]]);
    this.#buy("M-0003", a(-4, 10), [["FASHION", 120]]);

    // Member 004 spent a purchase's points and returned it, owing points that later purchases settle.
    this.#buy("M-0004", a(-6, 6), [["GROCERY", 100]]);
    this.#buy("M-0004", a(-3, 14), [["ELECTRONICS", 1_800], ["GROCERY", 120]], "M4-TV");
    this.#redeem("M-0004", a(-2, 2), 1_300, "Reward: Sample Gift 2");
    this.#return("M4-TV", a(-2, 20), "Returned within 30 days", [[1, 1_800]]);
    this.#buy("M-0004", a(-1, 7), [["GROCERY", 200]]);
    this.#buy("M-0004", recent(3), [["GROCERY", 300], ["HOME", 50]], "M4-LAST");
    this.#return("M4-LAST", recent(1), "One item returned", [[2, 25]]);

    // Member 005 is suspended; member 006 closed the membership and forfeited the points left.
    this.#buy("M-0005", a(-8, 11), [["FASHION", 300]]);
    this.#buy("M-0005", a(-4, 2), [["GROCERY", 90.5]]);
    this.#step(a(-1, 15), 10, () => this.#services.members.suspend(Staff, this.#id(this.#members, "M-0005"), { reason: "Card reported lost" }));
    this.#buy("M-0006", a(-10, 9), [["HOME", 220]]);
    this.#buy("M-0006", a(-6, 18), [["GROCERY", 140]]);
    this.#step(a(-2, 25), 10, () => this.#services.members.close(Staff, this.#id(this.#members, "M-0006"), { reason: "Asked to leave the programme" }));

    // Member 007 joined this week.
    this.#step(recent(5), 9, () => this.#enrol("M-0007"));

    // Member 008 reaches Platinum; fuel earns nothing, electronics earn at half rate, and a late claim earns the old home rate.
    this.#buy("M-0008", a(-12, 3), [["ELECTRONICS", 2_400], ["FUEL", 80]]);
    this.#buy("M-0008", a(-10, 20), [["HOME", 900]]);
    this.#buy("M-0008", a(-7, 8), [["GROCERY", 450], ["FASHION", 380]]);
    this.#redeem("M-0008", a(-5, 10), 2_000, "Reward: Sample Gift 3");
    this.#buy("M-0008", addDays(a(-2, 1), -6), [["HOME", 600]], undefined, a(-2, 10));
    this.#buy("M-0008", a(-1, 12), [["HOME", 600], ["FUEL", 95]]);
    this.#buy("M-0008", recent(6), [["ELECTRONICS", 3_000]]);

    // The home rate changes: the new rule is drafted ahead and replaces the old one from the first of the month.
    this.#step(a(-3, 20), 9, () => this.#createRule("HOME-2X", "Home and garden at double points", "HOME", 1, 2, a(-2, 1), false));
    this.#step(a(-2, 1), 9, async () => {
      await this.#services.earningRules.retire(Staff, this.#id(this.#rules, "HOME-BASE"));
      await this.#services.earningRules.activate(Staff, this.#id(this.#rules, "HOME-2X"));
    });

    // A rule drafted for next month, not yet active.
    this.#step(recent(2), 9, () => this.#createRule("FASHION-2X", "Clothing at double points", "FASHION", 1, 2, this.#month(1), false));
  }

  async #setUpProgramme(start: DateOnly): Promise<void> {
    const { tiers, categories } = this.#services;
    await tiers.create(Staff, { code: "SILVER", name: "Silver", minPoints: 1_000 });
    await tiers.create(Staff, { code: "GOLD", name: "Gold", minPoints: 2_500 });
    await tiers.create(Staff, { code: "PLATINUM", name: "Platinum", minPoints: 5_000 });
    for (const [code, name] of [
      ["GROCERY", "Groceries"],
      ["HOME", "Home and garden"],
      ["ELECTRONICS", "Electronics"],
      ["FASHION", "Clothing and shoes"],
      ["FUEL", "Fuel"],
    ] as const) {
      this.#categories.set(code, (await categories.create(Staff, { code, name })).id);
    }
    await this.#createRule("STANDARD", "Standard rate, one point per 1.00", null, 1, 1, start, true);
    await this.#createRule("GROCERY-2X", "Groceries at double points", "GROCERY", 1, 2, start, true);
    await this.#createRule("ELECTRONICS-HALF", "Electronics, one point per 2.00", "ELECTRONICS", 2, 1, start, true);
    await this.#createRule("FUEL-NONE", "Fuel earns no points", "FUEL", 1, 0, start, true);
    await this.#createRule("HOME-BASE", "Home and garden at one and a half points", "HOME", 1, 1.5, start, true);
    for (const number of ["M-0001", "M-0002", "M-0003", "M-0004", "M-0005", "M-0006", "M-0008"]) {
      await this.#enrol(number);
    }
  }

  async #createRule(code: string, name: string, category: string | null, spendPerPoint: number, multiplier: number, validFrom: DateOnly, activate: boolean) {
    const rules = this.#services.earningRules;
    const categoryId = category === null ? null : this.#id(this.#categories, category);
    const rule = await rules.create(Staff, { code, name, categoryId, spendPerPoint, multiplier, validFrom, validTo: null });
    this.#rules.set(code, rule.id);
    if (activate) {
      await rules.activate(Staff, rule.id);
    }
  }

  async #enrol(number: string): Promise<void> {
    const member = await this.#services.members.create(Staff, { number, name: `Member ${number.slice(-3)}` });
    this.#members.set(number, member.id);
  }

  #buy(member: string, date: DateOnly, lines: Lines, label?: string, recordedOn: DateOnly = date): void {
    this.#step(recordedOn, 10, async () => {
      const purchase = await this.#services.purchases.record(Staff, {
        memberId: this.#id(this.#members, member),
        reference: `P-${++this.#sequence}`,
        purchaseDate: date,
        lines: lines.map(([category, amount]) => ({ categoryId: this.#id(this.#categories, category), amount })),
      });
      if (label) {
        this.#purchases.set(label, purchase.id);
      }
    });
  }

  #return(label: string, date: DateOnly, reason: string, lines: readonly (readonly [line: number, amount: number])[]): void {
    this.#step(date, 11, () =>
      this.#services.purchases.return(Staff, this.#id(this.#purchases, label), {
        returnDate: date,
        reason,
        lines: lines.map(([lineNumber, amount]) => ({ lineNumber, amount })),
      }),
    );
  }

  #redeem(member: string, date: DateOnly, points: number, description: string, reference: string | null = null): void {
    this.#step(date, 12, () =>
      this.#services.redemptions.redeem(Cashier, { memberId: this.#id(this.#members, member), points, description, reference }),
    );
  }

  #step(date: DateOnly, hour: number, work: () => Promise<unknown>): void {
    this.#steps.push({ at: atTime(date, hour), work });
  }

  #id(ids: ReadonlyMap<string, number>, key: string): number {
    const id = ids.get(key);
    if (id === undefined) {
      throw new Error(`Sample data has no ${key}.`);
    }
    return id;
  }

  #month(offset: number): DateOnly {
    return addMonths(firstOfMonth(this.#today), offset);
  }

  #on(offset: number, day: number): DateOnly {
    return addDays(this.#month(offset), day - 1);
  }
}

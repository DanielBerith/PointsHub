import type { DateOnly } from "../common/dates.js";
import { AggregateRoot } from "../common/entity.js";
import { Formats } from "../common/formats.js";
import { Money } from "../common/money.js";
import type { ExpiryNotice } from "../points/points-account.js";

export interface MemberDailyResult {
  memberId: number;
  memberNumber: string;
  lotsExpired: number;
  pointsExpired: number;
  notices: readonly ExpiryNotice[];
  tierFrom: string | null;
  tierTo: string | null;
  isUpgrade: boolean | null;
}

export function hasChanges(result: MemberDailyResult): boolean {
  return result.lotsExpired > 0 || result.notices.length > 0 || result.tierTo !== null;
}

export interface DailyRunTotals {
  membersChecked: number;
  lotsExpired: number;
  pointsExpired: number;
  membersWithExpiry: number;
  noticesGiven: number;
  pointsNoticed: number;
  upgrades: number;
  downgrades: number;
}

export interface DailyRunState extends DailyRunTotals {
  id: number;
  version: number;
  runDate: DateOnly;
  runBy: string;
  startedAt: Date;
  completedAt: Date | null;
  summary: string;
  changes: readonly MemberDailyResult[];
}

/** A repeated run on the same day finds nothing more to do. */
export class DailyRun extends AggregateRoot {
  static readonly SummaryMaxLength = 500;

  #state: DailyRunState;

  private constructor(state: DailyRunState) {
    super(state.id, state.version);
    this.#state = { ...state, changes: [...state.changes] };
  }

  static start(runDate: DateOnly, runBy: string, startedAt: Date): DailyRun {
    return new DailyRun({
      id: 0,
      version: 0,
      runDate,
      runBy,
      startedAt,
      completedAt: null,
      membersChecked: 0,
      lotsExpired: 0,
      pointsExpired: 0,
      membersWithExpiry: 0,
      noticesGiven: 0,
      pointsNoticed: 0,
      upgrades: 0,
      downgrades: 0,
      summary: "",
      changes: [],
    });
  }

  static restore(state: DailyRunState): DailyRun {
    return new DailyRun(state);
  }

  get state(): Readonly<DailyRunState> {
    return this.#state;
  }

  add(result: MemberDailyResult): void {
    const s = this.#state;
    if (s.completedAt !== null) {
      throw new Error("The run has already completed.");
    }
    s.membersChecked += 1;
    if (!hasChanges(result)) {
      return;
    }
    s.changes = [...s.changes, result];
    s.lotsExpired += result.lotsExpired;
    s.pointsExpired += result.pointsExpired;
    s.membersWithExpiry += result.lotsExpired > 0 ? 1 : 0;
    s.noticesGiven += result.notices.length;
    s.pointsNoticed += result.notices.reduce((total, n) => total + n.points, 0);
    s.upgrades += result.isUpgrade === true ? 1 : 0;
    s.downgrades += result.isUpgrade === false ? 1 : 0;
  }

  complete(now: Date): void {
    const s = this.#state;
    s.completedAt = now;
    const count = (n: number, word: string) => Formats.count(n, word, `${word}s`);
    s.summary =
      `${s.runDate}: ${count(s.membersChecked, "member")} checked; ` +
      `${Money.points(s.pointsExpired)} expired from ${count(s.lotsExpired, "lot")} of ${count(s.membersWithExpiry, "member")}; ` +
      `${s.noticesGiven} expiry ${s.noticesGiven === 1 ? "notice" : "notices"} for ${Money.points(s.pointsNoticed)}; ` +
      `${s.upgrades} tier ${s.upgrades === 1 ? "upgrade" : "upgrades"} and ${count(s.downgrades, "downgrade")}.`;
  }
}

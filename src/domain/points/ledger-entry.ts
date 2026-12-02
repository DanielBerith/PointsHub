import type { DateOnly } from "../common/dates.js";
import { AggregateRoot } from "../common/entity.js";

export const LedgerEntryTypes = ["Earned", "Redeemed", "Expired", "Reversed", "Settled", "Forfeited"] as const;
export type LedgerEntryType = (typeof LedgerEntryTypes)[number];

export interface LedgerEntryState {
  id: number;
  version: number;
  memberId: number;
  type: LedgerEntryType;
  /** Points added (positive) or taken off (negative) the balance. */
  points: number;
  balanceAfter: number;
  owedAfter: number;
  occurredOn: DateOnly;
  reference: string | null;
  description: string;
  recordedAt: Date;
}

/** One movement on a member's points. Entries are never changed. */
export class LedgerEntry extends AggregateRoot {
  static readonly ReferenceMaxLength = 40;
  static readonly DescriptionMaxLength = 300;

  readonly state: Readonly<LedgerEntryState>;

  private constructor(state: LedgerEntryState) {
    super(state.id, state.version);
    this.state = { ...state };
  }

  static create(entry: Omit<LedgerEntryState, "id" | "version">): LedgerEntry {
    const max = LedgerEntry.DescriptionMaxLength;
    const description = entry.description.length > max ? entry.description.slice(0, max) : entry.description;
    return new LedgerEntry({ ...entry, id: 0, version: 0, description });
  }

  static restore(state: LedgerEntryState): LedgerEntry {
    return new LedgerEntry(state);
  }
}

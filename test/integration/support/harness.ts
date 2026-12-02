import { buildApp, type App } from "../../../src/api/app.js";
import { addYears, type DateOnly } from "../../../src/domain/common/dates.js";
import { applyMigrations, openDatabase } from "../../../src/infrastructure/persistence/database.js";
import { seedSampleData } from "../../../src/infrastructure/seeding/sample-data.js";
import { ManualClock } from "../../../src/infrastructure/time/clocks.js";
import { created, EventRecorder, ok, TestClient, uniqueCode, type ApiResponse } from "./client.js";

export const StartTime = new Date("2026-03-16T09:00:00Z");
export const Today: DateOnly = "2026-03-16";
export const EventTypes = ["PointsEarned", "PointsExpiring", "TierChanged"] as const;

export interface TestApp {
  app: App;
  clock: ManualClock;
  client: TestClient;
  api: PointsApi;
  events: EventRecorder;
  close(): Promise<void>;
}

/** The API on an in-memory database of its own, with a clock that moves only when told to. */
export async function startApp(options: { seed?: boolean } = {}): Promise<TestApp> {
  const database = openDatabase(":memory:");
  applyMigrations(database);
  const clock = new ManualClock(StartTime);
  const app = buildApp({ database, clock });
  if (options.seed) {
    await seedSampleData(app.servicesAt, clock);
  }
  const events = new EventRecorder();
  for (const type of EventTypes) {
    app.events.register(type, events.handle);
  }
  await app.server.ready();
  const client = new TestClient(app.server, "user1");
  return { app, clock, client, api: new PointsApi(client), events, close: () => app.server.close() };
}

type Lines = [categoryId: number, amount: number][];

export interface RuleOptions {
  spendPerPoint?: number;
  multiplier?: number;
  from?: DateOnly;
  to?: DateOnly | null;
}

export function ruleRequest(categoryId: number | null, options: RuleOptions = {}): Record<string, unknown> {
  return {
    code: uniqueCode("RULE-"),
    name: "Rule",
    categoryId,
    spendPerPoint: options.spendPerPoint ?? 1,
    multiplier: options.multiplier ?? 1,
    validFrom: options.from ?? addYears(Today, -2),
    validTo: options.to ?? null,
  };
}

export function purchaseRequest(memberId: number, purchaseDate: DateOnly, ...lines: Lines): Record<string, unknown> {
  return { memberId, reference: uniqueCode("P-"), purchaseDate, lines: lines.map(([categoryId, amount]) => ({ categoryId, amount })) };
}

export class PointsApi {
  readonly client: TestClient;

  constructor(client: TestClient) {
    this.client = client;
  }

  as(actor: string): PointsApi {
    return new PointsApi(this.client.as(actor));
  }

  async tier(code: string, minPoints: number): Promise<any> {
    return created(await this.client.post("/api/tiers", { code, name: code, minPoints }));
  }

  /** SILVER from 1,000 and GOLD from 2,500 points. */
  async standardTiers(): Promise<void> {
    await this.tier("SILVER", 1_000);
    await this.tier("GOLD", 2_500);
  }

  async category(): Promise<any> {
    return created(await this.client.post("/api/categories", { code: uniqueCode("CAT-"), name: "Category" }));
  }

  async rule(request: Record<string, unknown>, activate = true): Promise<any> {
    const rule = created(await this.client.post("/api/earning-rules", request));
    return activate ? ok(await this.client.post(`/api/earning-rules/${rule.id}/activate`)) : rule;
  }

  async earningCategory(multiplier = 1, spendPerPoint = 1): Promise<number> {
    const category = await this.category();
    await this.rule(ruleRequest(category.id, { multiplier, spendPerPoint }));
    return category.id;
  }

  postMember(number = uniqueCode("M-")): Promise<ApiResponse> {
    return this.client.post("/api/members", { number, name: "Member 001" });
  }

  async member(): Promise<any> {
    return created(await this.postMember());
  }

  getMember(id: number): Promise<any> {
    return this.client.getOk(`/api/members/${id}`);
  }

  balance(id: number): Promise<any> {
    return this.client.getOk(`/api/members/${id}/balance`);
  }

  postPurchase(memberId: number, date: DateOnly, ...lines: Lines): Promise<ApiResponse> {
    return this.client.post("/api/purchases", purchaseRequest(memberId, date, ...lines));
  }

  async purchase(memberId: number, date: DateOnly, ...lines: Lines): Promise<any> {
    return created(await this.postPurchase(memberId, date, ...lines));
  }

  postReturn(purchaseId: number, returnDate: DateOnly, ...lines: [lineNumber: number, amount: number][]): Promise<ApiResponse> {
    const items = lines.length === 0 ? null : lines.map(([lineNumber, amount]) => ({ lineNumber, amount }));
    return this.client.post(`/api/purchases/${purchaseId}/returns`, { returnDate, reason: "Returned", lines: items });
  }

  async return(purchaseId: number, returnDate: DateOnly, ...lines: [lineNumber: number, amount: number][]): Promise<any> {
    return created(await this.postReturn(purchaseId, returnDate, ...lines));
  }

  postRedeem(memberId: number, points: number, reference: string | null = null): Promise<ApiResponse> {
    return this.client.post("/api/redemptions", { memberId, points, description: "Reward: Sample Gift 1", reference });
  }

  async redeem(memberId: number, points: number, reference: string | null = null): Promise<any> {
    return created(await this.postRedeem(memberId, points, reference));
  }

  async runJob(): Promise<any> {
    return created(await this.client.post("/api/jobs/daily-runs"));
  }

  page(url: string): Promise<any> {
    return this.client.getOk(url);
  }
}

# PointsHub

A loyalty points engine. Members earn points on purchases under earning rules set per category. They redeem
points oldest first. Points expire a set number of months after they are earned, through a daily job. Tiers
follow the points earned in the last 12 months. Returns reverse the points a purchase earned. Every member has a
balance and a ledger of every movement.

Backend only: a TypeScript HTTP API on Node.js with Fastify, Drizzle ORM and SQLite (better-sqlite3), split
into domain, application, infrastructure and api layers, with Vitest unit and integration tests.

## How points work

### Earning

A purchase is recorded for a member as lines, each a category and an amount. Each line earns points under the
earning rule that applies to its category on the purchase date:

```
points = amount x multiplier / spend per point, rounded down to whole points
```

For example, at one point per 1.00 and a multiplier of 2, groceries of 120.50 earn 241 points. At one point per
2.00, electronics of 99.99 earn 49. A multiplier of 0 makes a category earn nothing.

A rule is for one category, or for all categories. Precedence works like this:

- A rule for the line's category wins over a rule for all categories.
- Among rules of the same kind that apply on the date, the one that started most recently wins. So a new rate
  from the first of next month can be set up ahead.
- A retired rule still applies to purchases dated before the day it was retired. A purchase claimed late
  therefore earns what it would have earned on its date.

Each line keeps a copy of the rate it earned at, with a sentence explaining it:

```
GROCERY 120.50: rule GROCERY-2X, 1 point per 1.00 x 2 = 241 points.
```

A purchase can be recorded up to the claim window (90 days by default) after it was made. Changing rules later
never changes points already earned.

### Lots, redemption and expiry

The points from each purchase form a lot, which expires a set number of months (12 by default) after the
purchase date. Redemption takes points from the oldest lots first, so the points closest to expiry go first.
Redemptions also have a minimum (100 points by default) and must be in whole steps (10 points by default).

The daily job does three things:

- It expires what is left of every lot whose expiry date has come.
- It gives notice, once per lot, when points come within the notice period (30 days by default) of expiring.
- It moves members to the tier their points now reach.

Points past their expiry date are also never spent if the job has not run yet. Any change to a member's points
first expires their due lots.

### Tiers

A member's tier is the highest one whose threshold their points from the last 12 months reach, net of returns.
Redeeming points does not lower it. Members move up the moment a purchase takes them over a threshold. They move
down as old points age out of the 12 months (picked up by the daily job) or when a return takes them below.
Changing, adding or removing a tier moves members at once.

### Returns

A return gives back amounts of some lines, or everything not yet returned. Each line keeps the points its
remaining amount would have earned at its recorded rate and reverses the rest. Returning a whole purchase, in
one go or in parts, therefore reverses exactly what it earned.

The reversed points come off, in this order:

1. What is still unused in the purchase's own lot.
2. Points of that lot that have already expired: these are written off, as there is nothing left to take.
3. The member's other points, oldest first.
4. Anything left is owed, and settled from the next points the member earns.

A closed membership owes nothing.

### Membership status

Membership goes `Active ⇄ Suspended → Closed`, and also `Active → Closed`:

- **Suspended** members cannot earn or redeem, but their points still expire.
- **Closing** is final. The points left are forfeited and anything owed is written off.

## What is built

- **Programme settings**: expiry months, notice days, minimum redemption, redemption step and claim window. The
  claim window must be shorter than the expiry period, so a purchase can never be recorded with points that
  have already expired.
- **Categories** with a code and a name.
- **Tiers**:
  - each tier has a code, a name and a threshold of points earned in the last 12 months;
  - there are up to ten, with exactly one base tier at 0 and no two tiers sharing a threshold;
  - the base tier `MEMBER` exists from the start.
- **Earning rules**:
  - a rule is for one category or for all categories, with a spend per point, a multiplier and valid dates;
  - statuses are `Draft → Active → Retired`, and any other status change is rejected with `409 Conflict`;
  - only a draft can change;
  - two active rules for the same category cannot start on the same day.
- **Members**:
  - a unique member number and a name;
  - status, suspension and closing with a reason, as described above;
  - tier, balance and owed points;
  - the points earned in the last 12 months, the next tier and the points needed for it, and the next points
    due to expire.
- **Purchases**:
  - lines by category and amount, the points each line earned and the rule that decided it;
  - statuses `Recorded → PartlyReturned → Returned`;
  - a unique reference;
  - a quote endpoint that works out the points without recording anything.
- **Returns**: per-line or whole returns, each recording how the points were taken back, with a one-sentence
  outcome:

  ```
  20.50 returned on purchase P-20001 reverses 41 points: 41 points still unused from the purchase.
  Balance 369 points, tier MEMBER.
  ```

- **Redemptions** with the lots each one used, the balance after it and an optional unique reference.
- **Balance and ledger per member**:
  - the balance shows totals earned, redeemed, expired, reversed, settled and forfeited, and the points due to
    expire by date;
  - the ledger has an entry for every movement, with the balance and owed points after it;
  - the lots view shows each purchase's points and what became of them.
- **Daily job**:
  - it runs on start-up if it has not run that day, and then every day at a set UTC time;
  - it can also be run by hand;
  - each run records what it did per member and a summary:

    ```
    2026-11-01: 6 members checked; 950 points expired from 1 lot of 1 member; 2 expiry notices for 350 points;
    0 tier upgrades and 1 downgrade.
    ```

- **Concurrency**: every write runs in one SQLite `IMMEDIATE` transaction, which takes the write lock before it
  reads. So two redemptions at the same moment cannot spend the same points, and the job cannot expire points a
  redemption is spending. Every record also has a version number, and saving a stale copy returns
  `409 Conflict`.
- **Audit trail**: every insert, update and delete is written to an audit table in the same transaction.
  - Each entry records the changed values, the actor (from the `X-Actor` header) and the time.
  - Owned items, such as purchase lines and returns, get entries of their own.
  - Status changes are summarised as "Status changed from X to Y".
  - Entity types are class names, such as `Member`, `Purchase`, `PurchaseLine`, `PurchaseReturn`, `PointsLot`,
    `LedgerEntry`, `Redemption`, `EarningRule`, `TierLevel`, `ProgramSettings` and `DailyRun`.
- **Domain events**, published after the transaction commits to any handler registered on the event dispatcher:
  - `PointsEarned`, when a purchase earns points;
  - `PointsExpiring`, when the daily job gives notice of points about to expire;
  - `TierChanged`, with the tiers, the points and whether it is an upgrade.

  The server only logs them; they are the hook for the features below.
- **Lists**: every list endpoint supports filters plus `page` and `pageSize` (max 100). Each returns `items`,
  `page`, `pageSize`, `totalCount`, `totalPages`, `hasPreviousPage` and `hasNextPage`.
- **Seed data**: about 14 months of activity, replayed through the application services with a clock that
  moves forward, so expiry, notices and tier moves happen exactly as they would have. The daily job runs at the
  start of each month and once more today. The data covers:
  - **Tiers**: `MEMBER`, `SILVER` (1,000), `GOLD` (2,500) and `PLATINUM` (5,000).
  - **Categories**: groceries, home and garden, electronics, clothing and fuel.
  - **Rules**:
    - a standard rule for all categories;
    - double points on groceries;
    - one point per 2.00 on electronics;
    - no points on fuel;
    - a home and garden rate of 1.5 that was retired and replaced by double points;
    - a draft rule for next month.
  - **Members** `M-0001` to `M-0008`:
    - one at Gold who redeemed across several lots and let part of one expire;
    - one who dropped from Silver as their points aged out, and later returned goods whose points had expired;
    - one with points due to expire within the notice period;
    - one who spent points and then returned the purchase, owing points that later purchases settled;
    - a suspended member and a closed member;
    - a new member without purchases;
    - one at Platinum with fuel purchases and a late claim at the old home rate.

## Not built yet

These are deliberately left for later. The domain events above and the design leave room for them:

- Partner earning
- Campaign bonuses: extra points on top of the earning rules
- Vouchers
- Tier benefits
- Fraud checks
- Notifications: `PointsExpiring` and `TierChanged` are raised, but nothing sends a message yet

Authentication is also outside the current scope: the `X-Actor` header only labels audit entries and who
recorded purchases, returns, redemptions and job runs.

## Requirements

- Node.js 22 or later, with npm

## Build, run and test

From the repository root:

```bash
npm install
npm run build
npm test
npm start
```

`npm test` runs the unit and integration tests; `npm run test:unit` and `npm run test:integration` run one
group, and `npm run typecheck` checks the types of the source and the tests. `npm run dev` starts the API from
the TypeScript sources without a build.

The API listens on `http://localhost:5088`. On start-up it:

1. applies the migrations in `drizzle/` to a SQLite file named `pointshub.db` in the current folder;
2. loads the seed data if the database is empty;
3. starts the daily job.

Delete the file to start over.

Settings are read from environment variables:

| Variable | Default | Meaning |
| --- | --- | --- |
| `PORT` | `5088` | Port to listen on |
| `HOST` | `127.0.0.1` | Address to listen on |
| `DATABASE_PATH` | `pointshub.db` | SQLite database file |
| `SEED_SAMPLE_DATA` | `true` | Load sample data into an empty database |
| `DAILY_JOB_ENABLED` | `true` | Run the daily job on start-up and every day |
| `DAILY_JOB_RUN_AT_UTC` | `02:00` | Time of day, in UTC, the daily job runs |
| `LOG_LEVEL` | `info` | Log level (`fatal`, `error`, `warn`, `info`, `debug`) |

The programme rules themselves (expiry, notice, redemption minimum and step, claim window) are kept in the
database and changed through `PUT /api/settings`.

To add a migration after changing `src/infrastructure/persistence/schema.ts`:

```bash
npm run db:generate
```

## Example requests

The ids refer to the seed data in a new database:

| Kind | Seed ids |
| --- | --- |
| Categories | 1 `GROCERY`, 2 `HOME`, 3 `ELECTRONICS`, 4 `FASHION`, 5 `FUEL` |
| Tiers | 1 `MEMBER`, 2 `SILVER`, 3 `GOLD`, 4 `PLATINUM` |
| Members | 1 to 6 are `M-0001` to `M-0006`, 7 is `M-0008` and 8 is `M-0007`, who joined last |

```bash
TODAY=$(date +%F)

# Members with their tier, balance, points earned in the last 12 months and what expires next
curl http://localhost:5088/api/members

# M-0001's balance, with points due to expire by date; M-0004's ledger, with points owed and settled
curl http://localhost:5088/api/members/1/balance
curl http://localhost:5088/api/members/4/ledger

# What a basket would earn: groceries at double points, electronics at one point per 2.00, fuel at none
curl -X POST http://localhost:5088/api/purchases/quote -H "Content-Type: application/json" \
     -d '{"lines":[{"categoryId":1,"amount":120.50},{"categoryId":3,"amount":499.99},{"categoryId":5,"amount":60}]}'

# Record it for M-0003, then redeem points, oldest first
curl -X POST http://localhost:5088/api/purchases -H "X-Actor: user1" -H "Content-Type: application/json" \
     -d "{\"memberId\":3,\"reference\":\"P-20001\",\"purchaseDate\":\"$TODAY\",\"lines\":[{\"categoryId\":1,\"amount\":120.50},{\"categoryId\":3,\"amount\":499.99},{\"categoryId\":5,\"amount\":60}]}"
curl -X POST http://localhost:5088/api/redemptions -H "X-Actor: user2" -H "Content-Type: application/json" \
     -d '{"memberId":3,"points":500,"description":"Reward: Sample Gift 4","reference":"TILL-20002"}'

# Return part of the groceries: the points come back out of the purchase's unused points
PURCHASE=$(curl -s "http://localhost:5088/api/purchases?search=P-20001" | grep -o '"id":[0-9]*' | head -1 | cut -d: -f2)
curl -X POST http://localhost:5088/api/purchases/$PURCHASE/returns -H "X-Actor: user1" -H "Content-Type: application/json" \
     -d "{\"returnDate\":\"$TODAY\",\"reason\":\"Damaged item\",\"lines\":[{\"lineNumber\":1,\"amount\":20.50}]}"

# Run the daily job now, and see what each run did
curl -X POST http://localhost:5088/api/jobs/daily-runs -H "X-Actor: user1"
curl "http://localhost:5088/api/jobs/daily-runs?hasChanges=true"

# The rules in force today, and the history of the suspended member
curl "http://localhost:5088/api/earning-rules?appliesOn=$TODAY"
curl "http://localhost:5088/api/audit?entityType=Member&entityId=5"
```

## Endpoints

| Method | Path | Purpose |
| --- | --- | --- |
| GET | `/api/settings` | The programme settings, with the expiry date of points earned today |
| PUT | `/api/settings` | Change `expiryMonths`, `expiryNoticeDays`, `minimumRedemption`, `redemptionStep`, `claimWindowDays` |
| GET | `/api/categories` | List (`search`, paging) with each category's active rules |
| GET | `/api/categories/{id}` | One category |
| POST | `/api/categories` | Create (`code`, `name`) |
| PUT | `/api/categories/{id}` | Rename |
| GET | `/api/tiers` | List by threshold (`search`, paging) with member counts |
| GET | `/api/tiers/{id}` | One tier |
| POST | `/api/tiers` | Create (`code`, `name`, `minPoints`); members move at once |
| PUT | `/api/tiers/{id}` | Change name and threshold; members move at once |
| DELETE | `/api/tiers/{id}` | Remove a tier other than the base; its members move |
| GET | `/api/earning-rules` | List (`search`, `status`, `categoryId`, `allCategories`, `appliesOn`, paging) |
| GET | `/api/earning-rules/{id}` | One rule |
| POST | `/api/earning-rules` | Draft a rule (`code`, `name`, optional `categoryId`, `spendPerPoint`, `multiplier`, `validFrom`, optional `validTo`) |
| PUT | `/api/earning-rules/{id}` | Change a draft |
| POST | `/api/earning-rules/{id}/activate`, `/retire` | Change the status |
| GET | `/api/members` | List (`search`, `status`, `tierId`, `minPoints`, `hasOwedPoints`, paging) |
| GET | `/api/members/{id}` | One member with tier, balance, next tier and next expiry |
| POST | `/api/members` | Enrol (`number`, `name`) in the base tier |
| PUT | `/api/members/{id}` | Rename |
| POST | `/api/members/{id}/suspend`, `/reactivate`, `/close` | Change the status (optional `reason`); closing forfeits the points left |
| GET | `/api/members/{id}/balance` | Balance, totals by kind and points due to expire by date |
| GET | `/api/members/{id}/ledger` | Ledger entries, newest first (`type`, `from`, `to`, `reference`, paging) |
| GET | `/api/members/{id}/lots` | Points lots, oldest first (`open`, `expiresBy`, paging) |
| GET | `/api/purchases` | List (`memberId`, `search`, `from`, `to`, `status`, `categoryId`, `hasReturns`, paging) |
| GET | `/api/purchases/{id}` | One purchase with its lines and returns |
| POST | `/api/purchases` | Record a purchase (`memberId`, `reference`, `purchaseDate`, `lines` of `categoryId` and `amount`) |
| POST | `/api/purchases/quote` | The points a purchase would earn (`lines`, optional `purchaseDate`) |
| POST | `/api/purchases/{id}/returns` | Record a return (`returnDate`, optional `reason`, optional `lines` of `lineNumber` and `amount`) |
| GET | `/api/redemptions` | List (`memberId`, `search`, `from`, `to`, paging) |
| GET | `/api/redemptions/{id}` | One redemption with the lots it used |
| POST | `/api/redemptions` | Redeem (`memberId`, `points`, `description`, optional `reference`) |
| GET | `/api/jobs/daily-runs` | Runs of the daily job, newest first (`from`, `to`, `hasChanges`, paging) |
| GET | `/api/jobs/daily-runs/{id}` | One run with what it did per member |
| POST | `/api/jobs/daily-runs` | Run the daily job now |
| GET | `/api/audit` | Audit entries (`entityType`, `entityId`, `action`, `actor`, `from`, `to`, paging) |

Errors use problem details:

- `400` for invalid input, with field errors, and for unreadable bodies or query values.
- `404` for unknown records.
- `409` for invalid status changes, with a `code`, and for duplicates and stale updates.
- `422` for broken business rules, with a `code` such as:
  - `insufficient_points`, `redemption_below_minimum`, `redemption_not_in_steps`;
  - `purchase_too_old`, `purchase_in_future`, `member_suspended`, `member_closed`;
  - `return_exceeds_line`, `rule_conflict`, `rule_not_draft`;
  - `base_tier_required`, `duplicate_threshold`, `claim_window_too_long`.

## Project layout

```
src/
  domain/          Settings, categories, tiers, earning rules, members, lots and ledger, purchases, returns,
                   redemptions, the daily job's rules
  application/     Use cases, request validation, paging, DTOs, repository ports
  infrastructure/  Drizzle schema and repositories, change tracking with audit, events, the scheduled job,
                   seed data
  api/             Fastify routes, error mapping, settings, server start-up
drizzle/           SQL migrations
test/
  unit/            Domain, calculation and validation rules, no database
  integration/     The HTTP API against an in-memory SQLite database, including concurrent requests and the
                   schedule
```

The calculations live in plain classes without database access:

- `EarningCalculator` and `EarningRate` decide each line's rule and points.
- `PointsAccount` handles earning, oldest-first redemption, reversal, expiry, notices and forfeiting, and writes
  the ledger.
- `ReturnCalculator` works out the points a return reverses.
- `TierLadder` finds a member's tier.
- `DailyMaintenance` and `DailySchedule` hold the daily job's work and timing.

Routes only read the request and call an application service. Times come from a `Clock`, so tests use a manual
clock.

## License

Released under the MIT License. See [LICENSE](LICENSE).

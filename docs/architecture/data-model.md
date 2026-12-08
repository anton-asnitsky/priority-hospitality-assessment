# Data model notes

The schema itself is described in [services.md](services.md) section 5 and lives in the EF Core
migrations under `src/Booking.Infrastructure/Persistence/Migrations`. This page records the
database routines and their verified plans ([ADR 0018](adr/0018-database-access-via-routines.md) rule 2),
and the idempotent SQL script generated from the migrations (F-34).

## `public.available_rooms(p_hotel_id integer, p_check_in date, p_check_out date)` (F-12)

Returns the `Rooms` rows of the hotel with `Status = 'Active'` and no booking with `Status <> 'Cancelled'`
whose `[CheckIn, CheckOut)` overlaps `[p_check_in, p_check_out)`. A booking that ends on `p_check_in`
does not block (A-04).

- `LANGUAGE sql STABLE SECURITY INVOKER`, no `SET` clause, single `SELECT`: PostgreSQL inlines it into
  the caller's query, so the API's `ORDER BY "RoomNumber"` is part of one plan.
- The overlap test repeats the exclusion constraint `EX_Bookings_Room_NoOverlap` exactly:
  `daterange("CheckIn", "CheckOut", '[)') && ...` and `"Status" <> 'Cancelled'` (its partial-index
  predicate). Any change to that constraint must change this function in the same migration.
- `EXECUTE` is revoked from `PUBLIC` and granted to `booking_app` only (`GrantMatrixTests`).
- Called from `AvailabilityQuery` with `FromSql` (parameterised). The API validates the dates; the
  function also requires `p_check_in < p_check_out`, so equal, inverted or NULL dates return no rows
  (not every room, and no `daterange` error).
- Operators resolve through the caller's `search_path` (`pg_catalog` first; `booking_app` has no
  `CREATE` anywhere). A `SET search_path` clause would stop inlining, so the function has none.
- Follow-up: record `EXPLAIN (GENERIC_PLAN)` once Npgsql auto-prepare is switched on (ADR 0018).

### Plan (PostgreSQL 18.7, 12 rooms, 3,000 bookings, `EXPLAIN (ANALYZE, BUFFERS, COSTS OFF)`, 2026-12-07)

```
Sort  Sort Key: r."RoomNumber"
  ->  Hash Right Anti Join  Hash Cond: (b."RoomId" = r."Id")
        ->  Bitmap Heap Scan on "Bookings" b
              Recheck Cond: (daterange("CheckIn", "CheckOut", '[)') && '[2027-06-10,2027-06-13)'::daterange)
                            AND ("Status" <> 'Cancelled')
              ->  Bitmap Index Scan on "EX_Bookings_Room_NoOverlap"
                    Index Cond: (daterange("CheckIn", "CheckOut", '[)') && '[2027-06-10,2027-06-13)'::daterange)
        ->  Hash  ->  Seq Scan on "Rooms" r  Filter: ("HotelId" = 1) AND ("Status" = 'Active')
Execution Time: 0.192 ms (shared hit=14)
```

No `Function Scan` node: the function is inlined. Bookings are found through the exclusion
constraint's GiST index; `Rooms` (12 rows) is a sequential scan, which is the right choice at
this size. Re-check the plan when M7 adds hotels or rooms reach the thousands.

## `public.outbox_claim(p_batch integer, p_lease_seconds integer)` (F-52)

Leases up to `p_batch` pending `OutboxMessages` rows (`PublishedAt IS NULL AND NextAttemptAt <= now()`), oldest
`NextAttemptAt` first, and returns them. One statement, a `MATERIALIZED` CTE (`SELECT ... FOR UPDATE SKIP LOCKED`, evaluated exactly once) joined by
`UPDATE ... RETURNING`:
the claim moves `NextAttemptAt` forward by the lease and increments `AttemptCount`, so the relay publishes **without
holding a transaction open**, several booking-api replicas claim disjoint rows, and the rows of a relay that crashed
come back when the lease ends ([ADR 0006](adr/0006-async-messaging-with-outbox.md)).

- `LANGUAGE sql VOLATILE SECURITY INVOKER`, no `SET` clause; `EXECUTE` revoked from `PUBLIC` and granted to
  `booking_app` only (`GrantMatrixTests`). Called from `OutboxRelay` with `FromSql` (parameterised).
- Arguments are clamped (`p_batch` 1-500, `p_lease_seconds` 1-3600), so a bad value cannot scan or hide the table.
- Served by the partial index `IX_OutboxMessages_Pending ("NextAttemptAt", "Id") WHERE "PublishedAt" IS NULL`,
  which holds only pending rows; published rows are deleted after 7 days through `IX_OutboxMessages_PublishedAt`.
- `booking_app` has `SELECT, INSERT, UPDATE, DELETE` on `OutboxMessages` (DELETE for the retention clean-up only).
- Every row is updated twice on indexed columns (claim, published), so no update is HOT: the table has
  `autovacuum_vacuum_scale_factor = 0.01`, `autovacuum_vacuum_threshold = 1000`, `autovacuum_analyze_scale_factor = 0.02`.
- Tests: `Messaging/OutboxTests` (oldest first, lease hides claimed rows, a locked row is skipped).

## Idempotent SQL script `db/scripts/booking.sql` (F-34)

`db/scripts/booking.sql` holds every Booking migration as plain SQL, so a DBA can review and apply
the schema without the .NET SDK. It is generated, never edited by hand:

```bash
dotnet build -c Release && dotnet tool restore
sh db/generate-script.sh            # regenerate after adding a migration, and commit the result
```

The script is `dotnet ef migrations script --idempotent` with the UTF-8 BOM and CRs removed.
Each migration's statements run inside a `DO` block, guarded by its `__EFMigrationsHistory` row,
so the script applies only what a database is missing. Apply it as the DDL owner, never as
`booking_app`:

```bash
docker compose up -d --wait db
docker compose exec -T -e PGPASSWORD=dev-only-booking-migrator db \
  psql -h 127.0.0.1 -U booking_migrator -d booking -v ON_ERROR_STOP=1 --no-psqlrc -q < db/scripts/booking.sql
```

The script is checked in four ways:

| Check | Where |
|-------|-------|
| The committed script matches the migrations (a new migration without a regenerated script fails) | CI `backend`: `sh db/generate-script.sh --check` |
| Applying it twice to the compose database succeeds, and the seed has 12 rooms | CI `db` job |
| It builds the same database as EF Core's migrator: columns, constraints, indexes, routines, triggers, extensions, the ACLs of schemas, tables, sequences and routines, and the history rows | `SqlScriptTests.Script_builds_the_same_schema_as_the_migrations` |
| Applying it again changes nothing, EF Core then has no pending migration, and `booking_app` can read the seed | `SqlScriptTests` (the other three tests) |

One difference is expected. The script indents every statement in a `DO` block by four spaces,
including dollar-quoted routine bodies, so `pg_get_functiondef` shows that extra indentation.
The routines behave the same, and the schema test compares routine bodies without leading
whitespace.

Never edit a merged migration. A change is a new migration plus a regenerated script, and it
needs DBA review (project rule).

## `Hotels` (F-72)

```mermaid
erDiagram
  Hotels ||--o{ Rooms : "has"
  Rooms ||--o{ Bookings : "(RoomId, HotelId)"
  Hotels {
    int Id PK "seeded, never generated; CHECK Id gt 0"
    varchar Name UK "100"
    varchar City "60"
    varchar TimeZone "64, IANA id; CHECK shape"
  }
```

- **Seed** (migration `AddHotels`): 1 Grand Hotel (Tel Aviv), 2 Red Sea Resort (Eilat), both `Asia/Jerusalem`; rooms
  13-20 for hotel 2 (3 Standard, 3 Deluxe, 2 Suite) numbered like the Grand Hotel's, which the existing unique index
  `IX_Rooms_HotelId_RoomNumber` allows. A new hotel is a new migration (reference data, like rooms).
- **Keys**: `FK_Rooms_Hotels_HotelId`; `AK_Rooms_Id_HotelId (Id, HotelId)` exists only as the target of
  `FK_Bookings_Rooms_RoomId_HotelId (RoomId, HotelId)`, which replaces `FK_Bookings_Rooms_RoomId`, so the database
  refuses a booking whose hotel is not its room's. Its index `IX_Bookings_RoomId_HotelId` replaces `IX_Bookings_RoomId`.
  All restrict: no hotel or room with bookings can be deleted. Existing rows were all hotel 1 (the column default since
  F-10), so the keys hold without a data fix.
- **Lock profile**: `Up()` runs in one transaction holding ACCESS EXCLUSIVE locks on `Bookings` (drop constraint) and
  `Rooms` (add unique constraint), then builds `IX_Bookings_RoomId_HotelId` and checks the new FK by scanning
  `Bookings`; searches and bookings wait until commit, milliseconds at demo volume. On a large `Bookings` table the next
  such change must split it: `CREATE INDEX CONCURRENTLY`, then `ADD CONSTRAINT ... NOT VALID` and `VALIDATE CONSTRAINT`
  in separate migrations.
- **Follow-up**: `Bookings.HotelId` still defaults to 1 (F-10). The composite FK already rejects a wrong default for a
  hotel-2 room; dropping the default (a new migration) would make every insert name its hotel.
- **Grants** (`booking_app`): SELECT only (`GrantMatrixTests`).
- **Time zone**: the CHECK only rejects text that is not shaped like an IANA id; `HotelDirectory` logs an error and
  uses the default zone (`Hotel:TimeZone`) for an id the runtime does not know.
- **Rollback**: `Down()` raises an error while any booking is outside hotel 1, so it never drops booking history;
  otherwise it restores `FK_Bookings_Rooms_RoomId` and removes the hotel 2 rooms and `Hotels`.
- **Plan** (`available_rooms(2, ...)`, PostgreSQL 18.7, 20 rooms in 2 hotels, 3,000 bookings and 6,000 occupied
  nights, 2026-12-08): `Seq Scan on "Rooms"` (`HotelId = 2`, 8 of 20 rows) with a `Nested Loop Anti Join` probing
  `Index Only Scan using "PK_RoomNightOccupancy"` per room; execution 0.06 ms, 25 shared buffers. Rooms stay a
  sequential scan only because the table has 20 rows; as rooms grow, the existing unique index
  `IX_Rooms_HotelId_RoomNumber`, which leads with `HotelId`, serves the hotel filter, so no new index is needed.
- **Staff scoping** (F-72 part 2): guest history (`read.GuestBookingHistory`) and the preferences recent-stay check
  (`Bookings`) add `"HotelId" = ANY (@hotelIds)` (one `int[]` parameter, one cached plan) on top of the existing
  `GuestId` indexes; an empty array matches nothing. No index was added: the hotel filter runs on one guest's few
  rows. A `(GuestId, HotelId, CheckIn DESC, BookingId DESC)` index pays off only if a guest ever has hundreds of rows.

## `GuestPreferences` (F-70)

```mermaid
erDiagram
  Guests ||--o| GuestPreferences : "has (F-70)"
  GuestPreferences {
    uuid GuestId PK "FK Guests.Id, cascade (backstop only)"
    varchar RoomType "null or Standard / Deluxe / Suite"
    varchar Floor "null or Low / Middle / High"
    varchar BedType "null or King / Queen / Twin"
    text_array DietaryRestrictions "NOT NULL, codes only (special-category data)"
    timestamptz DietaryConsentAt "set if and only if DietaryRestrictions is not empty"
    timestamptz UpdatedAt
  }
```

- **Grants** (`booking_app`): SELECT, INSERT, UPDATE, DELETE; no TRUNCATE (`GrantMatrixTests`).
- **Constraints**: `CK_GuestPreferences_RoomType`, `_Floor`, `_BedType` (closed lists or NULL);
  `_Dietary_Codes` (`<@` the 8 codes, no NULL element: no free text, the RR-14 G2 condition);
  `_Dietary_Consent` (`(cardinality = 0) = (DietaryConsentAt IS NULL)`: no dietary data without consent and no
  consent time without data). Repeated codes are removed by the domain, not by a CHECK.
- **Indexes**: the primary key only; every access is by guest id. No GIN index on `DietaryRestrictions` on
  purpose: it would only make "all guests with code X" queries cheap, which this data should not have.
- **Concurrency**: a save runs in a transaction holding the per-guest advisory lock that erasure and new bookings
  take, so two saves serialise (the second sees the first's row) and a save cannot bring preferences back after
  an erasure. No row version: only the guest writes, a PUT replaces the whole row, last writer wins.
- **Erasure**: the row is deleted inside the erasure transaction (ADR 0015 step 2); the FK cascade is only a
  backstop, because guests are anonymised, not deleted.
- **Data minimisation**: no row when nothing is set; no values in `AuditLog`, the event store or the outbox
  (`GuestPreferences` raises no domain events).
- **Change cost**: a new dietary code, floor, bed or room type needs a migration replacing the CHECK (room types
  are now listed in booking `Rooms`, pricing, analytics and here).

## Analytics database `analytics` (F-68)

analytics-api's own database (services.md 6.4), migrated by `analytics_migrator`, used at run time by `analytics_app`
(ADR 0018; `db/init/04-create-analytics-database.sh`: CONNECTION LIMIT 20, `statement_timeout` 30 s,
`idle_in_transaction_session_timeout` 60 s, time zone UTC, PUBLIC revoked). Neither table holds personal data.

```mermaid
erDiagram
    BookingFacts {
        uuid BookingId PK
        int HotelId
        varchar RoomType
        date CheckIn
        date CheckOut
        int Nights
        numeric TotalAmount "12,2"
        char Currency "3"
        bool Cancelled
        timestamptz BookedAt "nullable, set once"
        timestamptz CancelledAt "nullable, set once"
        bigint StreamVersion
        timestamptz UpdatedAt
    }
    RoomInventory {
        int RoomId PK
        int HotelId
        varchar RoomType
        varchar Status
    }
```

| Table | `analytics_app` | Constraints | Indexes and the query they serve |
|-------|-----------------|-------------|----------------------------------|
| `BookingFacts` | SELECT, INSERT, UPDATE (an event never deletes a fact) | dates ordered, `Nights = CheckOut - CheckIn`, room type, total >= 0, currency `^[A-Z]{3}$`, hotel > 0, stream version >= 1 | `IX_BookingFacts_ActiveStays (HotelId, CheckOut, CheckIn) WHERE NOT Cancelled`: occupancy and revenue (stays overlapping the range; `CheckOut` leads so past stays are skipped); `(HotelId, BookedAt)` and `(HotelId, CancelledAt) WHERE CancelledAt IS NOT NULL`: the trend (BitmapOr) |
| `RoomInventory` | SELECT, INSERT, UPDATE, DELETE (replaced on each reload) | room type, status, hotel > 0 | `(HotelId, RoomType)`: sellable rooms |

Ordering: the highest `StreamVersion` decides the current state; `BookedAt` and `CancelledAt` are set once from
whichever event carries them, so out-of-order queues still count both. Concurrency: PostgreSQL `xmin` as the row
version (as `Bookings`), so two events of one booking applied at once make the loser retry. The idempotent script is
`db/scripts/analytics.sql`, checked like `booking.sql` (`--check` in CI, applied twice in the `db` job and in
`ContractAndPrivilegeTests`). Known cost: the room-type CHECK repeats booking's enum, as pricing's does, so a new room
type needs a migration in three databases.

## Loyalty database `loyalty` (F-71)

loyalty-api's own database (services.md 6.5), migrated by `loyalty_migrator`, used at run time by `loyalty_app`
(ADR 0018; `db/init/05-create-loyalty-database.sh`, the same role settings as analytics). It holds guest ids and
amounts only: no name, e-mail or other contact data.

```mermaid
erDiagram
    Members ||..o{ PointsLedger : "GuestId (logical, no FK)"
    Members ||..o{ BookingAccruals : "GuestId (logical, no FK)"
    Members {
        uuid GuestId PK
        varchar Tier "nullable: below Silver or erased"
        int PointsBalance "posted"
        int PendingPoints
        date NextPostingOn "nullable"
        int StreamVersion "LoyaltyTierChanged stream"
        timestamptz CreatedAt
        timestamptz UpdatedAt
        timestamptz ErasedAt "nullable"
    }
    BookingAccruals {
        uuid BookingId PK
        uuid GuestId
        int HotelId
        date CheckOut
        int Points
        bool Cancelled
        int StreamVersion
        timestamptz UpdatedAt
    }
    PointsLedger {
        bigint Id PK
        uuid GuestId
        uuid SourceEventId UK
        varchar Kind
        int Points "signed, never 0"
        uuid BookingId "nullable"
        timestamptz OccurredAt
        timestamptz RecordedAt
        varchar ReasonCode "Manual only"
        varchar ActorRole "Manual only"
    }
    TierRules {
        varchar Tier PK
        int Rank UK
        int MinPoints UK
        numeric DiscountPercent
        bool LateCheckout
    }
```

| Table | `loyalty_app` | Constraints | Indexes and the query they serve |
|-------|---------------|-------------|----------------------------------|
| `Members` | SELECT, INSERT, UPDATE | tier in the three names or null, pending >= 0, stream version >= 0, an erased member has no tier, nothing pending and nothing to post | `IX_Members_NextPostingOn WHERE NextPostingOn IS NOT NULL`: the posting job's "stays ended by today" |
| `BookingAccruals` | SELECT, INSERT, UPDATE | points >= 0, a cancelled booking holds 0, stream version >= 1, hotel > 0 | `(GuestId)`: recomputing a member's balances |
| `PointsLedger` | **SELECT, INSERT only** (append-only audit trail) | kind in `Earn`/`Adjust`/`Reverse`/`Manual`, points <> 0, a `Manual` row has a reason and a role and no booking, other kinds a booking and neither | unique `SourceEventId`: one entry per event (redelivery cannot credit twice); `(GuestId, Id)`: the ledger page, newest first |
| `TierRules` | SELECT | tier name, rank >= 1, min points > 0, discount 0-50 % | unique `Rank`, unique `MinPoints`; seeded by the migration |
| `OutboxMessages` | SELECT, INSERT, UPDATE, DELETE + `outbox_claim` | as booking's (F-52) | as booking's |

Ordering: per booking, the highest `StreamVersion` decides; the ledger entry is the change of the booking's points, so
the ledger always sums to the balances. Concurrency: `xmin` row version on `Members` and `BookingAccruals`; a
concurrent event for the same member makes the loser retry (transient), and the unique `SourceEventId` stops a
duplicate that slipped past the version check. No foreign keys: a ledger row or accrual can exist before its member row
is committed in the same transaction, and erasure keeps them; the links are logical. Retention: like the bookings
(ADR 0015), the pseudonymous ledger and accruals are kept after erasure for the bookings' retention period. The idempotent script is `db/scripts/loyalty.sql`, checked like the
others (`--check` in CI, applied twice in the `db` job, which also checks the three seeded tiers and that
`DELETE FROM "PointsLedger"` is refused for `loyalty_app`).

## Pricing `MemberTiers` (F-71 part 2)

A projection in pricing-api's database `pricing` (services.md 6.2), next to `BookedStays` and `RoomInventory`: one row
per member or erased guest pricing has heard of, a random guest id and a tier, nothing else.

| Column | Type | Notes |
|--------|------|-------|
| `GuestId` | uuid PK | the guest's public id (same as booking and loyalty) |
| `Tier` | varchar(16), nullable | `Silver`, `Gold`, `Platinum` or null (none, unknown or erased) |
| `StreamVersion` | int | version in `member-{guestId}`, >= 1; 0 only for a tombstone written before any tier event |
| `Erased` | bool | `GuestErased` seen: no tier, and no later event changes the row |
| `UpdatedAt` | timestamptz | |

`pricing_app` has SELECT, INSERT, UPDATE (no DELETE: erasure is a tombstone). Checks: tier in the three names or null,
stream version >= 1 (0 only when erased), an erased row has no tier. Retention: a member's row lives as long as the
member; a tombstone (random guest id, no tier, erasure time) is kept indefinitely so a late tier event cannot bring the
tier back (RR-39); a purge, if ever needed, would be a migrator-owned job for tombstones older than the queue window,
never a DELETE grant for `pricing_app`. No secondary index: every read and write is by the key.
Concurrency: `StreamVersion` and `Erased` are concurrency tokens, so a tier change and an erasure handled at once from
their two queues cannot overwrite each other; the loser retries and re-reads (as for `BookedStays`). Migration
`AddMemberTiers`; the idempotent script is `db/scripts/pricing.sql`.

# ADR 0005 - Double-booking prevention

- **Status:** Accepted (G2, 2026-12-06)
- **Date:** 2026-12-06
- **Deciders:** `arch-architecture-lead` (approver), `arch-software-architect` (author), `dba-tech-leader`, `dev-tech-leader`
- **Traces:** R-01, R-02, R-06, R-08, R-09, R-13, A-04; F-10, F-13, F-14, F-15, F-44; vision principle "Correct first"

## Context and problem statement

A room must never be booked for overlapping nights (`[checkIn, checkOut)`,
checkout day is free - A-04). Two guests can submit the same room and dates at
the same instant, the API may run several replicas (M4+), and the availability
search may be cached (M5). F-13 requires: two concurrent requests -> exactly one
201, the other 409. `PUT` must also not silently overwrite a concurrent change.

## Decision drivers

- Correct under any concurrency and any number of API instances
- Simple to implement in M1 and to prove with an integration test on real PostgreSQL
- Precise, friendly HTTP semantics (409 with a clear `code`)
- Low lock contention; no long transactions
- Survives future write paths (staff tools, imports) that bypass the application code

## Considered options

1. **PostgreSQL exclusion constraint on `(RoomId, daterange)` for non-cancelled bookings + optimistic concurrency token**
2. Application-level check-then-insert (with or without an in-process lock)
3. `SERIALIZABLE` transaction isolation around check + insert
4. `SELECT ... FOR UPDATE` on the room row (pessimistic lock)
5. PostgreSQL advisory lock per room (`pg_advisory_xact_lock(roomId)`)
6. Room-night table with a unique key `(RoomId, Night)`

| Option | Pros | Cons |
|--------|------|------|
| 1 Exclusion constraint | Declarative invariant in the DB; holds for every writer and replica; no locks held by the app; GiST index also speeds the availability query | PostgreSQL-specific (accepted: PostgreSQL chosen); needs `btree_gist` extension; error must be mapped (`23P01`) |
| 2 App check | Trivial | **Race condition** between check and insert; an in-process lock fails with 2+ replicas; rejected |
| 3 Serializable | Correct; portable | Serialization failures (`40001`) on unrelated rows; needs retry loops; harder to map to a precise 409; throughput drops under load |
| 4 Row lock | Correct; portable | Serialises all bookings for a room even for disjoint dates; easy to forget on new write paths; deadlock risk if multiple rooms are locked |
| 5 Advisory lock | Correct, fine-grained | Invisible convention; every writer must remember it; not visible in the schema |
| 6 Room-night table | Portable unique constraint | One row per night; updates must delete/insert nights; duplicates the booking; more code |

## Decision outcome

**Chosen: option 1, plus an optimistic concurrency token for updates.**

```sql
CREATE EXTENSION IF NOT EXISTS btree_gist;
ALTER TABLE "Bookings" ADD CONSTRAINT "EX_Bookings_Room_NoOverlap"
  EXCLUDE USING gist ("RoomId" WITH =, daterange("CheckIn", "CheckOut", '[)') WITH &&)
  WHERE ("Status" <> 'Cancelled');
ALTER TABLE "Bookings" ADD CONSTRAINT "CK_Bookings_Dates" CHECK ("CheckOut" > "CheckIn");
```

(Exact DDL owned by the DBA team in F-10 via an EF Core migration; statuses
`CheckedIn`/`CheckedOut` still occupy the room, so only `Cancelled` is excluded.)

| Situation | Mechanism | HTTP |
|-----------|-----------|------|
| Overlap on create or update (incl. a concurrent winner) | Exclusion constraint raises SQLSTATE `23P01`; Infrastructure translates to `RoomUnavailable` | **409** `room_unavailable` |
| Friendly pre-check (common case, no race) | Application queries overlap before saving (same rule) | 409 `room_unavailable` |
| Two concurrent `PUT`/`DELETE` on the same booking | `xmin` concurrency token (Npgsql `IsRowVersion` on `uint xmin`) -> `DbUpdateConcurrencyException` | **409** `concurrency_conflict` |
| Update of a cancelled or started booking | Domain rule in `Booking.ChangeStay` / `Cancel` | **409** `booking_not_modifiable` |
| Cancellation | Status -> `Cancelled`; constraint predicate releases the nights immediately | 204 |

Each command is a single short transaction (default `READ COMMITTED`): load ->
domain checks -> `SaveChanges` (booking + audit, later + event store + outbox).
Booking writes stay EF Core `SaveChanges`, not a stored procedure: the constraint
already guards every writer, so a write routine would add no correctness and would
duplicate domain rules ([ADR 0018](0018-database-access-via-routines.md), accepted at G2 - D-17).
If writes are ever sealed through EF Core stored-procedure mapping, the routine
must let `23P01` propagate and report `xmin` and rows affected through `INOUT`
parameters so this table still holds.

**Proof (F-13, F-44):** integration test on Testcontainers PostgreSQL launches
N (e.g. 20) parallel `POST /api/bookings` for the same room and dates and
asserts exactly one 201 and N-1 409, and one row in the table. Tests for
adjacent stays (checkout = next checkin) assert both succeed. The EF InMemory
provider is prohibited precisely because it cannot run this test.

**Defence in depth across the stack:** SPA shows only searched rooms and handles
409; the cached search is advisory; the domain pre-check gives fast feedback;
the **database constraint is the guarantee**.

### Consequences

- Good: correctness does not depend on the number of replicas, caching, or on
  every future code path remembering a lock.
- Good: the GiST index backing the constraint serves the availability query
  (`NOT EXISTS ... && daterange(...)`), implemented as the DBA-owned SQL function
  `available_rooms(...)` ([ADR 0018](0018-database-access-via-routines.md)).
- Bad: ties the invariant to PostgreSQL. A move to SQL Server would require
  option 6 or 4; recorded here as the exit path.
- Bad: provider-specific exception mapping lives in Infrastructure (one place,
  unit-tested with the real SQLSTATE in integration tests).
- Neutral: event sourcing (ADR 0007) keeps `Bookings` as the state table, so the
  constraint keeps guarding writes after M5.

## Links

- [`../services.md`](../services.md) section 8.1
- PostgreSQL docs: exclusion constraints, range types, `btree_gist`
- [ADR 0002](0002-postgresql-as-database.md) (why PostgreSQL), [ADR 0018](0018-database-access-via-routines.md) (data access via routines - accepted, D-17), [ADR 0007](0007-event-sourced-audit-and-cqrs.md), [ADR 0013](0013-availability-caching-redis.md) (cache never on the write path), [`../../api/openapi.yaml`](../../api/openapi.yaml) (409 codes)

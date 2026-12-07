# ADR 0007 - Event-sourced audit trail and CQRS

- **Status:** Accepted (G2, 2026-12-06)
- **Date:** 2026-12-06
- **Deciders:** `arch-architecture-lead` (approver), `arch-software-architect` (author), `dba-tech-leader`, `dev-tech-leader`, `arch-security-architect` (audit / GDPR)
- **Traces:** R-13, R-14, B-15, B-17, B-21, B-22; F-18, F-54, F-55, F-62, F-68

## Context and problem statement

M1 writes `AuditLog(Id, Action, EntityType, EntityId, UserId, Timestamp)` in the
same transaction as each change (R-14, F-18). M5 adds event sourcing for the
audit trail (B-21, F-54: append-only event store, AuditLog as a projection,
replayable history) and CQRS (B-22, F-55: commands through the write model,
queries from denormalised read models). Constraints: the mandated `Bookings`
and `AuditLog` tables must keep their columns and meaning; the double-booking
guarantee (ADR 0005) must keep working; nothing in M1-M4 may need a rewrite.

## Decision drivers

- R-14 stays true: an audit row per create / update / cancel, same transaction, never updated or deleted
- Double-booking invariant stays a database constraint on `Bookings`
- Replayable, tamper-evident history per booking
- Read models for availability, guest history and analytics that can be rebuilt
- Simplest thing that satisfies B-21/B-22 credibly; no new database product
- GDPR: erasure must not require rewriting an "immutable" log

## Considered options

**Event sourcing scope**

| Option | Pros | Cons |
|--------|------|------|
| A. **Hybrid: state table `Bookings` remains the write model; domain events appended to an event store in the same transaction** | Keeps the exclusion constraint and EF Core aggregates; history replayable; tiny change from M1 (interceptor already sees domain events) | Two representations of state - must be proven consistent (replay test) |
| B. Full event sourcing: stream is the source of truth, `Bookings` becomes a projection | "Pure" ES | Overlap invariant can no longer be a synchronous DB constraint on the source of truth -> needs a reservation table or locking; big rewrite of M1; high risk |
| C. Dedicated event store product (EventStoreDB / KurrentDB, Marten) | Purpose-built features | New infrastructure or a second persistence library; licence/ops questions; overkill for the scale |

**Read-model update style**

| Option | Pros | Cons |
|--------|------|------|
| **Inline projections (same transaction) for Booking-local read models** | Strong consistency, read-your-writes, no lag, no background process | Write latency slightly higher; projection bugs fail the command (caught by tests) |
| Async projector from the event store (checkpointed) | Decoupled; scales | Lag; read-your-writes problems on `/guest/:id` right after booking |
| Read models in another service via events | Isolation | Right for Analytics (separate service), wrong for Booking's own queries |

## Decision outcome

**Chosen: option A (hybrid event-sourced audit) with inline projections for
Booking's own read models; Analytics is a separate event-fed read side.**

### Event store (Booking DB, M5)

| Column | Notes |
|--------|-------|
| `GlobalPosition` bigint identity PK | Total order for replay and catch-up feeds |
| `StreamId` text | `booking-{id}` (also `guest-{id}`, `room-{id}`) |
| `StreamVersion` int | **Unique (`StreamId`, `StreamVersion`)** = optimistic concurrency on the stream |
| `EventId` uuid unique | Also the integration `eventId` |
| `EventType`, `EventVersion` | Domain event name + schema version (upcasters on read) |
| `Data` jsonb | Domain event payload - **no PII** (guest referenced by id only) |
| `Metadata` jsonb | `userId`, `role`, `correlationId`, `causationId`, `traceId` |
| `OccurredAt` timestamptz | UTC |

Append-only: the API role (`booking_app`) has `INSERT, SELECT` only; no
`UPDATE`/`DELETE` grants, plus a trigger rejecting them (threat model T-32);
DDL only through the `migrate` container's owner role; optionally a hash chain
column (`PrevHash`) for tamper evidence (security architect).

### One transaction per command (M5)

```mermaid
flowchart LR
  CMD["Command handler"] --> AGG["Booking aggregate<br/>raises domain events"]
  AGG --> SC["SaveChanges interceptor"]
  SC --> T1[("Bookings - state, exclusion constraint")]
  SC --> T2[("BookingEvents - append")]
  SC --> T3[("AuditLog - inline projection")]
  SC --> T4[("read.GuestBookingHistory<br/>read.RoomNightOccupancy - inline")]
  SC --> T5[("OutboxMessage - integration event")]
```

All five writes commit or roll back together. They stay EF Core `SaveChanges`
inserts from the interceptor; per [ADR 0018](0018-database-access-via-routines.md)
(accepted at G2, D-17) no write routine is introduced, and any future stored-procedure
mapping must cover every table in this transaction and contain no transaction
control (a procedure called inside a transaction block cannot `COMMIT`).

### AuditLog as a projection (R-14 preserved)

| Domain event | AuditLog row |
|--------------|--------------|
| `BookingCreated` | `Action=Created, EntityType=Booking, EntityId={id}, UserId=metadata.userId, Timestamp=OccurredAt`, `EventId` |
| `BookingDatesChanged` | `Action=Updated`, `Changes` = previous/current |
| `BookingCancelled` | `Action=Cancelled` |
| `GuestErased` | `Action=Erased, EntityType=Guest` |

- Same columns, same transaction, same append-only rule: R-14 and F-18 hold
  before and after M5. Only *who* writes the row changes (M1: interceptor from
  domain events; M5: projector from stored events - same interceptor, same input).
- `AuditLog.EventId` (additive, unique) links each row to its source event and
  makes the projection idempotent.
- Rows written before M5 keep `EventId = null`. The M5 migration creates one
  `BookingImported` baseline event per existing booking so every stream is
  replayable from version 1; legacy audit rows are not rewritten.
- The audit log is a **legal record and is never rebuilt destructively**:
  "rebuild" for AuditLog means *verify* - replay into a scratch table and diff
  against `AuditLog` (a scheduled consistency check / test).

### CQRS read models

| Read model | Store | Updated | Serves |
|------------|-------|---------|--------|
| `read.RoomNightOccupancy (RoomId, Night, BookingId)` | Booking DB | inline | `GET /api/rooms/availability` (then Redis cache-aside, ADR 0013) |
| `read.GuestBookingHistory` (denormalised: room number/type, nights, status, total) | Booking DB | inline | `GET /api/guests/{id}/bookings` |
| `GET /api/bookings/{id}` | write model | - | Single-row lookup; always current |
| Analytics facts (`BookingFacts`, `OccupancyDaily`, revenue) | Analytics DB | async via RabbitMQ | F-68 dashboard |

Commands (`ICommandHandler`) only use aggregates and repositories; queries
(`IQueryHandler`) only use read ports - enforced by the architecture test (ADR 0003).
Note: `RoomNightOccupancy` serves *reads*; the overlap *guarantee* remains the
exclusion constraint on `Bookings`.

### Rebuild strategy

| Target | How | When |
|--------|-----|------|
| Booking read models (`read.*`) | CLI/admin command `projections rebuild <name>`: build `read.<name>_next` by replaying `BookingEvents` ordered by `GlobalPosition`, catch up from the last position under a short advisory lock, swap tables in one transaction, record `ProjectionCheckpoints` | Projection schema change or suspected drift; versioned projections (`ProjectionVersion`) |
| Analytics, Loyalty, Pricing projections | Truncate own tables, replay from Booking `GET /internal/events?afterPosition=` (envelope format), then resume queue consumption; idempotency makes the overlap safe | New service, schema change, data loss |
| AuditLog | Verify only (diff), never rewrite | Scheduled check |
| Booking state from events | `BookingReplayer.Fold(stream)` must equal the `Bookings` row - property test in CI | Every build |

### GDPR interaction (F-62)

Events and audit rows contain ids, not personal data. Erasure anonymises the
`Guests` row (and preferences), appends `GuestErased`, and publishes it; the
event store and audit log stay intact and lawful. Retention basis confirmed by
the security architect in [ADR 0015](0015-gdpr-erasure-with-event-sourcing.md)
(7 years, legal obligation; residual risk RR-11).

### Consequences

- Good: B-21 and B-22 delivered with one PostgreSQL database, no new product,
  and zero change to the mandated tables or to ADR 0005.
- Good: read-your-writes everywhere inside Booking; eventual consistency only
  across service boundaries (documented in `services.md` 8.4).
- Bad: dual representation (state + events) - mitigated by the replay-equals-state
  test and by writing both from the same domain events in one transaction.
- Bad: inline projections add a few inserts per command; acceptable at hotel
  scale and measured in the k6 run (F-63).
- Neutral: switching an inline projection to async later is a configuration of
  the projector, not a redesign.

## Implementation notes

- **F-18 (M1, 2026-12-07):** the `AuditLog` projection ships ahead of the event
  store. `Booking` raises domain events (`BookingCreated`); `AuditInterceptor`
  (a `SaveChangesInterceptor` in `Booking.Infrastructure/Auditing`) turns each
  pending event into an `AuditLog` row in the same `SaveChanges`, records the
  acting user (`sub`) and the trace id, then clears the events so a retried save
  (deadlock retry in `BookingStore`) writes each row once. A failed save rolls the
  row back with the change. `Changes` holds ids, dates and amounts only. An event
  type with no projection throws, so a new event cannot skip the audit silently.
  F-14/F-15 add `BookingUpdated` / `BookingCancelled`; the event store and the
  outbox (B-21, B-22) reuse the same events later.
  Caveats (DBA review): only a context built through DI has the interceptor, so
  test fixtures and the design-time factory write bookings without audit rows;
  and a retry must reuse the same tracked context, because the events are
  cleared when the rows are added, not when the save commits.
- **F-54 (M5, 2026-12-07):** the event store ships as described above, in the
  `AddEventStore` migration. `AuditInterceptor` now appends each pending domain
  event to `BookingEvents` (next `StreamVersion` per `booking-{id}`, `EventId` a
  UUIDv7 from `OccurredAt`, `Metadata` = `userId`, `role`, `correlationId`,
  `traceId`), projects the same event into `AuditLog` with that `EventId`, and
  hands both ids to `OutboxWriter`, so the stored event, its audit row and its
  integration event share one id and version and commit together. Stored types:
  `BookingCreated`, `BookingDatesChanged` (the domain `BookingUpdated`),
  `BookingCancelled`, `BookingImported`; `EventVersion` is 1 and an unknown type
  or version fails on read instead of being skipped. Append-only is enforced
  three ways: `booking_app` has `SELECT, INSERT` (plus sequence `USAGE`) only, a
  row trigger rejects `UPDATE`/`DELETE` and a statement trigger rejects
  `TRUNCATE` even for the owner (T-32, grant tests). `BookingReplayer.Fold`
  rebuilds a booking and the integration tests prove it equals the `Bookings`
  row after create, change and cancel; timestamps are compared at PostgreSQL's
  microsecond precision.
  **Deviation (baseline version):** the `BookingImported` baseline gets
  `StreamVersion = max(1, number of AuditLog rows for the booking)`, not 1.
  Since F-52 the integration events already published for a booking carried
  versions 1..n counted from its audit rows, and consumers (pricing-api) drop an
  event whose version is not newer than the last one seen; starting imported
  streams at 1 would make the next real change look stale to them. A stream
  therefore starts at its baseline version, and replay checks for gaps after
  the first event only.
  **Deferred:** the optional `PrevHash` hash chain (tamper evidence beyond the
  grants and triggers), `causationId` in `Metadata` (no command causes another
  yet), the `GET /internal/events?afterPosition=` catch-up feed (with F-68), and
  the `read.*` read models plus the AuditLog verify job (F-55).
- **F-55 (M5, 2026-12-07):** the two Booking read models ship in schema `read`
  (migration `AddReadModels`, backfilled from `Bookings`).
  `read.RoomNightOccupancy (RoomId, Night, BookingId)` holds one row per night of
  a non-cancelled booking, keyed by (`RoomId`, `Night`).
  `read.GuestBookingHistory` holds one denormalised row per booking (room number
  and type, nights, status, total).
  `AuditInterceptor` calls `ReadModelProjector` in the same `SaveChanges` as the
  change, its events, its audit rows and its outbox rows. The projector writes
  the history row and replaces only the nights the booking no longer holds, so
  every read inside Booking is read-your-writes.
  `public.available_rooms` keeps its signature and rights but now probes the
  occupancy model (`CREATE OR REPLACE`, ADR 0018 rule 7).
  `GET /api/guests/{id}/bookings` reads the history model without a join, and
  `IGuestBookingsQuery` returns contract rows.
  `GET /api/bookings/{id}` stays on the write model as planned.
  The overlap guarantee is still the exclusion constraint (ADR 0005). The
  occupancy key is a second guard, and a violation of it is translated to the
  same `room_unavailable` 409.
  Handlers stay explicit, with no mediator (D-02). `CqrsTests` enforce the
  split: no command handler depends on a read port (`*Query`), and no query
  handler depends on `IUnitOfWork`.
  **Rebuild, simplified from the table above:** `booking-api projections rebuild`
  runs as `booking_migrator`, because `booking_app` may not delete history rows.
  It replays `BookingEvents` through `BookingReplayer.Fold` and the same
  `ReadModelRows.For` the inline projection uses, and replaces both tables in
  one transaction. That transaction holds an `EXCLUSIVE` lock on the event store
  and the read models: searches keep reading the old rows and writers wait.
  `projections verify` only reports drift (exit code 3). At hotel scale this
  takes seconds. The `_next` shadow tables, `ProjectionCheckpoints` and
  `ProjectionVersion` are left until a projection is too large to replace under
  a lock or becomes asynchronous (F-68 Analytics keeps its own async read side).
  The AuditLog verify job and the `/internal/events` feed stay deferred to F-68.
  Review notes (DBA, security): both read tables have a foreign key to
  `Bookings`, so invented nights are rejected; `verify` reads one repeatable-read
  snapshot; `rebuild` gives up after a 5 s lock wait; a taken room-night logs a
  drift warning; a migration that changes `Rooms` data must be followed by
  `projections rebuild`. **Proposed, not decided:** a scheduled `verify` with an
  alert (threat model T-62), and a retention purge for occupancy rows of past
  nights (they only grow; history rows are kept, and erasure stays the
  anonymisation of `Guests`, ADR 0015).

## Links

- [`../services.md`](../services.md) sections 5, 8.4; [`../events/README.md`](../events/README.md)
- [ADR 0003](0003-clean-architecture-in-services.md), [ADR 0005](0005-double-booking-prevention.md), [ADR 0006](0006-async-messaging-with-outbox.md), [ADR 0018](0018-database-access-via-routines.md) (data access and grant model); caching [ADR 0013](0013-availability-caching-redis.md); GDPR [ADR 0015](0015-gdpr-erasure-with-event-sourcing.md)

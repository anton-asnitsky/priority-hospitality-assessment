# Integration event contracts

> **Owner:** `arch-software-architect` - **Reviewers:** `dev-tech-leader`, `arch-security-architect`
> **AI-DLC:** Inception 2.8 Contract Design - **Issue:** F-32
> **Status:** Approved at gate **G2** by Anton, 2026-12-06 - **Date:** 2026-12-06
> Decisions: [ADR 0006](../adr/0006-async-messaging-with-outbox.md) (messaging),
> [ADR 0007](../adr/0007-event-sourced-audit-and-cqrs.md) (event store),
> [ADR 0019](../adr/0019-asyncapi-event-contracts.md) (AsyncAPI contract).

Integration events are the **published language** between services (B-23).
They are introduced in M5; the mandatory scope (M0-M3) publishes nothing. The
JSON Schemas in this folder are the source of truth **for payloads**; the C#
records in `src/Booking.Contracts` must match them (a contract test validates
serialised samples against these schemas in CI).

**Transport contract:** [`docs/api/asyncapi.yaml`](../../api/asyncapi.yaml)
(AsyncAPI 3.0) describes the broker, exchanges, routing keys, consumer queues,
who sends and who receives, AMQP bindings and headers. Its message payloads are
`$ref`s to the schemas here - never copies. Change both in the same PR as the
code; CI lints the AsyncAPI file and a topology test compares it with the
declared RabbitMQ topology ([ADR 0019](../adr/0019-asyncapi-event-contracts.md)).
Sections 1 and 5 below are the human-readable summary of that file.

## 1. Catalogue

| Event | v | Producer | Consumers | Trigger | Schema |
|-------|---|----------|-----------|---------|--------|
| `BookingCreated` | 1 | booking | notification, analytics, loyalty, pricing, booking (realtime) | `POST /api/bookings` committed | [booking-created.v1](booking-created.v1.schema.json) |
| `BookingDatesChanged` | 1 | booking | notification, analytics, loyalty, pricing, booking (realtime) | `PUT /api/bookings/{id}` changed dates and/or room | [booking-dates-changed.v1](booking-dates-changed.v1.schema.json) |
| `BookingCancelled` | 1 | booking | notification, analytics, loyalty, pricing, booking (realtime) | `DELETE /api/bookings/{id}` on a non-cancelled booking | [booking-cancelled.v1](booking-cancelled.v1.schema.json) |
| `GuestErased` | 1 | booking | notification, loyalty, pricing | `DELETE /api/guests/{id}` (GDPR, F-62) | [guest-erased.v1](guest-erased.v1.schema.json) |
| `RoomInventoryChanged` | 1 | booking | analytics, pricing | Room added, re-typed, status changed (seed, staff, M7 second hotel) | [room-inventory-changed.v1](room-inventory-changed.v1.schema.json) |
| `LoyaltyTierChanged` | 1 | loyalty | pricing, notification | Member tier promoted or demoted | [loyalty-tier-changed.v1](loyalty-tier-changed.v1.schema.json) |

Shared envelope: [envelope.v1.schema.json](envelope.v1.schema.json).

**Why the two extra events.** `RoomInventoryChanged`: analytics (occupancy %)
and pricing (occupancy rules) need the number of rooms per hotel and type; this
is event-carried state transfer so neither queries Booking's tables.
`LoyaltyTierChanged`: pricing applies tier discounts and notification sends
upgrade e-mails; both need the tier without calling Loyalty synchronously.
Deliberately **not** published: guest profile or preference changes (no
consumer - YAGNI) and fine-grained point movements (internal to Loyalty).

**Naming note.** F-52 mentions `BookingConfirmed`. A booking is `Confirmed` at
creation (no pending/payment step in scope), so the fact is `BookingCreated`
(Architecture Lead ruling at consolidation; product follow-up listed in
[`../README.md`](../README.md#follow-ups-for-the-product-owner)).
**Not published (yet):** `PriceRulesChanged` - pricing rules are static
configuration until an admin UI exists; cached prices are bounded by the 60 s
cache TTL ([ADR 0013](../adr/0013-availability-caching-redis.md)). Adding it later is a compatible new event type.
`BookingDatesChanged` also covers a room change in the same `PUT` (both are
"the stay changed"); the previous values are included.

## 2. Envelope

Every message body on the wire is exactly this JSON, serialised by our own
messaging layer with `System.Text.Json` (no library-specific wrapper), so the
body is broker- and library-neutral ([ADR 0006](../adr/0006-async-messaging-with-outbox.md)):

```json
{
  "eventId": "01938f6e-7c4a-7d2e-9b1f-3a2c5e8d9f10",
  "eventType": "BookingCreated",
  "version": 1,
  "occurredAt": "2027-01-02T09:15:22.481Z",
  "correlationId": "4f1c2a9e8b7d4c3a",
  "causationId": null,
  "producer": "booking",
  "streamId": "booking-0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d",
  "streamVersion": 1,
  "data": { "...": "event specific" }
}
```

| Field | Type | Meaning |
|-------|------|---------|
| `eventId` | UUID (v7, time ordered) | Unique per event. **The idempotency key** for consumers. Also the AMQP `message-id`. |
| `eventType` | string, PascalCase | Logical name, e.g. `BookingCreated` |
| `version` | integer >= 1 | **Major** schema version of `data`. |
| `occurredAt` | RFC 3339 UTC | When the fact happened (commit time in the producer) |
| `correlationId` | string | The `X-Correlation-ID` of the originating HTTP request (B-05); propagated unchanged through every hop |
| `causationId` | string or null | `eventId` of the message that caused this one (e.g. `LoyaltyTierChanged` caused by a `BookingCreated`); `null` when caused by an HTTP request |
| `producer` | string | Logical service name: `booking`, `loyalty` |
| `streamId` | string | Aggregate the event belongs to: `booking-{uuid}`, `guest-{uuid}`, `room-{int}`, `member-{guestUuid}` |
| `streamVersion` | integer >= 1 | Position in that stream. Consumers use it to discard stale/out-of-order events |
| `data` | object | Event-specific payload (see each schema) |

**Data rules.** IDs match the API: `bookingId` and `guestId` are UUIDv7 strings,
`roomId` and `hotelId` are integers ([ADR 0017](../adr/0017-public-identifiers-uuidv7.md)). Dates are ISO `YYYY-MM-DD`
(stay dates are hotel-local calendar dates); instants are UTC. Money is a JSON
number with at most 2 decimals plus an ISO 4217 `currency`. **No PII**: only
`guestId`; names, e-mail and phone stay in Booking (consumers that need contact
details call `GET /internal/guests/{id}/contact` with a service token -
[ADR 0014](../adr/0014-identity-and-access.md) section 6). This holds for the
notification path too: there is **no** PII-carrying exception
([ADR 0015](../adr/0015-gdpr-erasure-with-event-sourcing.md) rule 2). `hotelId` is present from v1
(defaults to `1`) so multi-property (M7) needs no new version.

## 3. Versioning and compatibility

| Change | Compatible? | Rule |
|--------|-------------|------|
| Add an optional field to `data` or envelope | Yes | Same `version`. Consumers are **tolerant readers**: ignore unknown fields (schemas do not set `additionalProperties: false`). |
| Add a new enum value (e.g. booking status) | Conditionally | Consumers must handle unknown values with a safe default. Documented in the schema `description`. |
| Remove / rename a field, change a type or meaning, make optional required | **No - breaking** | New major: `version: 2`, new routing key `...v2` (and new consumer queues `...v2`). Producer publishes **v1 and v2 side by side** until every consumer has migrated (tracked in the ADR), then v1 is retired. Requires an ADR. |
| New event type | Yes | New routing key on the producer's exchange; nobody is affected until they bind a queue |

Producers validate outgoing samples against the schema in CI (contract tests);
consumers keep a sample-based test for each version they consume. A new event
type, consumer or major version is also a change to
[`asyncapi.yaml`](../../api/asyncapi.yaml) (new channels and operations; `...v2`
channels sit next to `...v1`).

**CloudEvents.** The envelope is not CloudEvents, but maps onto it without new
data (`eventId` -> `id`, `producer` -> `source`, `eventType`/`version` -> `type`,
`occurredAt` -> `time`, `streamId` -> `subject`, the rest as extension
attributes); see [ADR 0019](../adr/0019-asyncapi-event-contracts.md). Switching
the wire format would be envelope v2 with its own ADR.

## 4. Delivery semantics and idempotency

- **Producer side:** transactional outbox (in-house `OutboxMessage` table
  written through the same EF Core transaction, relayed by `OutboxPublisher`
  with publisher confirms - [ADR 0006](../adr/0006-async-messaging-with-outbox.md);
  no MassTransit). The event row is committed with the business change, then
  relayed. Guarantees *at least once*, never "event without commit".
- **Consumer side:** every consumer is idempotent:
  1. **Inbox**: `ProcessedMessage` row keyed by `eventId` + consumer, inserted
     in the consumer's own database transaction together with the effect;
     the message is acked only after commit (exactly-once *effect* per consumer).
  2. **Natural keys**: e.g. `PointsLedger.SourceEventId` and
     `Notifications.SourceEventId` are unique - a duplicate insert is a no-op.
  3. **Stale-event guard**: read models store the last `streamVersion` applied
     per stream and ignore anything older or equal.
- **Ordering:** not guaranteed across redeliveries; the `streamVersion` guard
  makes consumers order-insensitive for the same stream.
- **Retries:** in-process retry (3 attempts, exponential with jitter), then
  delayed redelivery through per-consumer **TTL delay queues** (10 s, 1 min,
  5 min; no broker plugin needed), then the consumer's dead-letter queue.
  Unrecognised message types and schema failures go straight to the
  dead-letter queue with an `x-failure-reason` header (the consumer publishes
  to its DLX, then acks).
- **Replay / rebuild:** downstream read models can be rebuilt from Booking's
  catch-up feed `GET /internal/events?afterPosition=&limit=` (same envelope),
  which serves the event store (ADR 0007).

## 5. Routing (RabbitMQ)

Topology is declared idempotently at startup by each service for its own
exchanges and queues ([ADR 0006](../adr/0006-async-messaging-with-outbox.md)).
Machine-readable form: [`asyncapi.yaml`](../../api/asyncapi.yaml) - producer
channels (routing key on the topic exchange), consumer channels (quorum queues
with `x-bound-to` and `x-queue-arguments` extensions), `send` / `receive`
operations per service.

| Element | Convention | Example |
|---------|------------|---------|
| Virtual host | one per environment | `/hotel` |
| Exchange (**topic**, durable), one per producer | `{producer}.events` | `booking.events`, `loyalty.events` |
| Routing key, one per event type and major version | `{event-kebab}.v{major}` | `booking-created.v1` |
| Queue (quorum, durable), one per consumer service and event type | `{consumer}.{event-kebab}.v{major}` | `notification.booking-created.v1` |
| Retry (TTL delay) | fanout exchange + queue per tier, dead-lettered back via `{consumer}.requeue` | `notification.delay.10s`, `.1m`, `.5m` |
| Dead-letter | `{consumer}.dlx` (fanout) -> `{consumer}.dead-letter` (7-day TTL) | `notification.dead-letter` |
| Message properties / headers | `message-id` = `eventId`, `type` = `eventType`, `content-type` = `application/json`, `correlation-id` = `correlationId`; headers `X-Correlation-ID`, `traceparent`, `tracestate`, `x-event-version`, `x-retry-count`, `x-failure-reason` (DLQ only) | - |

Bindings (M5-M7):

| Exchange | Routing key | Bound queues |
|----------|-------------|--------------|
| `booking.events` | `booking-created.v1` | `notification.booking-created.v1`, `analytics.booking-created.v1`, `loyalty.booking-created.v1`, `pricing.booking-created.v1`, `booking.realtime-push` |
| `booking.events` | `booking-dates-changed.v1` | same consumers (`...booking-dates-changed.v1`), `booking.realtime-push` |
| `booking.events` | `booking-cancelled.v1` | same consumers (`...booking-cancelled.v1`), `booking.realtime-push` |
| `booking.events` | `guest-erased.v1` | `notification.guest-erased.v1`, `loyalty.guest-erased.v1`, `pricing.guest-erased.v1` |
| `booking.events` | `room-inventory-changed.v1` | `analytics.room-inventory-changed.v1`, `pricing.room-inventory-changed.v1` |
| `loyalty.events` | `loyalty-tier-changed.v1` | `pricing.loyalty-tier-changed.v1`, `notification.loyalty-tier-changed.v1` |

`booking.realtime-push` is a single competing-consumer queue; the Booking
instance that receives the event pushes it to SignalR (M6, F-66). As built,
booking-api runs one replica, so there is no backplane yet; more replicas need
the SignalR Redis backplane first (threat model RR-24). Without a broker (the
core stack) booking-api pushes in process once the change is committed.

## 6. Domain events vs integration events

The Booking event store (F-54) holds **domain events** with the same names.
They are internal and may evolve with the domain (upcasters handle old shapes
on replay). **Integration events** in this folder are a stable, public
projection of them, mapped explicitly in the outbox writer. Keeping the two
separate lets the domain model change without breaking other services.

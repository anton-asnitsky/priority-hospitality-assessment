# ADR 0006 - Asynchronous messaging with a transactional outbox

- **Status:** Proposed (awaiting gate G2)
- **Date:** 2026-12-06
- **Deciders:** `arch-architecture-lead` (approver), `arch-software-architect` (author), `arch-cloud-architect`, `dev-tech-leader`, `dba-tech-leader`
- **Traces:** B-07, B-09, B-13, B-15, B-17, B-23; F-52, F-54, F-62, F-66, F-68, F-71

## Context and problem statement

From M5 other services must react to booking facts: Notification e-mails the
guest (F-52), Analytics builds trends (F-68), Loyalty credits points (F-71),
Pricing tracks occupancy (F-53), SignalR pushes status (F-66), GDPR erasure
fans out (F-62). The booking request must not wait for, or fail because of,
any of them. A naive "save, then publish" loses events when the process dies
between the two steps, or publishes events for rolled-back transactions.

## Decision drivers

- Never an event without a committed booking, never a committed booking without its event
- Booking latency and availability independent of consumers
- Broker named by the brief (RabbitMQ / Azure Service Bus); runs locally in compose
- Minimal hand-written plumbing; mature retry / error-queue handling
- Consumers safe under redelivery and out-of-order arrival

## Considered options

**Transport and library**

| Option | Pros | Cons |
|--------|------|------|
| **RabbitMQ + MassTransit** | Free container; mature .NET library with EF Core transactional outbox *and* inbox, retries, error queues, OpenTelemetry; switching to Azure Service Bus is configuration | v9+ is commercially licensed; v8 is open source (Apache 2.0) but its announced security-patch window runs only through 2026 - see licensing note below and Q6 in `services.md`; one more container |
| RabbitMQ + Wolverine (MIT) | Open source, actively maintained; EF Core outbox/inbox and RabbitMQ transport built in | Not the library named in the technical environment; smaller ecosystem; team less familiar |
| RabbitMQ + raw `RabbitMQ.Client` | No library licence questions | Hand-written outbox relay, retries, topology, dead-lettering - lots of code to review |
| Azure Service Bus | Managed | Paid cloud resource (forbidden without a human decision); emulator heavier locally |
| Kafka | Log replay built in | Heavy for the scale; partitions/consumer groups overkill; more ops |
| PostgreSQL `LISTEN/NOTIFY` or polling table | No new infrastructure | Not a message queue (B-23 intent); no fan-out isolation per consumer |

**Publishing reliability**

| Option | Pros | Cons |
|--------|------|------|
| **Transactional outbox** (rows written in the business transaction, relayed later) | Atomic with the business change; broker outage does not fail bookings | Extra tables; a relay process; at-least-once only |
| Publish after commit | Simple | Lost events on crash; inconsistent |
| Distributed transaction (2PC) | Exactly once in theory | Not supported by RabbitMQ; fragile |
| CDC (Debezium on WAL) | No outbox code | Heavy infrastructure for a local demo |

## Decision outcome

**Chosen: RabbitMQ + MassTransit (v8, Apache 2.0), MassTransit EF Core
transactional (bus) outbox in each producer, inbox + idempotent handlers in
each consumer. Delivery is at least once; effects are exactly once per consumer.**

- **Producer (Booking, Loyalty):** `IPublishEndpoint.Publish` inside the
  command's unit of work writes `OutboxMessage` rows via the same `DbContext`
  transaction as the booking, the event-store append and the audit row. The
  MassTransit delivery service relays committed rows to RabbitMQ and marks them
  delivered. Before M5 nothing is published and no MassTransit dependency is
  registered - the mandatory scope runs without a broker.
- **Wire format:** raw JSON body = our envelope (`docs/architecture/events/`),
  `message-id` = `eventId`; versioned exchange per event type
  (`booking.booking-created.v1`), queue per consumer and event
  (`notification.booking-created.v1`), quorum queues.
- **Consumer:** MassTransit inbox (`InboxState`) in the consumer's own DB plus
  natural unique keys (`SourceEventId`) plus a `streamVersion` guard for
  stale events. Retry: immediate x3 with jitter, then delayed redelivery, then
  `_error` queue with an alert (cloud architect: delayed-exchange plugin or
  scheduler, dashboards).
- **Observability:** `correlationId` and W3C trace context flow from the HTTP
  request through outbox, broker and consumer (B-05, B-25).
- **Contracts:** JSON Schemas are the source of truth; compatibility rules and
  routing in [`events/README.md`](../events/README.md). Breaking change = new
  major exchange published side by side + ADR.

```mermaid
flowchart LR
  subgraph Booking["Booking service - one DB transaction"]
    UC["Command handler"] --> T[("Bookings + BookingEvents<br/>+ AuditLog + OutboxMessage")]
  end
  T --> R["Outbox delivery service"]
  R --> X{{"exchange booking.booking-created.v1"}}
  X --> Q1["notification.booking-created.v1"] --> N["Notification<br/>inbox + handler"]
  X --> Q2["analytics.booking-created.v1"] --> A["Analytics<br/>inbox + upsert"]
  X --> Q3["loyalty.booking-created.v1"] --> L["Loyalty<br/>inbox + ledger"]
  X --> Q4["pricing.booking-created.v1"] --> P["Pricing<br/>occupancy"]
  X --> Q5["booking.realtime-push"] --> S["SignalR hub"]
```

### Consequences

- Good: bookings keep working when RabbitMQ or any consumer is down; messages
  wait in the outbox or queues and drain on recovery.
- Good: adding a consumer is adding a queue - the producer is untouched.
- Bad: eventual consistency for e-mail, analytics, loyalty and pricing
  occupancy (sub-second normally); documented boundaries in `services.md` 8.4.
- Bad: outbox and inbox tables in every participating database; cleanup jobs
  (MassTransit built-in) must be configured.
- **No PII on the wire:** messages carry ids only; consumers needing contact data
  call Booking's `/internal/guests/{id}/contact` with a service token
  ([ADR 0015](0015-gdpr-erasure-with-event-sourcing.md) rule 2, [ADR 0014](0014-identity-and-access.md) section 6).
  Each service has its own broker user with least-privilege permissions.
- **Risk - licensing (Decision for Anton at G2, D-01; was Q6):** MassTransit v9 is
  commercial and the maintainers announced v8 security patches only through
  2026, i.e. v8 leaves support around the time M5 starts. For a local,
  non-production assessment, pinning the last v8 release is acceptable and is
  this ADR's proposal; for anything long-lived the choice is a v9 licence or
  an MIT alternative (Wolverine). Mitigation either way: the envelope is
  library-neutral (raw JSON) and MassTransit is used only in Infrastructure,
  so a swap does not touch Domain, Application or the contracts. v8 on
  .NET 10 must be verified in the M5 spike (it targets earlier TFMs).

## Links

- [`../events/README.md`](../events/README.md), [`../services.md`](../services.md) sections 7.1, 8.3, 8.4
- [ADR 0004](0004-service-decomposition-and-evolution.md), [ADR 0007](0007-event-sourced-audit-and-cqrs.md), [ADR 0011](0011-deployment-topology-and-cloud-target.md) (broker topology), [ADR 0012](0012-observability-opentelemetry.md) (trace propagation)

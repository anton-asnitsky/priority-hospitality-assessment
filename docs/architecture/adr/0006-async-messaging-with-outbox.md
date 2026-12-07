# ADR 0006 - Asynchronous messaging with a transactional outbox

- **Status:** Accepted (G2, 2026-12-06) - library per D-01; `Idempotency-Key` with the outbox in M5 (D-08); consumer logging via Serilog `LogContext` (D-18)
- **Date:** 2026-12-06 (revised the same day after the human decision below)
- **Deciders:** Anton (human, decision driver below), `arch-architecture-lead` (approver), `arch-software-architect` (author), `arch-cloud-architect`, `dev-tech-leader`, `dba-tech-leader`
- **Traces:** B-07, B-09, B-13, B-15, B-17, B-23; F-52, F-54, F-62, F-66, F-68, F-71
- **Decision driver:** human decision 2026-12-06 - **no MassTransit** ("I prefer not to use the MassTransit library"). This closes D-01 in the [architecture overview](../README.md#decisions-requiring-anton-at-g2).

## Context and problem statement

From M5 other services must react to booking facts: Notification e-mails the
guest (F-52), Analytics builds trends (F-68), Loyalty credits points (F-71),
Pricing tracks occupancy (F-53), SignalR pushes status (F-66), GDPR erasure
fans out (F-62). The booking request must not wait for, or fail because of,
any of them. A naive "save, then publish" loses events when the process dies
between the two steps, or publishes events for rolled-back transactions.

The first draft of this ADR proposed MassTransit v8. MassTransit v9 and later
are commercially licensed, and the maintainers announced v8 security patches
only through 2026, so v8 would leave support about when M5 starts. On
2026-12-06 Anton ruled MassTransit out. This revision re-evaluates the
library choice; the transport (RabbitMQ), the outbox pattern, the envelope and
the event contracts are unchanged.

## Decision drivers

- **Human decision: no MassTransit** (2026-12-06)
- Never an event without a committed booking, never a committed booking without its event
- Booking latency and availability independent of consumers and of the broker
- Broker named by the brief (RabbitMQ / Azure Service Bus); runs locally in compose; Azure Service Bus reachable later by adapter, not rewrite
- No licence risk: open-source licence with no commercial tier on the code we depend on
- Consumers safe under redelivery and out-of-order arrival
- Small, reviewable surface; contracts stay library-neutral (raw JSON envelope)

## Considered options

**Library (transport fixed: RabbitMQ 4)**

| Option | Licence | Pros | Cons |
|--------|---------|------|------|
| **1. Official `RabbitMQ.Client` 7.x + small in-house messaging layer** | Apache-2.0 / MPL-2.0 dual (latest stable 7.3.0, Nov 2026; targets `netstandard2.0` and `net8.0`, runs on .NET 10) | Official, maintained by the RabbitMQ team; fully async API since v7; publisher confirms with built-in tracking; ships `System.Diagnostics` activities for OpenTelemetry; no framework conventions to learn or license; every behaviour (outbox, retry, DLQ) is visible in our code and tests | We write and own outbox relay, inbox, retry and topology code (~600-900 lines plus tests); no saga/scheduler features (none needed - [`services.md`](../services.md) 8.4) |
| 2. Wolverine (JasperFx, `WolverineFx` 5.x) | MIT | EF Core transactional outbox/inbox, RabbitMQ transport, retries and DLQ built in; actively maintained | A full mediator + messaging framework with its own handler discovery and code generation; overlaps our hand-written handlers (ADR 0003); team less familiar; commercial add-ons exist around it (monitoring), so the same "framework governance" question can come back |
| 3. Brighter (`Paramore.Brighter` 10.x) | MIT | Command processor + outbox/inbox (PostgreSQL), RabbitMQ gateway, long track record | Also a command-dispatch framework (duplicates ADR 0003 handlers); v10 is a recent major with migration churn; smaller .NET community than option 1's base library |
| 4. MassTransit (v8 pinned or v9 licensed) | v8 Apache-2.0, v9+ commercial | Most mature .NET option | **Rejected by Anton (2026-12-06).** Also: v8 security support ends around M5; v9 needs a paid licence |

Other transports (unchanged from the first draft): Azure Service Bus is managed
but a paid cloud resource (not without a human decision); Kafka is heavy for
this scale; PostgreSQL `LISTEN/NOTIFY` is not a message queue (B-23 intent).

**Publishing reliability**

| Option | Pros | Cons |
|--------|------|------|
| **Transactional outbox** (rows written in the business transaction, relayed later) | Atomic with the business change; broker outage does not fail bookings | Extra tables; a relay process; at-least-once only |
| Publish after commit | Simple | Lost events on crash; inconsistent |
| Distributed transaction (2PC) | Exactly once in theory | Not supported by RabbitMQ; fragile |
| CDC (Debezium on WAL) | No outbox code | Heavy infrastructure for a local demo |

**Why option 1 and not Wolverine.** The only strong argument for a framework is
that outbox, inbox and retries come pre-built. Here they are small: one outbox
table relayed by one background service, one inbox table, and broker-side retry
queues. Wolverine and Brighter would also bring a second handler model next to
the explicit `ICommandHandler`/`IQueryHandler` design of ADR 0003, and a
framework dependency of the kind Anton just removed. We found no requirement
(sagas, scheduling, request/response over the bus) that only a framework covers.
**Wolverine (MIT) stays the documented fallback** if the M5 spike shows the
in-house layer growing past its budget; the contracts and the `IMessagePublisher`
/ `IIntegrationEventHandler<T>` ports would not change.

## Decision outcome

**Chosen: option 1 - RabbitMQ 4 with the official `RabbitMQ.Client` 7.x and a
small in-house messaging layer (`BuildingBlocks.Messaging`, ADR 0004): a
transactional outbox in each producer, an inbox (processed-messages table) and
idempotent handlers in each consumer. Delivery is at least once; effects are
exactly once per consumer.**

### Abstractions (transport can be swapped)

| Type | Layer | Purpose |
|------|-------|---------|
| `IMessagePublisher` | Application port | `EnqueueAsync(integrationEvent, ct)` - adds an outbox row to the **current unit of work**; never talks to the broker. Booking's SaveChanges interceptor uses the same path for domain-event -> integration-event mapping (ADR 0007). |
| `IIntegrationEventHandler<TEvent>` | Application port | `HandleAsync(TEvent, MessageContext, ct)`; one per consumer use case; same style as ADR 0003 handlers. `MessageContext` carries `eventId`, `correlationId`, `causationId`, `streamVersion`. |
| `IMessageTransport` | Infrastructure (internal to `BuildingBlocks.Messaging`) | `PublishAsync(envelope, routingKey, headers, ct)` with confirm, and consumer subscription. Adapters: `RabbitMqTransport` (M5); `AzureServiceBusTransport` (`Azure.Messaging.ServiceBus`) only if a cloud decision needs it. Selected by `Messaging__Transport` (`RabbitMq` default, `None` = outbox fills but nothing is relayed). |

Domain and Application never reference `RabbitMQ.Client`; an architecture test
enforces it (ADR 0003). Before M5 nothing is published and no messaging
service is registered - the mandatory scope runs without a broker.

### Producer: outbox and publisher

- **`OutboxMessage` table** in the producer's database (Booking, Loyalty):
  `Id` (bigint identity), `EventId` (uuid, unique), `EventType`, `RoutingKey`,
  `Payload` (jsonb, the envelope), `Headers` (jsonb: `traceparent`, `tracestate`,
  `X-Correlation-ID`), `OccurredAt`, `AttemptCount`, `NextAttemptAt`,
  `PublishedAt`, `LastError`. Written through the **same `DbContext`
  transaction** as the booking row, the event-store append, the audit row and
  the idempotency record. The trace context is captured **at enqueue time**, so
  the async hop continues the original request trace.
- **`OutboxPublisher`** (`BackgroundService`): wakes on an in-process signal
  after commit and every 1 s otherwise; claims a batch with
  `SELECT ... WHERE "PublishedAt" IS NULL AND "NextAttemptAt" <= now() ORDER BY "Id" LIMIT 100 FOR UPDATE SKIP LOCKED`,
  wrapped in the DBA-owned `outbox_claim` routine (`SECURITY INVOKER`,
  [ADR 0018](0018-database-access-via-routines.md), D-17) (safe with several booking-api replicas); publishes each row with
  **publisher confirms** (`CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true)`)
  and the `mandatory` flag; on ack sets `PublishedAt`; on nack, return or
  connection error increments `AttemptCount` and sets `NextAttemptAt` with
  exponential backoff + full jitter (1 s base, capped at 30 s, retried forever -
  matches [deployment 5.1](../deployment.md#51-timeout-budget-outer--inner)).
- **Cleanup:** published rows older than 7 days are deleted by the same service
  in small batches. Metrics: `outbox_pending`, `outbox_oldest_age_seconds`,
  `outbox_publish_failures_total` (alert: age > 60 s).
- **Connections:** one long-lived connection per process, one channel for
  publishing, automatic recovery on; broker loss only pauses the relay.

### Wire format and topology (declared at startup, idempotently)

- **Body** = our envelope ([`envelope.v1.schema.json`](../events/envelope.v1.schema.json)),
  `content-type: application/json`, persistent delivery mode.
- **AMQP properties / headers:** `message-id` = `eventId`, `type` = `eventType`,
  `correlation-id` = `correlationId`, headers `X-Correlation-ID`, `traceparent`,
  `tracestate`, `x-event-version`.
- **Exchanges:** one durable **topic** exchange per producer: `booking.events`,
  `loyalty.events`. Routing key `{event-kebab}.v{major}`, e.g. `booking-created.v1`.
- **Queues:** one durable **quorum** queue per consumer and event type,
  `{consumer}.{event-kebab}.v{major}` (e.g. `notification.booking-created.v1`),
  bound with that routing key. Adding a consumer = adding a queue + binding.
- **Retry via TTL delay queues (per consumer service):** fanout exchanges
  `{consumer}.delay.10s|1m|5m`, each bound to a queue of the same name with
  `x-message-ttl` and `x-dead-letter-exchange = {consumer}.requeue`; the
  `{consumer}.requeue` direct exchange binds every work queue by its own name.
  A failed message is republished to the next delay exchange with
  `routingKey = original queue` and `x-retry-count` incremented, then acked;
  when the TTL expires it is dead-lettered back to its original queue.
- **DLX / DLQ:** every work queue has `x-dead-letter-exchange = {consumer}.dlx`
  (fanout) -> `{consumer}.dead-letter` (quorum, 7-day TTL, threat T-40). After
  the last delay tier, on a schema/deserialisation error, or for an unknown
  `eventType`, the consumer publishes the message to `{consumer}.dlx` with an
  `x-failure-reason` header (a fixed reason code plus the exception type name,
  e.g. `schema_invalid: JsonException` - never the exception message, PII or a
  stack trace; threat model T-40) and then acks it (a plain reject cannot add headers;
  the broker only adds `x-death`); quorum `x-delivery-limit` (5) catches poison
  messages that crash the process, which reach the DLQ with `x-death` only.
  Replay from the DLQ is a documented operator action (shovel or small CLI).
- Topology is declared by each service for **its own** exchanges/queues at
  startup; broker users are least-privilege per service (configure/write/read
  regex per prefix, [threat model](../../security/threat-model.md) T-38):
  producers write only to their own `{producer}.events` exchange; consumers
  get configure/write/read on their own `{consumer}.*` queues and
  delay/requeue/DLX exchanges and read (bind only) on the producer exchanges
  they consume from.

### Consumer: inbox and handlers

- `RabbitMqConsumerHost` (`BackgroundService`): prefetch 16, async consumer,
  **manual ack after commit**. Per delivery: validate envelope against the schema
  version, restore `Activity` from `traceparent` and push `correlation.id` into the
  Serilog `LogContext` for the handler's duration ([ADR 0012](0012-observability-opentelemetry.md), D-18), open a DB transaction, `INSERT INTO "ProcessedMessage" ("EventId","Consumer","ProcessedAt")`
  (primary key `(EventId, Consumer)`) - a duplicate means "already done": commit
  nothing, ack. Otherwise run the `IIntegrationEventHandler<T>`, commit
  inbox row and effects together, ack.
- Plus **natural unique keys** (`SourceEventId` on `PointsLedger`,
  `Notifications`) and the **`streamVersion` guard** for stale events.
- **Retry policy:** in-process 3 attempts with exponential backoff + jitter
  (inside the delivery), then delay tiers 10 s, 1 min, 5 min, then DLQ (alert
  `DLQ > 0`). SMTP and contact-lookup failures follow this path.
- Inbox rows older than 30 days are purged (longer than any redelivery window).
- Implementation (F-52 part 3): `ConsumerTopology` declares the objects above per consumer; `RabbitMqConsumerHost`
  consumes with prefetch 16 and one dispatch at a time per channel, resolves `IMessageHandler` per delivery in its own
  DI scope, and republishes failures with publisher confirms before acking (a failed republish nacks with requeue, so
  nothing is lost). `PermanentMessageException` skips the retries. The inbox (`ProcessedMessages`) and the effects live
  in the consumer's own database (`notification`), not in `BuildingBlocks.Messaging`.

```mermaid
flowchart LR
  subgraph Booking["Booking service - one DB transaction"]
    UC["Command handler"] --> T[("Bookings + BookingEvents<br/>+ AuditLog + OutboxMessage")]
  end
  T --> R["OutboxPublisher<br/>confirms, backoff"]
  R --> X{{"topic exchange booking.events"}}
  X -->|"booking-created.v1"| Q1["notification.booking-created.v1"] --> N["Notification<br/>inbox + handler"]
  X -->|"booking-created.v1"| Q2["analytics.booking-created.v1"] --> A["Analytics<br/>inbox + upsert"]
  X -->|"booking-created.v1"| Q3["loyalty.booking-created.v1"] --> L["Loyalty<br/>inbox + ledger"]
  X -->|"booking-created.v1"| Q4["pricing.booking-created.v1"] --> P["Pricing<br/>occupancy"]
  X -->|"created, dates-changed, cancelled v1"| Q5["booking.realtime-push"] --> S["SignalR hub"]
  Q1 -.->|"failure"| D["notification.delay.10s / 1m / 5m<br/>TTL then back to queue"]
  D -.-> Q1
  Q1 -.->|"exhausted or poison"| DLQ["notification.dead-letter"]
```

- **Observability:** `correlationId` and W3C trace context flow HTTP -> outbox
  row -> AMQP headers -> consumer (B-05, B-25). `RabbitMQ.Client` 7 emits
  `RabbitMQ.Client.*` activities; our layer adds `outbox.publish` and
  `message.handle` spans and the metrics above ([ADR 0012](0012-observability-opentelemetry.md)).
- **Contracts:** JSON Schemas are the source of truth for payloads; compatibility
  rules and routing in [`events/README.md`](../events/README.md). The topology,
  senders, receivers, headers and AMQP bindings above are described
  machine-readably in [`asyncapi.yaml`](../../api/asyncapi.yaml) (AsyncAPI 3.0,
  payloads by `$ref` to the schemas - [ADR 0019](0019-asyncapi-event-contracts.md)).
  Breaking change = new major routing key (`...v2`) published side by side + ADR.

### Consequences

- Good: bookings keep working when RabbitMQ or any consumer is down; messages
  wait in the outbox or queues and drain on recovery.
- Good: adding a consumer is adding a queue - the producer is untouched.
- Good: no licence or support-window risk; the whole delivery path is our code
  and is covered by Testcontainers tests (PostgreSQL + RabbitMQ): crash between
  commit and publish, broker down then up, duplicate delivery, poison message,
  retry tiers, DLQ.
- Bad: **more M5 work than a framework.** `BuildingBlocks.Messaging` (outbox
  entity + interceptor hook, publisher, consumer host, inbox, topology,
  transport adapter, metrics) is estimated at ~600-900 lines plus tests:
  about **+1 to +1.5 focused hours on F-52** against the M5 plan (240 min).
  The product owner should re-plan M5 accordingly (follow-up in the
  [architecture overview](../README.md#follow-ups-for-the-product-owner)).
  It is shared by booking-api, notification-worker, analytics-api,
  loyalty-api and pricing-api, so it is written once.
- Bad: we own correctness of subtle parts (confirm handling, reconnect,
  `SKIP LOCKED` claiming, retry headers); mitigated by the failure-mode tests
  above, a code review by `dev-tech-leader` + `dba-tech-leader`, and the
  Wolverine fallback.
- Bad: eventual consistency for e-mail, analytics, loyalty and pricing
  occupancy (sub-second normally); boundaries in `services.md` 8.4.
- Bad: outbox and inbox tables in every participating database plus cleanup
  jobs (part of the layer above).
- Neutral: per-stream ordering is not guaranteed under retries or several
  relays; consumers are order-insensitive through the `streamVersion` guard.
- **No PII on the wire:** messages carry ids only; consumers needing contact data
  call Booking's `/internal/guests/{id}/contact` with a service token
  ([ADR 0015](0015-gdpr-erasure-with-event-sourcing.md) rule 2, [ADR 0014](0014-identity-and-access.md) section 6).
  Each service has its own broker user with least-privilege permissions.
- **Azure Service Bus path:** a second `IMessageTransport` adapter (topics +
  subscriptions map 1:1 to exchange + queues; native dead-lettering and
  scheduled enqueue replace the delay queues). Outbox, inbox, handlers and
  contracts are unchanged.

## Implementation notes (F-52, booking producer side)

Built in the first F-52 pull request; `Idempotency-Key` (D-08) in the second ([services.md 8.2](../services.md));
the notification worker (inbox, retry tiers, DLQ) follows.

- **Projects:** `src/Booking.Contracts` (envelope and v1 event records, no dependencies) and
  `src/BuildingBlocks.Messaging` (`RabbitMqConnection`, `RabbitMqPublisher` with confirms and `mandatory`).
  Domain and Application reference neither (`LayeringTests`).
- **No `IMessagePublisher` port yet:** Booking has no application-level integration events, so `OutboxWriter` maps the
  domain events in the same SaveChanges interceptor that writes the AuditLog rows (ADR 0007). The port is added when a
  use case needs to enqueue something that is not a domain event.
- **`streamVersion`** is the booking's event count: committed AuditLog rows of the booking plus the event's position in
  the save (every domain event has exactly one AuditLog row). Create = 1.
- **`outbox_claim(p_batch, p_lease_seconds)`** leases rows instead of holding `FOR UPDATE` locks while publishing:
  one statement (a `MATERIALIZED` CTE with `FOR UPDATE SKIP LOCKED`, then `UPDATE ... RETURNING`) moves `NextAttemptAt`
  forward by the lease (60 s) and increments `AttemptCount` ([data-model.md](../data-model.md)). Order is
  `NextAttemptAt, Id`. `AttemptCount` is the lease token: every later update of the relay matches it, so a relay whose
  lease ran out cannot overwrite a row another relay re-claimed; the relay also stops a batch before its lease ends.
- **`OutboxRelay`** runs in booking-api, polls every 1 s (no in-process signal yet: the 1 s poll is within the
  notification latency target), batch 50, 10 s confirm timeout. Backoff 1 s doubling to 30 s with up to 20 % jitter
  (not full jitter, so a retry is never sooner than the base). A returned or nacked message affects only itself; a
  connection failure gives the rest of the batch the same backoff. Published rows are deleted after 7 days, 5,000 per
  statement. `NextAttemptAt` is written from the API clock and compared with the database `now()`: the two are assumed
  in sync (NTP); skew only shifts a retry.
- **On only when `RabbitMq:Host` is set** (P3): otherwise no outbox rows are written, so nothing accumulates without a
  relay. `deploy/full.env` sets `RABBITMQ_HOST` together with the notification worker, because with `mandatory` an
  event no queue takes stays pending and is retried every 30 s.
- **Readiness** reports `Degraded` while the last publish failed (`OutboxRelayHealthCheck`).
- **Broker topology** in compose: `deploy/rabbitmq/start.sh` renders the definitions (vhost `/hotel`, exchange
  `booking.events`, users `admin` and `booking`) from the environment on every start. The exchange is part of the
  definitions, so `booking` has **write only** (no configure, no read) and checks the exchange passively; it cannot
  delete it and drop consumers' bindings (T-38, security review).
- **Deferred to F-64 (observability):** the `outbox_pending` / `outbox_oldest_age_seconds` metrics and the
  `outbox.publish` span.

## Links

- [`../events/README.md`](../events/README.md), [`../../api/asyncapi.yaml`](../../api/asyncapi.yaml) ([ADR 0019](0019-asyncapi-event-contracts.md)), [`../services.md`](../services.md) sections 7.1, 8.2, 8.3, 8.4
- [ADR 0003](0003-clean-architecture-in-services.md) (handlers, layering test), [ADR 0004](0004-service-decomposition-and-evolution.md) (`BuildingBlocks`), [ADR 0007](0007-event-sourced-audit-and-cqrs.md), [ADR 0011](0011-deployment-topology-and-cloud-target.md) (broker topology), [ADR 0012](0012-observability-opentelemetry.md) (trace propagation)
- Sources (checked 2026-12-06): [RabbitMQ.Client on NuGet](https://www.nuget.org/packages/RabbitMQ.Client/) (7.3.0, Apache-2.0 / MPL-2.0), [RabbitMQ .NET client releases](https://www.github.com/rabbitmq/rabbitmq-dotnet-client/releases), [RabbitMQ .NET client guide](https://www.rabbitmq.com/client-libraries/dotnet), [Wolverine](https://github.com/JasperFx/wolverine) (MIT), [Brighter PostgreSQL outbox](https://packages.nuget.org/packages/Paramore.Brighter.Outbox.PostgreSql) (v10)

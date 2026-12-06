# ADR 0004 - Service decomposition and evolution

- **Status:** Accepted (G2, 2026-12-06) - D-10: `analytics-api` (M6) and `loyalty-api` (M7) approved as separate deployables
- **Date:** 2026-12-06
- **Deciders:** `arch-architecture-lead` (approver), `arch-software-architect` (author), `arch-cloud-architect`, `dev-tech-leader`; Anton at G2 (scope-relevant)
- **Traces:** R-01..R-14, R-32, B-02, B-06, B-07, B-08, B-09, B-10, B-15, B-23; F-13, F-50, F-52, F-53, F-68, F-70, F-71, F-72

## Context and problem statement

The brief asks to "demonstrate microservices architecture", but the mandatory
work is one Booking service in ~2 hours, and the vision warns that
"microservices overhead hurts clarity". All 25 bonuses are in scope (M4-M7),
several of which imply more services (Pricing, Notification, Analytics, Loyalty)
and an API gateway. Mandatory scope (M0-M3) must run with **only Booking +
PostgreSQL + SPA**. How do we decompose, and how does the system grow without rewrites?

## Decision drivers

- Mandatory scope shippable and reviewable on its own; every bonus additive
- Clear data ownership (no shared tables) to make later extraction cheap
- Each new service justified by a real boundary (different data, cadence, scaling or failure mode)
- One-command local run; bounded operational complexity (cloud architect)
- Contracts stable across milestones (no breaking changes to the mandatory API)

## Considered options

1. **Booking service first, extract/add services at bonus milestones behind ports and events** (evolutionary)
2. Full microservice topology from M0 (gateway, pricing, notification, broker from day one)
3. Modular monolith forever (all bonuses as modules in one deployable)

| Option | Pros | Cons |
|--------|------|------|
| 1 | Mandatory scope small and solid; each service arrives when its first consumer exists; ports and events defined early so additions don't edit core code | Requires discipline: seams (ports, domain events, `hotelId`) must exist from M1 |
| 2 | Shows "microservices" immediately | Burns the mandatory time budget on plumbing; distributed failure modes before the core works; violates "mandatory first" |
| 3 | Simplest operations | Fails B-06/B-07/B-23 intent (separate services, message queue); no evidence of distributed design |

## Decision outcome

**Chosen: option 1 - evolutionary decomposition.**

```mermaid
flowchart LR
  M1["M1-M3<br/>SPA + Booking + PostgreSQL"] --> M4["M4<br/>+ health, logging, RBAC,<br/>rate limit, Docker"]
  M4 --> M5["M5<br/>+ YARP gateway, Redis,<br/>RabbitMQ, Pricing,<br/>Notification, event store, CQRS"]
  M5 --> M6["M6<br/>+ Analytics service,<br/>SignalR, PWA, i18n, GDPR"]
  M6 --> M7["M7<br/>+ Loyalty service,<br/>preferences and<br/>multi-property modules"]
```

**Seams built in M1 so later steps are additions:**

| Seam (M1) | Enables (later) | Without touching |
|-----------|-----------------|------------------|
| `IPricingProvider` with `StaticPricingProvider` | `PricingServiceClient` + fallback (M5) | Create/Change use cases |
| Domain events raised by the `Booking` aggregate; audit written by an interceptor | Event store append + outbox in the same interceptor (M5) | Domain, handlers |
| Query handlers behind `IAvailabilityQuery` | Read-model projection + Redis decorator (M5) | Controllers, SPA |
| Relative API paths, gateway-agnostic SPA base URL | YARP gateway in front (M5) | API contract |
| `HotelId` reserved in events and DTO design, default `1` | Multi-property (M7) | Existing endpoints and tests |
| Per-service database and role from the first compose file | New services get their own DB | Booking schema |

**Extraction criteria** (a module becomes a service only if at least two hold):
a different owner or release cadence; independent scaling or failure isolation
needed; a different data store or consistency model; a second consumer of its
facts. Applying them: Pricing (failure isolation + own rules data + cadence) ->
service; Notification (I/O-bound, must not slow bookings, reacts to events) ->
service; Analytics (heavy reads, separate model) -> service; Loyalty (own
ledger, own events) -> service; **Guest preferences and multi-property ->
modules in Booking** (same aggregates, no second consumer).

**How a new service is added (playbook):** define events/contract first (ADR if
breaking) -> new DB + role -> service subscribes via its own queues -> gateway
route (if public) -> compose service + health check -> contract tests. Booking
code changes only when Booking itself must call or publish something new.

**Integration styles:** in-process inside a service; async events (RabbitMQ,
ADR 0006) when another service needs a fact; sync HTTP only where an answer is
needed now (Booking -> Pricing quote, Notification -> Booking contact lookup),
always with timeout, retry with jitter, circuit breaker and fallback (ADR 0008).
East-west calls go **directly** service to service on the internal network; the
gateway (ADR 0010) handles north-south traffic only (Architecture Lead ruling at
consolidation).

### Consequences

- Good: M0-M3 remains a crisp single-service submission; any later milestone
  can be the last one shipped (roadmap risk "full bonus scope vs. deadline").
- Good: no shared database; each service can be rebuilt from events.
- Bad: duplicated plumbing per service (health, logging, auth, messaging
  setup); mitigated by a small `BuildingBlocks` library limited to
  infrastructure helpers (no shared domain code). It includes
  `BuildingBlocks.Messaging` - the in-house outbox, inbox and RabbitMQ
  adapter that replaces MassTransit after Anton's decision of 2026-12-06
  ([ADR 0006](0006-async-messaging-with-outbox.md)); written once in M5 and
  reused by every producer and consumer.
- Bad: more containers locally from M5 (gateway, Redis, RabbitMQ, Mailpit, 4
  more services); the cloud architect keeps compose profiles so reviewers can
  run `core` only.
- Decided by Anton at G2, 2026-12-06 (D-10): the two additional deployables
  `analytics-api` (M6) and `loyalty-api` (M7) are approved; each is a compose
  profile and the core stack stays at three containers plus `migrate`.
- Risk: seams added in M1 could look like speculative generality; each one is
  limited to an interface + one implementation and is justified in this ADR.

## Links

- [`../services.md`](../services.md) - service catalogue, data ownership, flows
- [ADR 0003](0003-clean-architecture-in-services.md), [ADR 0006](0006-async-messaging-with-outbox.md), [ADR 0008](0008-pricing-integration.md)
- Gateway and deployment topology: [ADR 0010](0010-api-gateway-yarp.md), [ADR 0011](0011-deployment-topology-and-cloud-target.md); caching: [ADR 0013](0013-availability-caching-redis.md); ids: [ADR 0017](0017-public-identifiers-uuidv7.md)

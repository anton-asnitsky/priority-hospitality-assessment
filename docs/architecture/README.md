# Architecture overview

> **Owner:** `arch-architecture-lead` - **Contributors:** `arch-software-architect`, `arch-cloud-architect`, `arch-security-architect`
> **AI-DLC:** Inception 2.6 Domain Design, 2.7 Units Generation, 2.8 Contract Design
> **Issue:** F-32 (#19) - **Traces:** R-32, S-07 - **Status:** Approved - gate **G2** approved by Anton on 2026-12-06 (decisions D-01..D-24 below) - **Date:** 2026-12-06

## Purpose and scope

This page is the entry point for reviewers. It explains how the Grand Hotel
booking platform is structured, why, and how it grows from **one Booking
microservice** (mandatory scope M0-M3) to the full bonus topology (M4-M7)
**without rewrites**. Details live in the linked documents and ADRs.

| In scope | Out of scope |
|----------|--------------|
| Booking service (.NET 10, EF Core 10, PostgreSQL 18), React 19 SPA, all 25 bonuses as later milestones, local `docker compose` deployment (option A, default), an optional local Kubernetes deployment provisioned with Terragrunt + OpenTofu (option B, D-20, delivered after M5 - D-24), a documented (not provisioned) AWS reference target (D-06) | Payments, a real identity provider, real e-mail delivery, paid cloud resources (project rule), channel managers |

## Architecture principles

1. **Mandatory first, evolutionary after.** M0-M3 run with SPA + booking-api + PostgreSQL only; every bonus is an addition behind a port, a new event subscriber or a compose profile ([ADR 0004](adr/0004-service-decomposition-and-evolution.md)).
2. **Correctness lives in the database.** Double booking is impossible at the PostgreSQL level, not only in code ([ADR 0005](adr/0005-double-booking-prevention.md)).
3. **Clean Architecture inside services**, dependency rule enforced by architecture tests ([ADR 0003](adr/0003-clean-architecture-in-services.md)).
4. **Each service owns its data**; facts cross boundaries as versioned events or published APIs, never shared tables.
5. **Explicit contracts:** OpenAPI for HTTP; AsyncAPI for event channels and roles with JSON Schema payloads ([ADR 0019](adr/0019-asyncapi-event-contracts.md)); contract drift fails CI.
6. **Degrade, don't fail:** only PostgreSQL is a hard dependency of booking; cache, broker, pricing and SMTP outages degrade features.
7. **Security and observability designed in:** layered authorisation, PII-free events, correlation ids end to end ([ADR 0012](adr/0012-observability-opentelemetry.md), [ADR 0014](adr/0014-identity-and-access.md)).
8. **Configuration, not code, switches capabilities on** - the same images run locally (Compose or local Kubernetes), in CI and in a cloud ([ADR 0011](adr/0011-deployment-topology-and-cloud-target.md), [ADR 0020](adr/0020-local-kubernetes-with-terragrunt.md)).

## Quality attributes

Targets come from the vision, the [deployment view](deployment.md) budgets and the
[threat model](../security/threat-model.md). Each has a named verification.

| Attribute | Target | Verified by |
|-----------|--------|-------------|
| Correctness | **0** double bookings under concurrency | Integration test: N parallel creates -> exactly 1 x 201, N-1 x 409 (Testcontainers PostgreSQL); k6 `contention` scenario 1 x 201 / 49 x 409 |
| Search latency | `GET /api/rooms/availability` p95 **< 200 ms** cold, **< 50 ms** warm cache, at 50 VUs | k6 `search_load`, cache on vs off (F-63) |
| Write latency | `POST /api/bookings` p95 **< 300 ms** at 10 req/s (incl. pricing call); `PUT`/`DELETE` p95 < 300 ms | k6 `booking_journey` |
| Read latency | `GET /api/bookings/{id}`, guest history p95 **< 150 ms** at 20 req/s | k6 |
| Edge overhead | Gateway p95 **< 10 ms** | Trace spans (gateway minus upstream) |
| Freshness | Search staleness **<= 10 s** across instances (60 s TTL safety net); booking -> e-mail **< 5 s**; outbox age alert > 60 s | ADR 0013 tests; k6 + Mailpit; `outbox_oldest_age_seconds` in the telemetry files and Degraded readiness locally, Datadog monitor when enabled |
| Resilience | Redis, RabbitMQ, Pricing or SMTP down -> bookings still succeed | Degradation matrix ([deployment 5.3](deployment.md#53-graceful-degradation-per-dependency)); stop-container integration tests |
| Security | OWASP **ASVS 5.0 L2** + API Security Top 10 2023 mapped; no PII in events, logs or cache | [ASVS mapping](../security/asvs-mapping.md); route x role matrix test; event-payload PII scan |
| Maintainability | Domain + application **>= 80 %** line coverage; warnings as errors; layering rules | Coverage report in CI; NetArchTest / ArchUnitNET |
| Contract stability | No breaking change to the mandatory API or a published event version | OpenAPI + AsyncAPI lint, OpenAPI diff + Orval regeneration in CI; event schema contract tests; RabbitMQ topology == `asyncapi.yaml` |
| Deployability | Clean clone to running core stack: **1 command, < 5 min**; core < 2 GiB RAM, full ~4 GiB (option A). Option B (after M5): 1 command (`pwsh scripts/k8s.ps1 up`), < 8 min, Docker memory 4 GB core / 8 GB full | CI `compose-smoke` job; `k8s-smoke` job from F-47 on deploy-path PRs + nightly + manual (D-23) |
| Observability | One `correlation.id` + trace id across gateway -> services -> RabbitMQ -> worker; all signals exported as OTLP (traces and metrics via the OTel SDK, logs via Serilog's OTel sink - D-18); files retained <= 14 days; no PII in telemetry; optional live view via the `viewer` profile (D-19) | CI telemetry checks on the collector files (see fitness functions); `otelcol validate` of every config fragment |
| Frontend | Lighthouse mobile a11y **>= 90**; usable at 360 px; `/search` initial JS **<= 150 kB** gzip | Lighthouse CI, bundle budget |
| Cost | **$0** (local, both options); reference AWS ~$265/month on ECS (EKS variant ~$315) documented only | [deployment 9.3](deployment.md#93-rough-monthly-cost-small-demo-footprint), [9.7](deployment.md#97-eks-variant-continuation-of-option-b---documentation-only) |

## C4 Level 1 - System context

```mermaid
flowchart TB
  guest(["Guest<br/>searches, books, changes,<br/>cancels, sees history"])
  staff(["Front-desk staff<br/>manages bookings for guests"])
  admin(["Hotel admin<br/>audit trail, analytics"])
  sys["Hotel Booking Platform<br/>Grand Hotel, multi-property ready<br/>mock JWT identity built in"]
  mail["E-mail system<br/>SMTP - Mailpit locally"]
  gh["GitHub<br/>Actions CI/CD, GHCR images"]

  guest -->|"HTTPS, browser or installed PWA"| sys
  staff -->|"HTTPS"| sys
  admin -->|"HTTPS"| sys
  sys -->|"confirmation e-mails, M5+"| mail
  gh -.->|"builds and publishes images"| sys

  classDef person fill:#08427b,color:#fff,stroke:#052e56
  classDef system fill:#1168bd,color:#fff,stroke:#0b4884
  classDef external fill:#999,color:#fff,stroke:#6b6b6b
  class guest,staff,admin person
  class sys system
  class mail,gh external
```

Identity is a mock issuer **inside** the platform (A-05), so no external IdP
appears; replacing it with OIDC is a configuration change ([ADR 0014](adr/0014-identity-and-access.md)).

## C4 Level 2 - Containers

### Mandatory scope (M0-M3, also M4 core mode)

```mermaid
flowchart LR
  user(["Guest, Staff, Admin<br/>browser"])
  subgraph platform["Hotel Booking Platform - core mode"]
    fe["frontend<br/>nginx + React 19 SPA<br/>serves the SPA, proxies /api"]
    api["booking-api<br/>.NET 10 ASP.NET Core<br/>REST, mock JWT issuer,<br/>Clean Architecture"]
    mig["migrate<br/>EF Core bundle, one-shot"]
    db[("PostgreSQL 18<br/>database booking<br/>Rooms, Guests, Bookings, AuditLog")]
  end
  user -->|"HTTP :3000 locally"| fe
  fe -->|"/api/* same origin"| api
  api -->|"EF Core + Npgsql, role booking_app"| db
  mig -->|"DDL, role booking_migrator"| db

  classDef container fill:#438dd5,color:#fff,stroke:#2e6295
  classDef store fill:#2f6f9f,color:#fff,stroke:#1f4b6b
  class fe,api,mig container
  class db store
```

Three runtime containers and a migration job. No gateway, cache or broker is
needed for any mandatory requirement; `docker compose up` starts exactly this.

**Two deployment options run the same containers** (human decision D-20,
2026-12-06): **A - Docker Compose** (default, source of truth for the mandatory
stack) and **B - local Kubernetes** (kind, provisioned by Terragrunt + OpenTofu,
one umbrella Helm chart, NetworkPolicies mirroring the compose networks). Same
images, env var names and values, and service DNS names; the reviewer chooses.
Option B is delivered by F-47 **after M5** (Anton's G2 decision D-24)
([deployment view section 10](deployment.md#10-deployment-option-b-local-kubernetes-terragruntterraform),
[ADR 0020](adr/0020-local-kubernetes-with-terragrunt.md)).

### Target scope (all bonuses, M5-M7)

```mermaid
flowchart LR
  user(["Browser<br/>React SPA / PWA"])
  subgraph edge["Edge"]
    gw["gateway<br/>YARP: routing, rate limits,<br/>security headers, JWT pre-check"]
    fe["frontend<br/>nginx, static SPA"]
  end
  subgraph svc["Services"]
    api["booking-api<br/>REST, token issuer, SignalR hub,<br/>event store, read models, outbox"]
    pr["pricing-api<br/>season and occupancy rules"]
    nw["notification-worker<br/>e-mail confirmations"]
    an["analytics-api<br/>occupancy, trends, revenue"]
    ly["loyalty-api<br/>points ledger, tiers"]
  end
  subgraph data["Data and messaging"]
    db[("PostgreSQL 18<br/>one database per service")]
    rd[("Redis<br/>availability cache L2")]
    mq[["RabbitMQ<br/>integration events"]]
  end
  mp["Mailpit<br/>SMTP"]
  otel["OTel collector<br/>OTLP JSON files,<br/>Datadog optional,<br/>Aspire viewer opt-in"]

  user --> gw
  gw -->|"/"| fe
  gw -->|"/api, /hubs"| api
  gw -->|"/api/prices"| pr
  gw -->|"/api/analytics"| an
  gw -->|"/api/loyalty"| ly
  api -->|"quote, direct call"| pr
  api --> db
  api -.->|"cache-aside"| rd
  api -.->|"outbox relay"| mq
  mq -.->|"booking events"| nw & an & ly & pr
  ly -.->|"LoyaltyTierChanged"| mq
  nw -->|"contact lookup, service token"| api
  nw -->|"SMTP"| mp
  pr & nw & an & ly --> db
  gw & api & pr & nw & an & ly -.->|"OTLP"| otel

  classDef container fill:#438dd5,color:#fff,stroke:#2e6295
  classDef store fill:#2f6f9f,color:#fff,stroke:#1f4b6b
  class gw,fe,api,pr,nw,an,ly container
  class db,rd,mq store
```

Solid = synchronous, dotted = asynchronous or optional. The gateway is
north-south only; east-west calls go direct. Placement rules: the SignalR hub,
event store and Booking's own read models live **inside booking-api**; Analytics
and Loyalty are separate event-fed services. Network zones, ports, profiles and
the AWS mapping: [deployment view](deployment.md); responsibilities and data
ownership: [service map](services.md).

## Request flow - create a booking (mandatory scope)

```mermaid
sequenceDiagram
  autonumber
  actor G as Guest
  participant SPA as React SPA
  participant NX as nginx frontend
  participant API as Booking.Api
  participant APP as CreateBooking handler
  participant DOM as Booking aggregate
  participant DB as PostgreSQL

  G->>SPA: choose room and dates, press Book
  SPA->>SPA: Zod validation mirrors the API rules, today in the hotel time zone
  SPA->>NX: POST /api/bookings - Bearer JWT, X-Correlation-ID
  NX->>API: proxy, same origin
  API->>API: validate JWT - 401, FluentValidation with hotel-zone today - 400
  API->>APP: command plus current user
  APP->>DB: load room - 404 if unknown or inactive
  APP->>APP: guestId from token, ownership rule - 403
  APP->>DOM: Booking.Create with stay, room, 100 USD per night
  DOM-->>APP: booking with BookingCreated domain event
  APP->>DB: friendly overlap pre-check - 409 room_unavailable
  APP->>DB: SaveChanges in one transaction
  Note over APP,DB: INSERT Bookings and INSERT AuditLog via the SaveChanges interceptor
  alt exclusion constraint violated - SQLSTATE 23P01
    DB-->>APP: error, rollback
    APP-->>API: RoomUnavailable
    API-->>SPA: 409 ProblemDetails room_unavailable
    SPA-->>G: room just taken, results refreshed
  else committed
    DB-->>APP: ok
    APP-->>API: BookingDto
    API-->>SPA: 201 Created, Location /api/bookings/uuid
    SPA-->>G: open /booking/uuid
  end
```

From M5 the same use case adds a pricing quote with fallback, the event-store
append, the outbox row and the idempotency record **inside the same transaction**,
then fan-out to notification, analytics and loyalty. The handler does not change;
only adapters are added. Full target flow:
[`services.md` section 7.1](services.md#71-create-booking-target-topology-m5); cached search:
[section 7.2](services.md#72-availability-search-with-cache-aside-m5-adr-0013).

## Architecture runway

| Milestone | Added | ADRs | What does **not** change |
|-----------|-------|------|--------------------------|
| **M0** Foundation | 4-project solution, Vite SPA, PostgreSQL in compose, CI; one end-to-end call `GET /api/rooms/availability` | [0001](adr/0001-record-architecture-decisions.md), [0002](adr/0002-postgresql-as-database.md), [0003](adr/0003-clean-architecture-in-services.md) | - |
| **M1** Backend core | 6 endpoints; mock issuer (HS256); exclusion constraint + `xmin`; `available_rooms` SQL function + tested grant matrix + Npgsql auto-prepare (ADR 0018, D-17); AuditLog from domain events; UUIDv7 ids; UTC timestamps and hotel-zone "today" via `IClock` (D-09); **seams:** `IPricingProvider` (static), `IAvailabilityQuery`, domain events, `hotelId` default 1 | [0004](adr/0004-service-decomposition-and-evolution.md), [0005](adr/0005-double-booking-prevention.md), [0014](adr/0014-identity-and-access.md), [0017](adr/0017-public-identifiers-uuidv7.md), [0018](adr/0018-database-access-via-routines.md) | Mandated tables R-11..R-14 keep their columns forever |
| **M2** Frontend core | Three pages; Ant Design 6 components + theme tokens (static CSS, strict CSP); Orval client from OpenAPI; TanStack Query; React Hook Form + Zod; in-memory token; logical CSS; all strings via `t()` | [0009](adr/0009-frontend-architecture.md) | Relative `/api` base URL - works behind nginx or gateway |
| **M3** Docs | README, OpenAPI, this overview, coverage, SQL script | [0001](adr/0001-record-architecture-decisions.md) | - |
| **M4** Platform and quality | Full containerisation (core profile), health checks, structured JSON logs via Serilog (stdout JSON + `Serilog.Sinks.OpenTelemetry`, D-18) + OpenTelemetry SDK for traces/metrics + correlation ids (OTLP export dormant until an endpoint is set), RBAC policies + matrix test, service-level rate limits, CI security scans, integration/E2E suites | [0011](adr/0011-deployment-topology-and-cloud-target.md), [0012](adr/0012-observability-opentelemetry.md), [0014](adr/0014-identity-and-access.md), [0016](adr/0016-edge-protection-rate-limiting-and-headers.md) | No new application deployable; middleware and configuration only |
| **M5** Distributed | YARP gateway; HybridCache + Redis; RabbitMQ (`RabbitMQ.Client` 7) + in-house outbox/inbox (`BuildingBlocks.Messaging`, ~+1-1.5 h on F-52) with `outbox_claim` routine; notification-worker + Mailpit; pricing-api (Booking calls it through a Kiota C# client behind `IPricingProvider`, $100 fallback - D-05, D-15); event store with AuditLog projection; CQRS read models; ES256 + JWKS; service tokens; `Idempotency-Key` (D-08) | [0006](adr/0006-async-messaging-with-outbox.md), [0007](adr/0007-event-sourced-audit-and-cqrs.md), [0008](adr/0008-pricing-integration.md), [0010](adr/0010-api-gateway-yarp.md), [0013](adr/0013-availability-caching-redis.md), [0018](adr/0018-database-access-via-routines.md), [0019](adr/0019-asyncapi-event-contracts.md) | Use cases and mandatory API: adapters plug into M1 ports; `Bookings` stays the state table so ADR 0005 still guards writes |
| **After M5** Deployment option B (F-47, D-24) | kind + Terragrunt + OpenTofu + `hotel` Helm chart for the core and M5 services, NetworkPolicies, `iac-lint` + `k8s-smoke` CI (deploy-path PRs + nightly + manual, D-23); scheduled by the product owner after M5 | [0020](adr/0020-local-kubernetes-with-terragrunt.md), [0011](adr/0011-deployment-topology-and-cloud-target.md) | IaC and chart values only, never application code; Compose stays the default. Services added later (M6, M7) bring their chart values and NetworkPolicy rules in their Definition of Done |
| **M6** Experience and compliance | analytics-api; SignalR hub in booking-api; PWA; EN/HE + RTL; GDPR export/erasure; advanced filters; OTel collector -> telemetry files (Datadog fragment supported, off by default; opt-in Aspire dashboard `viewer` profile - D-19) + telemetry report; k6 | [0004](adr/0004-service-decomposition-and-evolution.md), [0009](adr/0009-frontend-architecture.md), [0012](adr/0012-observability-opentelemetry.md), [0015](adr/0015-gdpr-erasure-with-event-sourcing.md) | Analytics is a new subscriber (no producer change); SPA adds providers, not page rewrites |
| **M7** Business extensions | loyalty-api; preferences and multi-property as **modules** in Booking (`Hotels`, `HotelId` default 1) | [0004](adr/0004-service-decomposition-and-evolution.md), [0008](adr/0008-pricing-integration.md), [0014](adr/0014-identity-and-access.md) | `hotelId` is in every event from v1; Hotel 1 keeps all mandatory behaviour |

### Fitness functions (checked per milestone, reported in each retro)

| Check | Mechanism | From |
|-------|-----------|------|
| Layering / dependency rule | Architecture test: Domain references nothing; Application has no EF Core, ASP.NET Core or `RabbitMQ.Client` | M0 |
| Strict CSP holds with Ant Design | Playwright E2E fails on any `securitypolicyviolation` event; no runtime `<style>` injected (ADR 0009 / 0016) | M2 |
| Double-booking guarantee | Parallel-create integration test on real PostgreSQL | M1 |
| AsyncAPI + OpenAPI lint in CI | `contracts-lint` job: `asyncapi validate docs/api/asyncapi.yaml` (pinned `@asyncapi/cli`) and OpenAPI lint of `docs/api/openapi.yaml`; PR fails on any error ([ADR 0019](adr/0019-asyncapi-event-contracts.md)) | M0 |
| HTTP contract compatibility | Generated OpenAPI == `docs/api/openapi.yaml`; breaking-change diff; Orval regeneration has no diff | M1 / M2 |
| Authorisation coverage | Route x role matrix test fails on any un-policied endpoint | M4 |
| Edge allow-list | Gateway routes == OpenAPI paths; `/internal/*` unreachable through the gateway | M5 |
| Event contracts and privacy | Serialised samples validate against schemas; outbox routing keys and headers match the AsyncAPI `send` operations; declared RabbitMQ topology == `asyncapi.yaml` channels (Testcontainers); payload scan finds no e-mail / phone | M5 |
| Replay equals state | Folding a booking stream equals the `Bookings` row | M5 |
| NFR budgets | k6 thresholds from the quality attributes table | M6 |
| Telemetry continuity and privacy | CI full-stack smoke: one booking yields one trace id with spans from gateway, booking-api and notification-worker in `traces.jsonl`, and log records carrying the same `correlation.id` as the `AuditLog` row; `*.jsonl` files contain no e-mail, phone, JWT or seeded demo-name patterns ([ADR 0012](adr/0012-observability-opentelemetry.md)) | M6 |
| Collector config validity | `otelcol-contrib validate` on `base+file`, `base+file+datadog` (dummy key) and `base+file+viewer` with the pinned image, so the dormant fragments cannot rot | M6 |
| UI and API agree on dates | Shared boundary cases (`checkIn` = hotel-zone today / yesterday, run with a browser zone and a server zone different from the hotel's) pass in the Zod schema and the API validator (D-09) | M1 / M2 |
| Both deployment paths work and stay equivalent | `compose-smoke` (option A, every PR) and `k8s-smoke` (option B, deploy-path PRs + nightly + manual - D-23) run the same k6 `smoke` + Playwright subset; `iac-lint` (fmt, validate, `helm lint`, kubeconform, Trivy config, lock files present, no `:latest`); parity check: env var names rendered by the `hotel` chart for `values-full.yaml` == the compose `full` service environments | After M5 (F-47, D-24) |
| Kubernetes isolation holds (option B) | NetworkPolicy negative test (frontend -> `db:5432` refused, booking-api -> db allowed); no ServiceAccount token mounted; Pod Security `restricted` admits every app pod | After M5 (F-47, D-24) |

## Documentation map

| Area | Document | Owner |
|------|----------|-------|
| Overview (this page) | [`README.md`](README.md) | arch-architecture-lead |
| Service map, data ownership, ER model, flows, consistency | [`services.md`](services.md) | arch-software-architect |
| Integration events (catalogue, envelope, versioning, routing) | [`events/README.md`](events/README.md) + [JSON Schemas](events/) (payload source of truth) | arch-software-architect |
| Event contract (AsyncAPI 3.0: broker, exchanges, routing keys, queues, send/receive per service, headers) | [`../api/asyncapi.yaml`](../api/asyncapi.yaml), [ADR 0019](adr/0019-asyncapi-event-contracts.md) | arch-software-architect, dev-tech-leader |
| Frontend architecture | [`frontend.md`](frontend.md) | arch-software-architect |
| HTTP contract | [`../api/openapi.yaml`](../api/openapi.yaml), [`../api/README.md`](../api/README.md) | arch-software-architect, dev-tech-leader |
| Deployment (option A Compose, option B local Kubernetes), resilience, caching, observability, performance, AWS reference (ECS, EKS variant) | [`deployment.md`](deployment.md), [ADR 0020](adr/0020-local-kubernetes-with-terragrunt.md) | arch-cloud-architect |
| Threat model (STRIDE), PII inventory, residual risks | [`../security/threat-model.md`](../security/threat-model.md) | arch-security-architect |
| OWASP ASVS L2 / API Top 10 mapping | [`../security/asvs-mapping.md`](../security/asvs-mapping.md) | arch-security-architect |
| ADR process and index | [`adr/README.md`](adr/README.md) | arch-architecture-lead |
| Requirements, vision, features, roadmap | [`../assignment/requirements.md`](../assignment/requirements.md), [`../product/vision.md`](../product/vision.md), [`../product/features-plan.md`](../product/features-plan.md), [`../product/roadmap.md`](../product/roadmap.md) | product team |

## ADR index

ADRs 0003-0020 were **Accepted as a set at gate G2 by Anton on 2026-12-06** (D-12), with the decision outcomes below; ADRs whose decision changed at G2 (0008 - Kiota client, 0012 - Serilog kept and viewer profile, 0020 - F-47 after M5) were amended, and the others were aligned in wording (decision records, Serilog `LogContext`, hotel time zone, `outbox_claim`) before acceptance.

| ADR | Title | Status | Owner | Decision in one line |
|-----|-------|--------|-------|----------------------|
| [0001](adr/0001-record-architecture-decisions.md) | Record architecture decisions | Accepted (process) | arch-architecture-lead | MADR files in the repo; lead decides when an ADR is needed; supersede, never rewrite |
| [0002](adr/0002-postgresql-as-database.md) | PostgreSQL 18 as the database | Accepted (intent capture) | arch-architecture-lead | PostgreSQL over SQL Server for range types and exclusion constraints, free multi-arch container |
| [0003](adr/0003-clean-architecture-in-services.md) | Clean Architecture inside services | Accepted (G2, 2026-12-06) | arch-software-architect | Domain / Application / Infrastructure / Api with ports; hand-written handlers, no MediatR (D-02) or AutoMapper |
| [0004](adr/0004-service-decomposition-and-evolution.md) | Service decomposition and evolution | Accepted (G2, 2026-12-06) | arch-software-architect | Booking first; Pricing, Notification, Analytics (M6), Loyalty (M7) added at bonus milestones (D-10); preferences and multi-property stay modules |
| [0005](adr/0005-double-booking-prevention.md) | Double-booking prevention | Accepted (G2, 2026-12-06) | arch-software-architect | PostgreSQL exclusion constraint on room + date range, `23P01` -> 409; `xmin` for lost updates |
| [0006](adr/0006-async-messaging-with-outbox.md) | Async messaging with transactional outbox | Accepted (G2, 2026-12-06) | arch-software-architect | RabbitMQ + official `RabbitMQ.Client` 7 + in-house outbox/inbox behind `IMessagePublisher` / `IIntegrationEventHandler<T>`; no MassTransit (D-01); at-least-once delivery, idempotent consumers |
| [0007](adr/0007-event-sourced-audit-and-cqrs.md) | Event-sourced audit and CQRS | Accepted (G2, 2026-12-06) | arch-software-architect | Hybrid: `Bookings` stays the write model, events appended in the same transaction; AuditLog and read models projected inline |
| [0008](adr/0008-pricing-integration.md) | Pricing integration | Accepted (G2, 2026-12-06) | arch-software-architect | Direct sync quote with timeout, retry, breaker; fallback to $100/night recorded as `PriceSource = Fallback` and metered (D-05); `PricingServiceClient` wraps a Kiota C# client, Kiota retry/redirect handlers off (D-15) |
| [0009](adr/0009-frontend-architecture.md) | Frontend architecture | Accepted (G2, 2026-12-06) | arch-software-architect | Ant Design 6 (tokens via `ConfigProvider`, zero-runtime static CSS, nonce fallback pre-approved - D-14), Orval client from OpenAPI, TanStack Query, RHF + Zod with AntD as presentation, in-memory token, logical CSS, dates in the hotel time zone (D-09) |
| [0010](adr/0010-api-gateway-yarp.md) | API gateway with YARP | Accepted (G2, 2026-12-06) | arch-cloud-architect | YARP for north-south routing, rate limits, headers and JWT pre-check; no retries at the edge |
| [0011](adr/0011-deployment-topology-and-cloud-target.md) | Deployment topology and cloud target | Accepted (G2, 2026-12-06) | arch-cloud-architect | Compose with profiles; config-activated adapters; AWS ECS Fargate reference, documentation only (D-06, D-21) |
| [0012](adr/0012-observability-opentelemetry.md) | Observability with OpenTelemetry: file exporter first, Datadog supported but not configured | Accepted (G2, 2026-12-06) | arch-cloud-architect | OTel SDK for traces and metrics, **Serilog** for logs (JSON console + `Serilog.Sinks.OpenTelemetry`, D-18) -> pinned contrib collector -> OTLP JSON files per signal (14-day rotation); Datadog exporter + connector in a dormant fragment (overlay + `DD_API_KEY`); opt-in **Aspire dashboard** `viewer` profile, loopback-only (D-19); same collector in cloud |
| [0013](adr/0013-availability-caching-redis.md) | Availability caching | Accepted (G2, 2026-12-06) | arch-cloud-architect | HybridCache L1 10 s + Redis L2 60 s, month tags invalidated after commit; never on the write path |
| [0014](adr/0014-identity-and-access.md) | Identity and access | Accepted (G2, 2026-12-06) | arch-security-architect | Mock issuer; HS256 to M4, ES256 + JWKS from M5; gateway + policy + application-layer ownership; 403 for foreign resources (D-04); service tokens |
| [0015](adr/0015-gdpr-erasure-with-event-sourcing.md) | GDPR erasure with event sourcing | Accepted (G2, 2026-12-06) | arch-security-architect | PII-free events, PII only in `Guests`; erasure anonymises the row, events and audit retained |
| [0016](adr/0016-edge-protection-rate-limiting-and-headers.md) | Edge protection | Accepted (G2, 2026-12-06) | arch-security-architect | Rate limits at gateway and service, strict CSP (`style-src 'self'` kept with Ant Design zero-runtime CSS; nonce fallback pre-approved - D-14) and headers, same-origin (no CORS), request limits |
| [0017](adr/0017-public-identifiers-uuidv7.md) | Public identifiers | Accepted (G2, 2026-12-06) | arch-architecture-lead | `Guests.Id` and `Bookings.Id` are UUIDv7 (D-03); rooms and hotels keep integers |
| [0018](adr/0018-database-access-via-routines.md) | Database access via stored procedures and functions | Accepted (G2, 2026-12-06) | dba-tech-leader | EF Core LINQ + SaveChanges for aggregates with a tested per-table grant matrix; PostgreSQL routines only for `available_rooms` (M1) and `outbox_claim` (M5), `SECURITY INVOKER`; Npgsql auto-prepare + compiled queries; full sealing not adopted, write sealing via EF SP mapping kept as upgrade path (D-17) |
| [0019](adr/0019-asyncapi-event-contracts.md) | AsyncAPI 3.0 event contracts | Accepted (G2, 2026-12-06) | arch-software-architect | `docs/api/asyncapi.yaml` (AsyncAPI 3.0.0) describes exchanges, routing keys, queues, send/receive and AMQP bindings; payloads `$ref` the JSON Schemas; CloudEvents mapped, not adopted; lint + contract + topology tests in CI |
| [0020](adr/0020-local-kubernetes-with-terragrunt.md) | Local Kubernetes deployment option with Terragrunt and OpenTofu/Terraform | Accepted (G2, 2026-12-06) | arch-cloud-architect | Option B next to Compose (still default), **delivered after M5** (D-24): kind (NetworkPolicy enforced by kindnet), Terragrunt 1.1 units driving **OpenTofu** (D-22), one umbrella Helm chart + data chart, official images only (no Bitnami), plain StatefulSets, YARP via NodePort with optional Envoy Gateway, migrate as Helm hook Job, same images/env/DNS names; `k8s-smoke` on deploy-path PRs + nightly + manual (D-23); ECS stays the cloud reference, EKS documented as variant (D-21) |

## Consolidation rulings (2026-12-06)

| # | Issue | Ruling | Documents changed |
|---|-------|--------|-------------------|
| 1 | ADRs cited as plain text ("ADR-0003..0009") | All cross-references are relative links to real files; every link in architecture, API and security docs checked | deployment.md, ADR 0004, 0007, 0008, 0010-0016 |
| 2 | F-53: Booking calls Pricing "via the gateway" | **Direct** internal call; the gateway is north-south only and exposes `/api/prices/*` to the SPA (anonymous, rate limited; `guestId` honoured only for self or a service token) | services.md, ADR 0004, 0008, 0010, 0014, api/README.md |
| 3 | Cache invalidation (generation counter vs tags) | **ADR 0013 wins**: HybridCache, month tags, 10 s L1 / 60 s L2; generation counter kept only as ADR 0013's fallback. `PriceRulesChanged` deferred (not in v1 catalogue) | services.md, deployment.md 6, ADR 0013, events/README.md |
| 4 | Token signing | **HS256 in M1-M4** (single validator), **ES256 + JWKS from M5**; gateway and other services hold no signing secret | deployment.md 4.2 and Q5, ADR 0010, ADR 0014 |
| 5 | Public ids | `Id` columns kept as mandated, typed **UUIDv7** for `Guests` and `Bookings`; integers for `Rooms`, `Hotels`; new ADR 0017 | services.md ER model, openapi.yaml, event schemas, ADR 0014, threat model |
| 6 | Placement of analytics, hub, event store | Hub, event store and Booking read models **inside booking-api**; Analytics (`analytics-api`, M6) and Loyalty (`loyalty-api`, M7) are **separate containers** | deployment.md (topology, profiles, limits, cloud, cost), ADR 0010, 0011, threat model DFD |
| 7 | Migrations | One-shot **`migrate`** container with a separate DDL role; APIs never migrate on startup; `dba-tech-leader` consulted (confirmation recorded at G2) | services.md, deployment.md, ADR 0002, 0007, 0011, threat model T-31 |
| 8 | Security review of ADR 0003-0013 and OpenAPI | Lightweight cross-check done; 9 contradictions fixed (notably: no PII in notification messages, `/internal/*` service tokens, quote `guestId` leak, 429s and token lifetime in OpenAPI) | [threat model section 7](../security/threat-model.md#7-security-review-status-of-architecture-artifacts) |
| 9 | MassTransit and MediatR licensing | Flagged as **D-01** and **D-02** below; **D-01 decided by Anton 2026-12-06: no MassTransit** - ADR 0006 rewritten around `RabbitMQ.Client` + in-house outbox/inbox | ADR 0003, 0004, 0006, 0011, 0012, services.md Q6/Q7, events/README.md, deployment.md, technical-environment.md |
| 10 | UI component library (human decision 2026-12-06, **D-13**) | **Ant Design 6** with theme tokens via `ConfigProvider`; RHF + Zod keep form state and validation; zero-runtime static CSS so ADR 0016's strict `style-src 'self'` is unchanged | ADR 0009, frontend.md, ADR 0016, threat model T-27, technical-environment.md |
| 11 | Event contract standard (human direction 2026-12-06, **D-16**) | **AsyncAPI 3.0** document for the event transport, payloads by `$ref` to the existing JSON Schemas; DLQ reason header made explicit (`x-failure-reason`, consumer republishes to its DLX - a plain reject cannot add headers) | new ADR 0019, `api/asyncapi.yaml`, ADR 0006, events/README.md and schema descriptions, api/README.md |
| 12 | API client generator (human question 2026-12-06, **D-15**) | Evaluated, **not changed**: Orval stays in ADR 0009 for the SPA; Kiota C# recommended for .NET service-to-service clients - approved by Anton at G2 (ruling 16) | ADR 0009 (Kiota row and evaluation), api/README.md |
| 13 | Anton's direction to consider routine-only data access | ADR 0018 proposes EF Core + grant matrix with targeted routines, D-17 (approved at G2) | services.md, ADR 0002/0005/0007 links, threat model T-16/T-31/T-52, technical-environment.md, project.md (PROPOSED) |
| 14 | Observability backend (human decision 2026-12-06, **D-07**): "Full OpenTelemetry support. As a first exporter - text files. Optional - DataDog exporter (supported but not configured)" | Grafana LGTM and the Aspire dashboard removed everywhere. OTel SDKs for all signals -> pinned contrib collector (profile `observability`/`full`, not in the mandatory stack) -> OTLP JSON files per signal with 14-day rotation; Datadog exporter + connector as a dormant collector fragment switched on by an overlay + `DD_API_KEY`; same collector image in the cloud (not ADOT, which is deprecating its Datadog exporter); gateway does not trust inbound `traceparent`; proposed: Serilog replaced by `ILogger` -> OTel (D-18 - **not adopted at G2, Serilog kept**, ruling 16); B-25 dashboards answered by Datadog dashboards-as-code + a file-based report (D-19 - at G2 extended by an opt-in Aspire viewer profile) | ADR 0012 (rewritten), deployment.md 2-4, 7-9, 11-12, ADR 0006, 0010, 0011, 0013, 0015, 0016, frontend.md, threat model (T-43, T-45, T-53, T-54, RR-13, RR-15), asvs-mapping.md, technical-environment.md, project.md |
| 15 | Second deployment option (human decision 2026-12-06, **D-20**): "Deployment: Let's add another deployment option with a locally running K8S cluster and Terragrunt/Terraform IaaC. It will live alongside with Docker Compose option and will let the reviewer decide which one to take." | New ADR 0020: **option B** = kind + Terragrunt + OpenTofu + Helm; Compose stays **option A, the default** and the mandatory-scope source of truth; same images, env names/values and DNS names (no code change); ADR 0011 decision 4 amended ("no Kubernetes now" -> Compose default, Kubernetes optional); ECS kept as cloud reference with an EKS variant (D-21 open); new threats T-55..T-60, RR-16/RR-17, trust boundary TB7; proposed feature F-47 | ADR 0020 (new), ADR 0011, 0012, 0016, deployment.md (3, 9.6, 9.7, 10, 11, 12), threat model, asvs-mapping.md, technical-environment.md, project.md |
| 16 | **G2 approval (Anton, 2026-12-06)** - every open D-row decided | Recommendations accepted except two deviations: **D-18 keep Serilog** (JSON console + `Serilog.Sinks.OpenTelemetry`; correlation id via `LogContext` enricher, redaction via destructuring policies; second export path accepted) and **D-24 F-47 after M5** (not M4). D-19: opt-in **Aspire dashboard** `viewer` profile chosen over Grafana LGTM (OTLP-native, ~5-10x lighter). D-09 recorded as "UTC in DB, Hotels timezone in UI". D-15 C#: Kiota clients from M5 behind ports, provider-owned OpenAPI documents | All ADR 0003-0020 headers, adr/README.md, services.md, deployment.md (2, 3, 4.2, 5.3, 7, 9.7, 10, 11, 12), frontend.md, events/README.md, api/openapi.yaml + README.md + asyncapi.yaml, threat model (T-08, T-43, T-45, section 6, RR-06, RR-13, RR-14, section 7), asvs-mapping.md, technical-environment.md, project.md |

## Decisions requiring Anton at G2

> **G2 approved by Anton on 2026-12-06.** Every row below is decided; there are
> no open architecture decisions. Two outcomes deviate from the recommendation:
> **D-18** (Serilog kept) and **D-24** (F-47 after M5). Decisions are recorded under
> `## Decided` in `aidlc/spaces/default/memory/project.md`.

Deduplicated across `services.md` section 9, `deployment.md` section 12 and the
threat model. Residual risks are referenced, not repeated.

| # | Decision | Source | Recommendation and outcome |
|---|----------|--------|----------------------------|
| D-01 | ~~MassTransit: pin v8, buy a v9 licence, or switch library~~ | [ADR 0006](adr/0006-async-messaging-with-outbox.md), services Q6 | **Decided by Anton 2026-12-06: no MassTransit.** Outcome: official `RabbitMQ.Client` 7 + in-house outbox/inbox (`BuildingBlocks.Messaging`) behind `IMessagePublisher` / `IIntegrationEventHandler<T>`; Wolverine (MIT) as documented fallback; ~+1-1.5 focused hours on F-52 (M5) |
| D-02 | ~~No MediatR (commercial licence); hand-written command/query handlers~~ | [ADR 0003](adr/0003-clean-architecture-in-services.md), services Q7 | **Decided by Anton 2026-12-06: approve** - no MediatR, hand-written handlers; satisfies F-55 "MediatR-style" without a licensed dependency |
| D-03 | ~~UUIDv7 ids for bookings and guests (changes the draft contract)~~ | [ADR 0017](adr/0017-public-identifiers-uuidv7.md) | **Decided by Anton 2026-12-06: approve** - UUIDv7 for `Guests` and `Bookings` |
| D-04 | ~~403 vs 404 for another guest's resource~~ | RR-06, F-14/F-16 | **Decided by Anton 2026-12-06: keep 403** (product AC); UUIDv7 makes probing impractical |
| D-05 | ~~Pricing outage: book at the static fallback rate or reject with 503~~ | [ADR 0008](adr/0008-pricing-integration.md), deployment Q3 | **Decided by Anton 2026-12-06: fallback** - book at $100/night, flagged `PriceSource = Fallback` and metered |
| D-06 | ~~Real cloud deployment (paid) or reference design only~~ | [ADR 0011](adr/0011-deployment-topology-and-cloud-target.md), deployment Q2 | **Decided by Anton 2026-12-06: documentation only** - no paid resources |
| D-07 | ~~Observability backend: Grafana LGTM or Aspire dashboard~~ | [ADR 0012](adr/0012-observability-opentelemetry.md), deployment Q1 | **Decided by Anton 2026-12-06:** "Full OpenTelemetry support. As a first exporter - text files. Optional - DataDog exporter (supported but not configured)." Outcome: OTel SDKs for traces, metrics and logs in every .NET service -> pinned OTel Collector (contrib) -> OTLP JSON files per signal in `./observability/data` (rotation 20 MB x 14, max 14 days); Datadog exporter + `datadog/connector` in a separate config fragment loaded only via `deploy/observability/compose.datadog.yaml` with `DD_API_KEY`/`DD_SITE`; no UI container by default (G2: opt-in `viewer` profile added by D-19); collector not in the mandatory stack (stdout JSON logs there) |
| D-08 | ~~`Idempotency-Key` in M1 or M5~~ | services Q1 | **Decided by Anton 2026-12-06: M5** with the outbox; header documented as optional (and ignored) before |
| D-09 | ~~"Today" for `checkIn >= today` evaluated in the hotel's time zone~~ | services Q5 | **Decided by Anton 2026-12-06:** "UTC in DB, Hotels timezone in UI". All timestamps (`timestamptz`) stored in UTC; stay dates (check-in/out) are calendar dates; the UI displays and validates dates in the hotel's time zone; the API applies the same hotel-zone "today" rule so UI and API agree (config `Hotel__TimeZone` / `HOTEL_TIME_ZONE` for Hotel 1, `Hotels.TimeZone` from M7) - [services 5](services.md#5-booking-service---logical-data-model), [ADR 0009](adr/0009-frontend-architecture.md), [`openapi.yaml`](../api/openapi.yaml) |
| D-10 | ~~Two additional deployables: `analytics-api` (M6), `loyalty-api` (M7)~~ | [ADR 0004](adr/0004-service-decomposition-and-evolution.md) | **Decided by Anton 2026-12-06: approve** - each is a profile, core stays 3 containers |
| D-11 | ~~Accept residual risks **RR-01..RR-17**~~ | [threat model section 6](../security/threat-model.md#6-residual-risks-requiring-antons-acceptance) | **Decided by Anton 2026-12-06: accepted as documented** (local-only assessment, stated revisit triggers; RR-14 dietary data as coded values, no free text; RR-13 now also covers the opt-in viewer UI) |
| D-12 | ~~Approve ADRs 0003-0020 as a set, with the outcomes of D-01..D-11 and D-13..D-24~~ | this page | **Decided by Anton 2026-12-06: approved** - all ADRs 0003-0020 "Accepted (G2, 2026-12-06)"; ADR 0008, 0012 and 0020 amended for D-15, D-18/D-19 and D-24 - see sign-off below |
| D-13 | ~~UI component library~~ | [ADR 0009](adr/0009-frontend-architecture.md), [`frontend.md`](frontend.md) | **Decided by Anton 2026-12-06: Ant Design (AntD).** Outcome: AntD 6, tokens via `ConfigProvider`, RTL via `direction` + `he_IL`, React Hook Form + Zod for form state (AntD `Form.Item` for layout only), dayjs date pickers, zero-runtime static CSS |
| D-14 | ~~Contingency only - if the M2 spike shows AntD still injecting runtime `<style>` tags under zero-runtime mode~~ | [ADR 0016](adr/0016-edge-protection-rate-limiting-and-headers.md) section 2, [ADR 0009](adr/0009-frontend-architecture.md) | **Decided by Anton 2026-12-06: pre-approved** - a per-response style nonce emitted by the frontend nginx (`ConfigProvider csp={{ nonce }}`) may be applied without a further decision; `'unsafe-inline'` for styles stays forbidden |
| D-15 | ~~API client generator (SPA and .NET service-to-service)~~ - Anton asked 2026-12-06 whether Kiota is a better choice than Orval | [ADR 0009](adr/0009-frontend-architecture.md) section "Kiota evaluation", [ADR 0008](adr/0008-pricing-integration.md) | **SPA: decided by Anton 2026-12-06 - keep Orval** ("I agree about Orval. Let's leave it intact."). **C#: decided by Anton at G2 2026-12-06 - approve Kiota C# clients from M5** for booking-api -> pricing-api and notification-worker -> booking `/internal/*`: `PricingServiceClient` wraps a Kiota-generated client behind `IPricingProvider`, Kiota retry/redirect handlers off (resilience stays in ADR 0008), generated from provider-owned OpenAPI documents (`pricing-api.yaml`, `booking-internal.yaml`); `Microsoft.Kiota.Bundle` (MIT) added to the technical environment. Fallback: hand-written typed `HttpClient` |
| D-16 | ~~Event contract standard~~ | [ADR 0019](adr/0019-asyncapi-event-contracts.md) | **Directed by Anton 2026-12-06: "Event-Driven: Consider to use AsyncAPI contracts standard."** Outcome: `docs/api/asyncapi.yaml` (AsyncAPI 3.0.0) with payloads `$ref`-ing the JSON Schemas; CloudEvents mapped, not adopted; AsyncAPI + OpenAPI lint in CI from M0, contract and topology tests in M5. ADR 0019 confirms at G2 |
| D-17 | ~~Seal all data access behind stored procedures/functions (Anton's direction, 2026-12-06: "consider")~~ | [ADR 0018](adr/0018-database-access-via-routines.md), threat model T-16/T-31/T-52 | **Decided by Anton 2026-12-06: approve the recommendation** - EF Core + tested grant matrix + `available_rooms` (M1) and `outbox_claim` (M5) routines, Npgsql auto-prepare, compiled queries. Recommendation was: **Do not seal everything.** EF Core 10 + Npgsql support it (SP mapping since EF7, output parameters only, PostgreSQL 14+), but it costs ~+1.5-2.5 h of the 5 h mandatory budget, adds no injection protection and moves risk into `SECURITY DEFINER` code. Adopt: EF Core + per-table grants tested as `booking_app`; `available_rooms` SQL function (M1) and `outbox_claim` (M5), `SECURITY INVOKER`; write sealing via EF SP mapping as an Infrastructure-only upgrade path on stated triggers Performance and testability (Anton's follow-up): PostgreSQL has no shared plan cache - PL/pgSQL plans are per connection, same as Npgsql prepared statements; adopt Npgsql auto-prepare + EF compiled queries on hot paths, measure with k6 and `pg_stat_statements`; rules stay in C# for unit-testability (ADR 0018 section "Performance and testability"). |
| D-18 | ~~Logging library after D-07: keep Serilog (JSON console + `Serilog.Sinks.OpenTelemetry`) or log through `ILogger` -> OpenTelemetry logs directly~~ | [ADR 0012](adr/0012-observability-opentelemetry.md) "Logging API", technical-environment.md section 3 | **Decided by Anton 2026-12-06: keep Serilog** (JSON console + `Serilog.Sinks.OpenTelemetry`) - **deviation** from the recommendation (`ILogger` -> OTel SDK). Consequences recorded in ADR 0012: a second export path for logs (mitigated by mapping the same `OTEL_*` variables and a continuity check), correlation id via `LogContext` enricher, redaction via destructuring policies; Serilog restored in the allow-list |
| D-19 | ~~B-25 "Monitoring (application insights, dashboards)" without a dashboard UI by default~~ | [ADR 0012](adr/0012-observability-opentelemetry.md) section 6, [deployment 7.4](deployment.md#74-reading-telemetry-locally-and-dashboards) | **Decided by Anton 2026-12-06: add an opt-in local dashboard viewer profile** fed by the same collector (config only, ~+0.5 h on F-64), next to Datadog dashboards + monitors as code and the file-based `telemetry-report`. Viewer chosen: **Aspire dashboard** (OTLP-native, one ~100-200 MB container, logs + traces + metrics; Grafana LGTM rejected as ~1-1.5 GB and a second dashboard set); compose profile `viewer` with overlay `compose.viewer.yaml` and collector fragment `viewer.yaml`; option B `values-viewer.yaml` via `-Viewer`; UI on `127.0.0.1:18888` only (RR-13); the file exporter stays the default |
| D-20 | ~~Second deployment option: local Kubernetes with Terragrunt/Terraform IaC~~ | [ADR 0020](adr/0020-local-kubernetes-with-terragrunt.md), [deployment section 10](deployment.md#10-deployment-option-b-local-kubernetes-terragruntterraform) | **Decided by Anton 2026-12-06:** "Deployment: Let's add another deployment option with a locally running K8S cluster and Terragrunt/Terraform IaaC. It will live alongside with Docker Compose option and will let the reviewer decide which one to take." Outcome: option B = kind (NetworkPolicy enforced by kindnet) + Terragrunt 1.1 + OpenTofu + umbrella Helm chart; one command `pwsh scripts/k8s.ps1 up`; Compose stays option A and the default; same images, env names/values, DNS names; no application code change |
| D-21 | ~~Reference cloud target after D-20: keep **ECS Fargate** or switch to **EKS** (reusing option B's charts and Terragrunt modules)~~ | [ADR 0020](adr/0020-local-kubernetes-with-terragrunt.md) section 6, [ADR 0011](adr/0011-deployment-topology-and-cloud-target.md), [deployment 9.7](deployment.md#97-eks-variant-continuation-of-option-b---documentation-only) | **Decided by Anton 2026-12-06: keep ECS Fargate reference, EKS as variant.** Recommendation was: **Keep ECS Fargate** as the reference (~$265/month demo, no control plane or cluster upgrades, already costed) and document **EKS as a variant** (~$315/month) that continues option B. Switch only if Anton prefers one IaC path from laptop to cloud over cost and simplicity. Documentation only either way (D-06) |
| D-22 | ~~IaC binary under Terragrunt: **OpenTofu** or **Terraform**~~ | [ADR 0020](adr/0020-local-kubernetes-with-terragrunt.md) options 2 | **Decided by Anton 2026-12-06: OpenTofu.** Recommendation was: **OpenTofu** as the pinned, supported binary (MPL-2.0, Linux Foundation, client-side **state encryption** for the local state holding generated passwords, Terragrunt's default); modules stay Terraform-compatible (`TG_TF_PATH=terraform` works, plaintext state with a warning). Anton's wording "Terraform" is honoured by the compatible HCL |
| D-23 | ~~CI cadence of the `k8s-smoke` job (~10-15 min per run; free on public-repo hosted runners, cost = time)~~ | [deployment 10.9](deployment.md#109-ci-from-f-47-after-m5) | **Decided by Anton 2026-12-06: `k8s-smoke` on deploy-path PRs + nightly + manual.** Recommendation was: **Path-filtered PRs** (`deploy/k8s/**`, Dockerfiles, `compose.yaml`) **+ nightly + manual**; `iac-lint` on every PR touching `deploy/k8s/**`. Alternatives: every PR (slower feedback) or manual only (option B can rot) |
| D-24 | ~~Milestone and size of option B (new feature **F-47**)~~ | [ADR 0020](adr/0020-local-kubernetes-with-terragrunt.md) section 1 rule 6 and Consequences | **Decided by Anton 2026-12-06: deliver F-47 after M5** - **deviation** from the recommendation (M4). Compose is the only deployment path until then; the chart is built once for core + M5 services; M6/M7 services add their chart values + NetworkPolicy rules to their Definition of Done; the M4 review window shows option B only as design. Recommendation was: **M4, after F-40 and F-43**, core profile first; size **L (~3.5 h focused)**; each later service feature (F-50..F-53, F-64, F-68, F-71) adds its chart values + NetworkPolicy rules to its Definition of Done (~0.1-0.25 h each). Optional Envoy Gateway edge unit only as a stretch after M7. Alternative: deliver F-47 after M7 in one go (less re-work, but option B then shows only the final state and misses the M4 review window) |

## Follow-ups for the product owner

`docs/product/*` is not edited by the architecture team. Proposed wording changes
for the features plan, to be applied by `product-owner` (updated after G2,
2026-12-06; the product owner is aligning `docs/product/*` and `ROADMAP.md` in
parallel):

| Feature | Current wording | Proposed |
|---------|-----------------|----------|
| F-53 | "Booking calls it via the gateway" | "Booking calls it directly on the internal network; the gateway exposes `/api/prices/*` to the SPA" |
| F-52 | "`BookingConfirmed/Cancelled` events" | "`BookingCreated` / `BookingDatesChanged` / `BookingCancelled` events" (a booking is Confirmed at creation) |
| F-11 | "sub = guest id" | "`sub` = user id; Guest tokens carry a `guest_id` claim (UUIDv7)" |
| F-10 | Ids unspecified | "`Guests.Id`, `Bookings.Id` are UUIDv7 (ADR 0017); seed guests with fixed UUIDs matching the demo users" |
| F-14 | "cancelled or past booking -> 409/422" | "409 `booking_not_modifiable`" (422 is reserved for `Idempotency-Key` reuse) |
| F-55 | "(MediatR-style)" | "explicit command/query handlers (ADR 0003)" |
| F-68 | "data from the read models" | "data from the analytics-api read side, fed by booking events" |
| F-64 | "OpenTelemetry traces/metrics, Aspire dashboard or Grafana in compose"; title "Monitoring: OpenTelemetry + dashboard" | "OpenTelemetry traces, metrics and logs from every service via an OTel collector in compose, written as OTLP JSON files (14-day rotation); Datadog exporter supported but not configured (overlay + `DD_API_KEY`), with Datadog dashboards and monitors as code; file-based telemetry report; opt-in local Aspire dashboard viewer (`viewer` profile, ~+0.5 h)" (D-07 decided 2026-12-06; D-19 decided at G2) |
| F-42 | "Serilog JSON logs" | **Keep "Serilog"** (D-18 decided at G2 - Serilog kept); add "exported via `Serilog.Sinks.OpenTelemetry` when an OTLP endpoint is set; correlation id via `LogContext`; PII masked by destructuring policies". Correlation-id criteria unchanged |
| F-12, F-13, F-14, F-21 (D-09) | "check-in >= today" | "check-in >= today in the **hotel's** time zone (UI and API use the same rule); timestamps stored and returned in UTC, displayed in the hotel's time zone" |
| **New F-47** (D-20, D-24) | - | Add **F-47 "Local Kubernetes deployment with Terragrunt/OpenTofu (option B)"**, epic **E4**, MoSCoW Could (human-requested option, never blocks mandatory scope), size **L (~3.5-4 h, core + M5 services)**, traces B-01, B-24, S-08, lead team DevOps, scheduled **after M5** (Anton's G2 decision D-24 - not M4). Acceptance: **given** a clean clone with Docker, kind, kubectl, OpenTofu and Terragrunt **when** I run `pwsh scripts/k8s.ps1 up` **then** the core stack answers on `http://localhost:3000` with the same demo users as Compose; `-Profile full` serves `http://localhost:8080`; `pwsh scripts/k8s.ps1 down` removes the cluster; no image, env var name or application code differs from Compose; NetworkPolicy negative test and `iac-lint` pass in CI. Also: add F-47 to `roadmap.md` / `ROADMAP.md` and open GitHub issue `[F-47]`; add "chart values + NetworkPolicy rules for option B" to the Definition of Done of the features that land **after** F-47 (F-64, F-68, F-71 and any later service); F-50..F-53 are covered by F-47 itself |
| F-53, F-52 (D-15) | Typed HTTP clients unspecified | "Booking -> Pricing and notification-worker -> Booking `/internal/*` use Kiota-generated C# clients from provider-owned OpenAPI documents (`pricing-api.yaml`, `booking-internal.yaml`)" |
| F-30 | README setup instructions | Add a "Choose a deployment option" section: A Compose (default) vs B local Kubernetes, prerequisites and memory per option (deployment 10.10) |
| M5 plan (F-52) | 240 min for M5 assumed a messaging framework | Re-plan F-52 with ~+1-1.5 focused hours for the in-house outbox/inbox layer (D-01 outcome, [ADR 0006](adr/0006-async-messaging-with-outbox.md)) |
| UX mockups (`ux/README.md`) | Library-neutral wireframes; "44 px touch targets", "contrast >= 4.5:1", "Toast" | No conflict with Ant Design; `product-ux-specialist` to record the component mapping (Skeleton, Alert banner, `message` for toasts, two `DatePicker`s on phones / `RangePicker` from `md`) and that AntD's default primary `#1677ff` with white text is ~4.1:1, so the brand primary token must be darker (e.g. `#0958d9`, ~6.2:1) and `controlHeight` is set to 44 px ([ADR 0009](adr/0009-frontend-architecture.md)) |

## Architecture sign-off

**Gate G2 approved by Anton on 2026-12-06** (D-12). Every ADR 0003-0020 has
**Status: Accepted (G2, 2026-12-06)**; the Architecture Lead verdict and the G2
outcome per ADR are below. ADR changes after this point follow the ADR 0001
rule: only links, typos and status; anything else is a new, superseding ADR.

| ADR | Status | Architecture Lead verdict | G2 outcome / note |
|-----|--------|---------------------------|-------------------|
| 0001 | Accepted (process) | Endorsed | - |
| 0002 | Accepted (intent capture) | Endorsed | - |
| 0003 | Accepted (G2, 2026-12-06) | Endorsed | D-02 approved (no MediatR); `IClock` hotel-zone today noted (D-09) |
| 0004 | Accepted (G2, 2026-12-06) | Endorsed | D-10 approved (analytics-api M6, loyalty-api M7); east-west rule added |
| 0005 | Accepted (G2, 2026-12-06) | Endorsed | Links added |
| 0006 | Accepted (G2, 2026-12-06) | Endorsed with changes | D-01 (no MassTransit); `outbox_claim` routine (D-17); consumer `LogContext` (D-18); `Idempotency-Key` with the outbox in M5 (D-08) |
| 0007 | Accepted (G2, 2026-12-06) | Endorsed with changes | Append-only trigger and DB roles stated; retention linked to ADR 0015 |
| 0008 | Accepted (G2, 2026-12-06) | Endorsed with changes | D-05 fallback approved; **amended for D-15**: `PricingServiceClient` wraps a Kiota C# client, Kiota retry/redirect handlers off, provider-owned OpenAPI documents |
| 0009 | Accepted (G2, 2026-12-06) | Endorsed with changes | D-13 (Ant Design), D-15 SPA (Orval), D-14 nonce pre-approved, D-09 hotel time zone in the UI |
| 0010 | Accepted (G2, 2026-12-06) | Endorsed with changes | Analytics/loyalty routes, route allow-list, ADR 0016 policies, identity-header stripping, JWKS; logs via Serilog (D-18) |
| 0011 | Accepted (G2, 2026-12-06) | Endorsed with changes | D-06 documentation only; D-21 ECS reference + EKS variant; decision 4 amended for option B (D-20, after M5 per D-24); `viewer` profile (D-19) |
| 0012 | Accepted (G2, 2026-12-06) | Endorsed with changes (reviewed at the G2 amendment) | **Amended for D-18** (Serilog kept: logging options, consequences, second export path, `LogContext` enricher, destructuring-policy redaction) and **D-19** (Aspire dashboard `viewer` profile, `viewer.yaml` fragment, loopback-only) |
| 0013 | Accepted (G2, 2026-12-06) | Endorsed with changes | `PriceRulesChanged` deferred; supersedes the generation-counter assumption |
| 0014 | Accepted (G2, 2026-12-06) | Endorsed with changes | D-04 (403 kept); `/internal/*` service tokens, quote `guestId` rule, signing timeline |
| 0015 | Accepted (G2, 2026-12-06) | Endorsed with changes | Rule 2 amended (no PII in notification messages); RR-11/RR-14 accepted (D-11) |
| 0016 | Accepted (G2, 2026-12-06) | Endorsed with changes | D-14 nonce fallback pre-approved; viewer never routed |
| 0017 | Accepted (G2, 2026-12-06) | Endorsed | D-03 approved |
| 0018 | Accepted (G2, 2026-12-06) | Endorsed | D-17 recommendation approved (EF Core + grant matrix + `available_rooms` / `outbox_claim`, auto-prepare, compiled queries) |
| 0019 | Accepted (G2, 2026-12-06) | Endorsed (reviewed at the G2 amendment) | D-16; no change |
| 0020 | Accepted (G2, 2026-12-06) | Endorsed with changes (reviewed at the G2 amendment) | D-21 ECS + EKS variant, D-22 OpenTofu, D-23 cadence; **amended for D-24** (F-47 after M5, rule 6, timing trade-off); viewer switch `-Viewer` |

**Security re-confirmation done (2026-12-06, before the G2 merge):**
`arch-security-architect` re-confirmed item by item the threats and residual risks
added or changed by other architects (T-08, T-27, T-38..T-40, T-43, T-45, T-51..T-60,
RR-13..RR-17, the ADR 0016 browser-telemetry, forwarded-header and nonce edits, the
ADR 0012 viewer/Datadog changes) - 8 Confirmed, 18 Confirmed with change, 0 needing
Anton; no residual risk is worse than accepted under D-11
([threat model section 7](../security/threat-model.md#security-architect-re-confirmation-2026-12-06-before-g2-merge)).
The resulting controls are checked in the implementation reviews of F-10, F-42,
F-47, F-50, F-52 and F-64. Follow-up carried into Construction (not blocking):
`dba-tech-leader` confirms the in-cluster PostgreSQL StatefulSet + migrate hook Job
when F-47 starts.

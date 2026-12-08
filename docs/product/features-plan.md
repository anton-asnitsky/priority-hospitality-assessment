# Features plan

> **Owner:** `product-owner` - **Reviewed by:** `product-leader`, `dev-tech-leader`,
> `dba-tech-leader`, `security-tech-leader`, `product-ux-specialist`
> **AI-DLC:** Inception 2.3 Requirements Analysis, 2.4 User Stories, 2.7 Units Generation
> **Status:** Approved at gate **G2** by Anton on 2026-12-06 (Inception -> Construction;
> architecture decisions D-01..D-24 applied below - see [architecture README](../architecture/README.md#decisions-requiring-anton-at-g2))

Conventions: `F-xx` feature id (= GitHub issue `[F-xx]`), MoSCoW priority,
T-shirt size with a focused-hours estimate (AI-assisted; this is the
**Original Estimate** recorded on the GitHub Project and never changed after
work starts - re-estimates go in the issue), traced requirement ids
from [`requirements.md`](../assignment/requirements.md).

## Epics
| Epic | Goal | Milestone |
|------|------|-----------|
| E0 Foundation | Walking skeleton: solution, app, DB, CI | M0 |
| E1 Booking API | The Booking microservice and its data | M1 |
| E2 Guest web app | The three React pages | M2 |
| E3 Documentation & submission | Everything a reviewer needs | M3 |
| E4 Platform & quality | DevOps, security and test bonuses | M4 (F-47 in M6) |
| E5 Distributed architecture | Gateway, cache, notification & pricing services, messaging, event sourcing, CQRS | M5 |
| E6 Experience & compliance | RTL, filters, GDPR, perf, monitoring, real-time, PWA, analytics | M6 (F-65 in M7) |
| E7 Guest & business extensions | Preferences, loyalty, multi-property | M7 |

## Feature summary
| ID | Feature | Epic | MoSCoW | Size (h) | Traces | Lead team |
|----|---------|------|--------|----------|--------|-----------|
| F-01 | Solution scaffold (.NET Clean Architecture + Vite React TS) | E0 | Must | S (0.5) | R-01, R-26 | Dev |
| F-02 | CI baseline (build, test, lint, coverage artifact) | E0 | Must | S (0.25) | S-06, B-24 | DevOps |
| F-03 | Local PostgreSQL via docker-compose + config/.env.example | E0 | Must | XS (0.25) | R-02, S-08 | DevOps |
| F-10 | Data model, EF Core configuration, initial migration, seed | E1 | Must | M (0.5) | R-02, R-11..R-14, S-04 | DBA |
| F-11 | Mock JWT auth: token endpoint, demo users, auth middleware | E1 | Must | S (0.25) | R-04, A-05 | Security |
| F-12 | Room availability search | E1 | Must | S (0.25) | R-05, A-04 | Dev |
| F-13 | Create booking | E1 | Must | M (0.5) | R-06, A-02 | Dev |
| F-14 | Get and update booking | E1 | Must | S (0.25) | R-07, R-08 | Dev |
| F-15 | Cancel booking (soft delete) | E1 | Must | XS (0.1) | R-09 | Dev |
| F-16 | Guest booking history | E1 | Must | XS (0.15) | R-10 | Dev |
| F-17 | Validation & error handling (FluentValidation + ProblemDetails) | E1 | Must | S (0.25) | R-01, R-03 | Dev |
| F-18 | Audit logging (SaveChanges interceptor) | E1 | Must | S (0.25) | R-14 | DBA |
| F-20 | App shell: routing, layout, API client, demo login | E2 | Must | S (0.4) | R-26, R-23 | Dev |
| F-21 | `/search` page | E2 | Must | S (0.4) | R-20, R-24, R-25 | Dev |
| F-22 | `/booking/:id` view / edit / cancel | E2 | Must | S (0.4) | R-21, R-24, R-25 | Dev |
| F-23 | `/guest/:id` dashboard | E2 | Must | S (0.3) | R-22, R-25 | Dev |
| F-30 | README with setup instructions | E3 | Must | XS (0.15) | R-30, S-01 | Dev |
| F-31 | OpenAPI / Swagger documentation | E3 | Must | XS (0.15) | R-31, S-05 | Dev |
| F-32 | Architecture overview, diagram, ADRs | E3 | Must | S (0.25) | R-32, S-07 | Architecture |
| F-33 | Test coverage report | E3 | Must | XS (0.1) | S-06 | Dev (QA) |
| F-34 | Idempotent SQL migration scripts | E3 | Must | XS (0.05) | S-04 | DBA |
| F-40 | Full-stack Docker containerisation | E4 | Should | S (1) | B-01, S-08 | DevOps |
| F-41 | Health check endpoints (live / ready) | E4 | Should | XS (0.5) | B-04 | DevOps |
| F-42 | Structured logging with correlation IDs | E4 | Should | S (1) | B-05 | DevOps |
| F-43 | CI/CD: security scans, images to GHCR, release | E4 | Should | S (1) | B-24 | DevOps |
| F-44 | API integration & E2E test suites | E4 | Should | M (2) | B-19 | Dev (QA) |
| F-45 | Role-based access (Guest / Staff / Admin) | E4 | Should | S (1) | B-16 | Security |
| F-46 | Rate limiting on availability search | E4 | Should | XS (0.5) | B-18 | Security |
| F-47 | Local Kubernetes deployment with Terragrunt/OpenTofu (option B) | E4 | Could | L (3.5) | B-01, B-24, S-08 | DevOps |
| F-50 | API Gateway (YARP) | E5 | Could | S (1) | B-02 | DevOps |
| F-51 | Redis caching for availability | E5 | Could | S (1) | B-03 | Dev |
| F-52 | Notification service via RabbitMQ + mock SMTP | E5 | Could | M (2) | B-07, B-23 | Dev |
| F-53 | Pricing microservice (dynamic: occupancy / season) | E5 | Could | M (2) | B-06 | Dev |
| F-54 | Event-sourced audit trail (event store) | E5 | Could | M (2) | B-21 | DBA |
| F-55 | CQRS: separate read / write models | E5 | Could | M (2) | B-22 | Dev |
| F-60 | English + Hebrew with RTL | E6 | Could | M (2) | B-11 | Product (UX) |
| F-61 | Advanced search filters (room type, price range) | E6 | Could | S (1) | B-12 | Dev |
| F-62 | GDPR data export & erasure | E6 | Could | S (1) | B-17 | Security |
| F-63 | Load testing with documented results | E6 | Could | S (1) | B-20, S-09 | Dev (QA) |
| F-64 | Monitoring: OpenTelemetry + dashboard | E6 | Could | S (1) | B-25 | DevOps |
| F-65 | Demo video | E6 | Could | XS (0.5) | S-10 | Product |
| F-66 | Real-time booking status updates (WebSocket / SignalR) | E6 | Could | S (1) | B-13 | Dev |
| F-67 | PWA with offline capability | E6 | Could | M (2) | B-14 | Dev |
| F-68 | Analytics dashboard (booking trends, occupancy) | E6 | Could | M (2) | B-15 | Dev |
| F-70 | Guest preferences (room, dietary) | E7 | Could | S (1) | B-08 | Dev |
| F-71 | Loyalty program (points, tiers) | E7 | Could | M (2) | B-09 | Dev |
| F-72 | Multi-property support | E7 | Could | L (3) | B-10 | DBA |

Mandatory path (M0-M3) totals about **5.1 focused hours**, in line with the brief's
5-hour framing (3.5 h build + foundation and documentation).
**All 25 bonuses (B-01..B-25) are in scope** (decided 2026-12-06) and are delivered
after M3 as milestones M4-M7; every `B-xx` maps to at least one feature.

**F-47 placement (D-20, D-24):** option B is platform work, so it stays in epic
**E4 Platform & quality**, but Anton scheduled it **after M5** (D-24) so it deploys
the full distributed topology once instead of being re-worked per service; it is
therefore planned as the **first item of milestone M6** (after F-40, F-43 and all
of M5). It is a Could: Compose (option A) remains the default and the only path
any mandatory acceptance criterion depends on.

**Re-estimates after G2** (Original Estimates above are unchanged; the deltas are
recorded on the issues and reviewed in the milestone retros):

| Feature / milestone | Re-estimate | Reason |
|---------------------|-------------|--------|
| F-52 (M5) | +1-1.5 h (2 -> ~3-3.5 h); M5 240 -> ~300-330 min | D-01: no MassTransit; in-house outbox/inbox on `RabbitMQ.Client` ([ADR 0006](../architecture/adr/0006-async-messaging-with-outbox.md)) |
| F-64 (M6) | +0.5 h (1 -> 1.5 h) | D-19: opt-in local dashboard viewer profile fed by the same collector |
| F-64, F-68 (M6), F-71 (M7) | +0.1-0.25 h each | D-24: chart values + NetworkPolicy rules for option B in their Definition of Done (features delivered after F-47) |
| F-47 (M6, new) | 3.5 h (Original Estimate) | Includes chart values for the M5 services F-50..F-53 that already exist when it starts |

---

## E0 Foundation

### F-01 Solution scaffold
*As a developer, I want a layered solution and a React app skeleton so that every
feature lands in the right place.*
- **Given** a clean clone **when** I run `dotnet build` and `npm ci && npm run build` **then** both succeed with zero warnings.
- Projects: `Booking.Domain`, `Booking.Application`, `Booking.Infrastructure`, `Booking.Api`, `Booking.UnitTests`, `Booking.IntegrationTests`; `frontend/` (Vite React TS).
- Central package management, `.editorconfig`, analyzers, `Directory.Build.props` with warnings-as-errors.

### F-02 CI baseline
- **Given** a PR **when** it is opened **then** GitHub Actions restores, builds, tests backend and frontend and uploads a coverage artifact; the PR shows a required check.

### F-03 Local database
- **Given** Docker **when** I run `docker compose up db` **then** PostgreSQL 18 is reachable with credentials from `.env` (`.env.example` committed).

## E1 Booking API

### F-10 Data model & migrations
*As the DBA team, we want the minimal schema with integrity rules so that the
data can never become inconsistent.*
- Tables `Rooms`, `Guests`, `Bookings`, `AuditLog` with the brief's columns (additive extras allowed: `HotelId`, concurrency token, `Changes`, `CorrelationId`).
- Constraints: unique `RoomNumber`, unique `Email`, `CHECK (CheckOut > CheckIn)`, FK guest/room, exclusion constraint against overlapping non-cancelled bookings per room.
- Ids: `Guests.Id`, `Bookings.Id` are UUIDv7 ([ADR 0017](../architecture/adr/0017-public-identifiers-uuidv7.md), D-03); `Rooms.Id` stays an integer. Timestamps stored in UTC; stay dates are calendar dates (D-09).
- Seed: Grand Hotel rooms (4 Standard, 4 Deluxe, 4 Suite), demo guests with fixed UUIDs matching the demo users.
- **Given** an empty DB **when** migrations apply **then** schema + seed exist and `Down()` reverts cleanly.

### F-11 Mock JWT authentication
*As a guest, I sign in with a demo account so that my bookings are private.*
- `POST /api/auth/token` with demo credentials -> 200 + JWT (`sub` = user id, role claim; Guest tokens carry a `guest_id` claim (UUIDv7)); wrong credentials -> 401.
- All booking/guest endpoints require a valid bearer token (401 otherwise); availability search may be anonymous (decision: **anonymous**, to allow browsing before login).
- A guest calling `/api/guests/{otherId}/bookings` or another guest's booking -> 403 (IDOR protection; 403 kept over 404 per D-04).

### F-12 Room availability search
*As a guest, I want to see which rooms are free for my dates.*
- `GET /api/rooms/availability?checkin=2027-01-10&checkout=2027-01-13` -> 200 with rooms (id, number, type, nightly price 100, total for stay).
- Missing/invalid dates, `checkout <= checkin`, `checkin < today` ('today' evaluated in the hotel's time zone - configured for Hotel 1, D-09), stay > 30 nights -> 400 ProblemDetails with field errors.
- A room with a non-cancelled booking overlapping `[checkin, checkout)` is excluded; a booking ending on `checkin` does not block.

### F-13 Create booking
*As a guest, I want to book an available room so that my stay is confirmed.*
- `POST /api/bookings {roomId, checkIn, checkOut}` -> 201 + `Location` header, status `Confirmed`, `TotalAmount = nights x 100`; `guestId` comes from the token (staff may pass one - F-45).
- Unknown room -> 404; overlapping booking -> 409; invalid dates -> 400.
- **Given** two concurrent requests for the same room and dates **then** exactly one succeeds and the other gets 409.
- Writes an AuditLog `Created` entry.

### F-14 Get and update booking
- `GET /api/bookings/{id}` -> 200 for owner/staff, 404 unknown, 403 other guest.
- `PUT /api/bookings/{id} {roomId, checkIn, checkOut}` re-validates availability (excluding itself), recalculates total -> 200; cancelled or past booking -> 409 `booking_not_modifiable` (422 is reserved for `Idempotency-Key` reuse, M5); audit `Updated`.

### F-15 Cancel booking
- `DELETE /api/bookings/{id}` -> 204, status becomes `Cancelled`, room freed for those dates, audit `Cancelled`; already cancelled -> 204 (idempotent); unknown -> 404.

### F-16 Guest booking history
- `GET /api/guests/{id}/bookings` -> 200 list ordered by check-in desc (optional `status` filter, paging `page`/`pageSize`); unknown guest -> 404; other guest -> 403.

### F-17 Validation & error handling
- All errors are RFC 7807 ProblemDetails with `traceId`; validation errors are `ValidationProblemDetails` keyed by field; unhandled exceptions -> 500 without internals.

### F-18 Audit logging
- Every create / update / cancel writes `AuditLog(Action, EntityType, EntityId, UserId, Timestamp UTC)` in the same transaction; audit rows are never updated or deleted by the API.

## E2 Guest web app (UX detail in [`ux/`](ux/README.md))

### F-20 App shell
- React Router routes `/search`, `/booking/:id`, `/guest/:id`, `/login`; 404 page; protected routes redirect to `/login` and back.
- Typed API client generated from the OpenAPI contract with Orval (D-15); TanStack Query; Ant Design 6 components (D-13); global error toast for network failures.
- Dates shown in the hotel's time zone; the API stores UTC (D-09).

### F-21 `/search`
- Date-range form with validation mirroring the API (inline messages, submit disabled while invalid); loading skeleton; empty state "No rooms available for these dates"; results as cards (number, type, total price) with **Book** -> creates booking -> navigates to `/booking/:id`.

### F-22 `/booking/:id`
- Shows booking details and status; **Edit dates** form with validation and conflict (409) message; **Cancel booking** with confirmation; read-only when cancelled/past; loading and error states.

### F-23 `/guest/:id`
- Guest profile header + booking history (upcoming / past / cancelled tabs or badges), each linking to `/booking/:id`; empty state with CTA to search.

**Cross-cutting acceptance (R-23..R-25):** usable at 360 px; all forms validated
with visible errors; every data fetch shows a loading state; keyboard accessible.

## E3 Documentation & submission
- **F-30** README: prerequisites, `docker compose up`, local dev loop, demo users, test commands, links to docs; a "Choose a deployment option" section: A Compose (default) vs B local Kubernetes (completed by F-47), prerequisites and memory per option ([deployment 10.10](../architecture/deployment.md#1010-choosing-between-option-a-and-option-b-for-reviewers)).
- **F-31** Swagger UI at `/swagger`, every endpoint with status codes and examples; exported `docs/api/openapi.yaml`.
- **F-32** `docs/architecture/README.md` with C4 context + container diagrams (mermaid), request flow, key ADRs (DB choice, Clean Architecture, double-booking strategy, auth).
- **F-33** Coverage report generated in CI (ReportGenerator HTML + summary) and summarised in `docs/quality/coverage.md`.
- **F-34** `db/scripts/booking.sql` idempotent script generated from migrations.

## E4-E7 Bonuses
Each bonus issue carries headline acceptance criteria, refined when its milestone starts
(AI-DLC runs it as a separate intent - `infra`, `feature` or `security-patch`
scope). Headline criteria:
- **F-40** `docker compose up` starts db, api, frontend (+ later gateway/redis/rabbitmq/mailpit) with healthchecks; non-root images.
- **F-41** `/health/live`, `/health/ready` (DB check) used by compose healthchecks.
- **F-42** Serilog structured JSON logs (D-18: Serilog kept), exported to OpenTelemetry via `Serilog.Sinks.OpenTelemetry` when the collector is configured; `X-Correlation-ID` accepted/generated, returned and logged on every line; stored on AuditLog.
- **F-43** CodeQL, dependency review, gitleaks, Trivy; images pushed to GHCR on `v*` tags; GitHub Release with coverage report.
- **F-44** All six endpoints covered by integration tests (happy + negative), concurrency test, Playwright E2E for 3 journeys.
- **F-45** Policies Guest/Staff/Admin; staff can view/edit any booking; admin can read audit log.
- **F-46** Availability search limited (e.g. 30 req/min per IP) -> 429 + `Retry-After`.
- **F-47** (M6, after M5 per D-24; [ADR 0020](../architecture/adr/0020-local-kubernetes-with-terragrunt.md)) Deployment option B: kind + Terragrunt + OpenTofu + umbrella Helm chart, alongside Compose (option A, default).
  - **Given** a clean clone with Docker, PowerShell 7, kind, kubectl, OpenTofu and Terragrunt **when** I run `pwsh scripts/k8s.ps1 up` **then** the core stack answers on `http://localhost:3000` with the same demo users as Compose.
  - **Given** the cluster tooling **when** I run `pwsh scripts/k8s.ps1 up -Profile full` **then** the full stack (gateway, pricing, notification, cache, messaging) answers on `http://localhost:8080`; `pwsh scripts/k8s.ps1 down` removes the cluster.
  - No image, env var name/value, DNS name or application code differs from Compose; secrets are generated at apply time, IaC state is encrypted and git-ignored.
  - **Given** default-deny NetworkPolicies **when** the CI negative connectivity test runs **then** blocked paths fail; `iac-lint` (fmt/validate, `helm lint`, kubeconform) passes on PRs touching `deploy/k8s/**`; `k8s-smoke` runs path-filtered + nightly (D-23).
  - README "Choose a deployment option" section completed (A vs B, prerequisites, memory).
- **F-50** YARP gateway as the single entry point; routes, CORS, rate limiting at the edge.
- **F-51** Availability results cached in Redis (short TTL), invalidated on booking changes.
- **F-52** `BookingCreated` / `BookingDatesChanged` / `BookingCancelled` events (a booking is Confirmed at creation) over RabbitMQ to a Notification service that emails via Mailpit; in-house transactional outbox/inbox on `RabbitMQ.Client`, no MassTransit (D-01, [ADR 0006](../architecture/adr/0006-async-messaging-with-outbox.md)); events documented in AsyncAPI (D-16); `Idempotency-Key` on `POST /api/bookings` enforced (D-08); no PII in messages.
- **F-60** i18next EN/HE, language switch, `dir="rtl"`, logical CSS.
- **F-61** Filter by room type and price range (client + API query params).
- **F-62** `GET /api/guests/{id}/export` (JSON), `DELETE /api/guests/{id}` anonymises PII, keeps bookings/audit.
- **F-63** k6 scenarios + results in `docs/quality/performance.md`.
- **F-64** OpenTelemetry traces, metrics and logs from every service via an OTel collector in compose, written as OTLP JSON files (14-day rotation); Datadog exporter supported but not configured (overlay + `DD_API_KEY`), with Datadog dashboards and monitors as code; file-based telemetry report; opt-in local dashboard viewer profile fed by the same collector (D-07, D-19). Definition of Done adds option B chart values + NetworkPolicy rules (F-47).
- **F-53** Pricing service owns the rate: `GET /api/prices/quote?roomType&checkin&checkout` returns a per-night breakdown; default $100/night (A-02), opt-in rules for season and occupancy (e.g. +20 % above 80 % occupancy); Booking calls it directly on the internal network (Kiota C# client, D-15) with a timeout + fallback to the static $100 rate flagged `PriceSource = Fallback` and metered (D-05); the gateway exposes `/api/prices/*` to the SPA.
- **F-54** Booking changes stored as domain events (`BookingCreated`, `BookingDatesChanged`, `BookingCancelled`) in an append-only event store table; AuditLog is a projection of the stream; a booking's history can be replayed.
- **F-55** Commands go through the write model (EF Core aggregates); queries (availability, guest history, analytics) read from denormalised read models updated by projections; explicit command/query handlers, no MediatR (D-02, [ADR 0003](../architecture/adr/0003-clean-architecture-in-services.md)).
- **F-65** (M7, last task) 3-5 minute walkthrough video linked from README.
- **F-66** SignalR hub pushes booking status changes; `/booking/:id` and `/guest/:id` update live without refresh; reconnect handled; authorised per guest.
- **F-67** Installable PWA (manifest, service worker); app shell and last-viewed bookings available offline; clear offline banner; mutations disabled offline.
- **F-68** Staff/Admin dashboard: occupancy % per day, bookings and cancellations over time, revenue by room type; date-range filter; data from the analytics-api read side (separate container, D-10), fed by booking events. DoD adds option B chart values + NetworkPolicy rules (F-47).
- **F-70** Guests save room preferences (type, floor, bed) and dietary restrictions; preferences shown to staff on the booking and pre-fill search filters.
- **F-71** Points earned per paid night (e.g. 10 pts / $1), tiers Silver/Gold/Platinum with benefits (e.g. late checkout flag, discount via Pricing); points ledger with audit; reversal on cancellation; served by a separate `loyalty-api` (D-10). DoD adds option B chart values + NetworkPolicy rules (F-47).
- **F-72** `Hotels` table and `HotelId` on rooms/bookings; hotel selector in search; all endpoints accept an optional `hotelId` defaulting to 1 ("Grand Hotel") so mandatory behaviour is unchanged; seed a second hotel.

## Units of work & dependency order (for Construction)
```mermaid
flowchart LR
  F01[F-01 Scaffold] --> F03[F-03 DB] --> F10[F-10 Data model]
  F01 --> F02[F-02 CI]
  F10 --> F11[F-11 Auth] --> F12[F-12 Availability]
  F17[F-17 Errors] --> F12
  F12 --> F13[F-13 Create] --> F14[F-14 Get/Update] --> F15[F-15 Cancel]
  F13 --> F16[F-16 History]
  F10 --> F18[F-18 Audit] --> F13
  F01 --> F20[F-20 App shell]
  F20 --> F21[F-21 Search] & F22[F-22 Booking] & F23[F-23 Guest]
  F12 --> F21
  F14 --> F22
  F16 --> F23
  F23 --> F30[F-30..F-34 Docs]
```

Bonus ordering note: F-47 (option B) depends on the Compose images and CI and on
the M5 services it deploys.
```mermaid
flowchart LR
  F40[F-40 Docker] & F43[F-43 CI/CD] --> F47[F-47 Local K8s]
  M5[M5 F-50..F-55] --> F47
  F47 --> F64[F-64 Monitoring] & F68[F-68 Analytics] & F71[F-71 Loyalty]
```

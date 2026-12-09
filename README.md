# Priority Hospitality - Hotel Booking Platform

[![CI](https://github.com/anton-asnitsky/priority-hospitality-assessment/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/anton-asnitsky/priority-hospitality-assessment/actions/workflows/ci.yml)

Take-home assessment for Priority Hospitality (Team Leader position): a hotel booking platform with a
**.NET 10 / EF Core Booking microservice** and a **React 19** frontend, planned and delivered with the
**AWS AI-Driven Development Life Cycle (AI-DLC)** by agent-based teams.

> **Status:** every mandatory requirement, every item of the submission checklist and **all 25 bonuses** are
> delivered, including the optional demo video. Live status: [ROADMAP.md](ROADMAP.md).

**▶ [Demo video](docs/demo/README.md)** (6 min, [demo.mp4](docs/demo/demo.mp4)): every mandatory requirement and all
25 bonuses on the running stack, in seven chapters with a timestamp for each requirement.

<a href="docs/demo/README.md"><img src="docs/demo/poster.jpg" alt="Demo video: Hotel Booking Platform walkthrough" width="560"></a>

**Contents:**
[1. Assessment alignment](#1-how-the-submission-meets-the-assessment) ·
[2. Quick start](#2-quick-start) ·
[3. Feature tour](#3-feature-tour) ·
[4. Deployment options](#4-deployment-options) ·
[5. Tests and quality](#5-tests-and-quality) ·
[6. API](#6-api-at-a-glance) ·
[7. Frontend](#7-frontend-pages) ·
[8. Architecture and documentation](#8-architecture-and-documentation) ·
[9. How the work was run](#9-how-the-work-was-planned-and-run) ·
[10. CI/CD](#10-continuous-integration-and-releases) ·
[11. Developer reference](#11-developer-reference)

---

## 1. How the submission meets the assessment

The brief asks for a focused booking platform that shows **microservices architecture, clean code and full-stack
integration**, and says that **code quality and architectural decisions count more than feature completeness**. The
brief is restated as traceable IDs in [docs/assignment/requirements.md](docs/assignment/requirements.md): `R-xx`
mandatory, `S-xx` submission checklist, `B-xx` bonus, `A-xx` fixed assumptions. Every feature (`F-xx`), issue, PR
and test points back to one of them.

### 1.1 Evaluation emphasis

| The brief values | How this submission shows it | Evidence |
|------------------|------------------------------|----------|
| Architectural decisions | 20 ADRs and 24 recorded decisions (D-01..D-24), approved at gate G2 before any code; the system grows from one service to five services behind a gateway without rewrites | [Architecture overview](docs/architecture/README.md), [ADRs](docs/architecture/adr) |
| Microservices architecture | booking-api, pricing-api, notification-worker, analytics-api and loyalty-api, each with its own database, talking through versioned events (RabbitMQ, transactional outbox) and published APIs behind a YARP gateway | [Services](docs/architecture/services.md), [AsyncAPI](docs/api/asyncapi.yaml) |
| Clean code | Clean Architecture per service with the dependency rule enforced by architecture tests, warnings as errors, `dotnet format` and ESLint gates, strict TypeScript | [ADR 0003](docs/architecture/adr/0003-clean-architecture-in-services.md) |
| Full-stack integration | One OpenAPI contract drives the API and the generated frontend client; CI fails if routes, contract or client drift. Playwright journeys run against the real stack on every PR | [OpenAPI](docs/api/openapi.yaml), [test suites](docs/quality/test-suites.md) |
| Correctness | Double booking is impossible at the database level (exclusion constraint): 50 concurrent requests for one room give exactly one 201 | [ADR 0005](docs/architecture/adr/0005-double-booking-prevention.md), [load test](docs/quality/performance.md) |

### 1.2 Mandatory requirements (R-01..R-32)

| Requirement | Delivered by | Where to see it |
|-------------|--------------|-----------------|
| R-01..R-04 RESTful API, EF Core with PostgreSQL, validation and errors, authentication middleware | F-10, F-11, F-17 | RFC 9457 Problem Details with stable codes ([errors](#errors-and-validation)), JWT bearer with deny-by-default policies |
| R-05..R-10 the six required endpoints | F-12..F-16 | [API at a glance](#6-api-at-a-glance), Swagger UI |
| R-11..R-14 Rooms, Guests, Bookings, AuditLog schema | F-10, F-18 | [Data model](docs/architecture/data-model.md); audit row written in the same transaction as the change |
| R-20..R-22 `/search`, `/booking/:id`, `/guest/:id` | F-21, F-22, F-23 | [Frontend pages](#7-frontend-pages) |
| R-23..R-26 mobile-first, form validation, loading states, React Router | F-20..F-23 | Usable at 360 px, inline validation everywhere, skeleton/empty/error states |
| R-30..R-32 README, Swagger/OpenAPI, architecture explanation | F-30, F-31, F-32 | This file, `/swagger`, [architecture overview](docs/architecture/README.md) |

### 1.3 Submission checklist (S-01..S-10)

| Item | Where |
|------|-------|
| S-01 README with clear setup instructions | [Quick start](#2-quick-start) (one command, Docker only) |
| S-02 Working backend API | `docker compose up -d --build --wait`, then <http://localhost:5080/health/ready> |
| S-03 Functional React frontend | <http://localhost:3000> |
| S-04 Database migration scripts | EF Core migrations in `src/Booking.Infrastructure/Persistence/Migrations`, idempotent SQL in [`db/scripts/booking.sql`](db/scripts/booking.sql) |
| S-05 API documentation (Swagger) | [`docs/api/openapi.yaml`](docs/api/openapi.yaml), Swagger UI at `/swagger` |
| S-06 Test coverage report | [docs/quality/coverage.md](docs/quality/coverage.md) (Domain 97.1 %, Application 96.8 %, frontend 95.7 % lines), HTML report in CI artifacts and every GitHub Release |
| S-07 Architecture diagram | C4 diagrams in [docs/architecture/README.md](docs/architecture/README.md) |
| S-08 *(optional)* Docker setup | [compose.yaml](compose.yaml), plus a local Kubernetes option ([section 4](#4-deployment-options)) |
| S-09 *(optional)* Performance benchmarks | [docs/quality/performance.md](docs/quality/performance.md) (k6) |
| S-10 *(optional)* Demo video | [docs/demo](docs/demo/README.md): a 6-minute walkthrough of every requirement and bonus, recorded last (F-65) by a script ([tools/demo](tools/demo/README.md)) so it can be recorded again |

### 1.4 Bonuses (all 25)

Bonuses run in **full mode** (`--env-file deploy/full.env`, [section 2](#2-quick-start)) unless marked *core*.
Each one is an addition behind a port, a new event subscriber or a compose profile, so the mandatory behaviour does
not change when it is off.

| Category | Bonus | Feature | How to see it |
|----------|-------|---------|---------------|
| Architecture & DevOps | B-01 Docker + docker-compose | F-40 | *core*: `docker compose up`; non-root, read-only containers |
| | B-02 API gateway | F-50 | YARP at <http://localhost:8080>, [ADR 0010](docs/architecture/adr/0010-api-gateway-yarp.md) |
| | B-03 Redis cache for availability | F-51 | [Availability cache](#availability-cache-f-51-b-03) |
| | B-04 Health checks | F-41 | *core*: `/health/live`, `/health/ready` |
| | B-05 Structured logs with correlation IDs | F-42 | *core*: [Logs and correlation IDs](#logs-and-correlation-ids) |
| Business logic | B-06 Pricing microservice | F-53 | [Dynamic pricing](#dynamic-pricing-f-53-b-06) |
| | B-07 Notification service (mock SMTP) | F-52 | [E-mail notifications](#e-mail-notifications-f-52-b-07), Mailpit at <http://localhost:8025> |
| | B-08 Guest preferences | F-70 | *core*: [Guest preferences](#guest-preferences-f-70-b-08) |
| | B-09 Loyalty program | F-71 | [Loyalty points](#loyalty-points-f-71-b-09) |
| | B-10 Multi-property | F-72 | *core*: [Hotels](#hotels-f-72-b-10) |
| UX & localisation | B-11 English + Hebrew with RTL | F-60 | *core*: language button in the header |
| | B-12 Advanced search | F-61 | *core*: room type and price filters on `/search` |
| | B-13 Real-time updates | F-66 | *core*: [Real-time updates](#real-time-updates-f-66-b-13) |
| | B-14 PWA with offline capability | F-67 | *core*: [Offline](#offline-f-67-b-14) |
| | B-15 Analytics dashboard | F-68 | [Analytics dashboard](#analytics-dashboard-f-68-b-15) |
| Security & quality | B-16 Role-based access | F-45 | *core*: Guest / Staff / Admin, [demo users](#demo-users) |
| | B-17 GDPR export and erasure | F-62 | *core*: "Your data" on `/guest/:id` |
| | B-18 Rate limiting | F-46 | *core*: [Room availability](#room-availability) |
| | B-19 Integration and E2E tests | F-44 | [Tests and quality](#5-tests-and-quality) |
| | B-20 Load testing with results | F-63 | [docs/quality/performance.md](docs/quality/performance.md) |
| Advanced technical | B-21 Event sourcing | F-54 | *core*: [Event store and CQRS](#event-store-and-cqrs-f-54-f-55-b-21-b-22) |
| | B-22 CQRS | F-55 | *core*: [Event store and CQRS](#event-store-and-cqrs-f-54-f-55-b-21-b-22) |
| | B-23 Message queue | F-52 | [Integration events](#integration-events-f-52-b-23) |
| | B-24 CI/CD with deployment | F-43, F-47 | [CI/CD](#10-continuous-integration-and-releases), images on GHCR, local Kubernetes |
| | B-25 Monitoring | F-64 | [Monitoring](#monitoring-f-64-b-25) |

### 1.5 Fixed assumptions, kept

| Assumption | Kept as |
|------------|---------|
| A-01 single hotel, id 1 "Grand Hotel" | The default: every endpoint uses hotel 1 when no `hotelId` is given, so multi-property (B-10) adds a second hotel without changing the mandatory behaviour |
| A-02 $100 per night | The default: every pricing rule (B-06) is off until switched on, and booking falls back to $100 if pricing-api is down |
| A-03 Standard, Deluxe, Suite | 12 Grand Hotel rooms: 101-104 Standard, 201-204 Deluxe, 301-304 Suite |
| A-04 available if not booked for any requested night | A PostgreSQL exclusion constraint on the booked nights |
| A-05 mock JWT with hard-coded users | Five demo users with public passwords, ES256 tokens ([demo users](#demo-users)) |

### 1.6 The Team Leader view: SDLC, planning, task management, DevOps

| Area | What was done | Where |
|------|---------------|-------|
| SDLC | AWS AI-DLC: Ideation -> Inception -> Construction -> Operation, with human approval gates (G0-G2 approved, G4 submission) | [docs/aidlc/README.md](docs/aidlc/README.md) |
| Team structure | Agent teams (Product, Architecture, Development, DevOps, DBA, Security) with a routing table, RACI and a Definition of Done; security, DBA and UX reviews gate PRs | [docs/teams/README.md](docs/teams/README.md), [.claude/agents/](.claude/agents) |
| Planning | Vision, features plan with Given/When/Then criteria, milestones M0-M7 (mandatory M0-M3 first), the brief's "Hour X" time management strategy filled in | [vision](docs/product/vision.md), [features plan](docs/product/features-plan.md), [roadmap](docs/product/roadmap.md#time-management-strategy) |
| Task management | One GitHub issue per feature, `feature/F-xx-*` branch, PR with `Closes #n`, squash merge; estimate vs actual hours per feature on the project board | [ROADMAP.md](ROADMAP.md), [project board](https://github.com/users/anton-asnitsky/projects/3), [milestones](https://github.com/anton-asnitsky/priority-hospitality-assessment/milestones) |
| Decisions and risk | Decision log (D-xx) and residual risks (RR-xx) accepted explicitly by the human lead | [project memory](aidlc/spaces/default/memory/project.md), [threat model](docs/security/threat-model.md) |
| DevOps | CI with one required check, security scanning (gitleaks, Trivy, CodeQL, dependency review), signed multi-arch releases to GHCR, Compose and local Kubernetes (Terragrunt + OpenTofu + Helm) | [section 10](#10-continuous-integration-and-releases), [deployment view](docs/architecture/deployment.md) |
| Quality | Coverage gates, contract lint, E2E with accessibility checks, load tests with a performance budget | [section 5](#5-tests-and-quality) |

---

## 2. Quick start

**Prerequisites:** Docker with Compose v2.20+ (Docker Desktop, or Docker Engine on Linux). Nothing else.

```bash
git clone https://github.com/anton-asnitsky/priority-hospitality-assessment.git
cd priority-hospitality-assessment

# Core mode: the mandatory scope plus the core bonuses (about 3-5 minutes the first time)
docker compose up -d --build --wait                              # -> http://localhost:3000

# Full mode: every bonus, behind the API gateway (run one mode at a time)
docker compose --env-file deploy/full.env up -d --build --wait   # -> http://localhost:8080

# Stop everything and delete the data (any mode)
docker compose --profile "*" down -v
```

Open the app, search for dates, and sign in as **`guest1` / `guest1-demo`** to book, then change or cancel the
booking. In full mode, read the confirmation e-mail at <http://localhost:8025>.

### Demo users

Mock authentication (A-05, ADR 0014). These passwords are public on purpose.

| Username | Password | Role | Sees |
|----------|----------|------|------|
| `guest1` | `guest1-demo` | Guest | Their own bookings (Avery Demo, `0193f1c2-8d4e-7b3a-9f10-2c4d6e8fa1b3`) |
| `guest2` | `guest2-demo` | Guest | Their own bookings (Jordan Demo, `0193f1c2-9a7b-7c3d-8e5f-6a7b8c9d0e1f`) |
| `staff` | `staff-demo` | Staff (Grand Hotel, `hotel_ids` `["1"]`) | The Grand Hotel's bookings, analytics |
| `staff2` | `staff2-demo` | Staff (Red Sea Resort, `hotel_ids` `["2"]`) | The Red Sea Resort's bookings, analytics |
| `admin` | `admin-demo` | Admin | Every booking, the audit log, loyalty adjustments |

### What runs

| Container | What it does | Reach it at |
|-----------|--------------|-------------|
| `db` | PostgreSQL 18 with least-privilege roles | `127.0.0.1:5432` |
| `migrate` | Applies `db/scripts/booking.sql` (schema, two hotels with 20 rooms, demo guests) as `booking_migrator`, then exits | - |
| `booking-api` | The Booking API (.NET 10, non-root, read-only file system), as `booking_app` | <http://localhost:5080/health/ready> |
| `frontend` | The React app on unprivileged nginx; proxies `/api` to `booking-api` (to `gateway` in full mode) | <http://localhost:3000> |
| `gateway` | Full mode: YARP edge gateway, the single entry point | <http://localhost:8080> |
| `redis` | Full mode (or `--profile cache` with `REDIS_HOST=redis`): availability cache, internal only | - |
| `rabbitmq` | Full mode (or `--profile messaging`): message broker, vhost `/hotel`, one user per service; AMQP internal only | <http://localhost:15672> (`admin` / `dev-only-rabbitmq-admin`) |
| `notification-worker`, `mailpit` | Full mode: e-mail notifications to a mock SMTP server | <http://localhost:8025> |
| `pricing-api`, `analytics-api`, `loyalty-api` | Full mode: one service and one database each, created and migrated by their own one-shot `*-db-init` and `*-migrate` services | through the gateway |
| OpenTelemetry collector | Full mode: traces, metrics and logs to `observability/data/` | - |

Every port is bound to `127.0.0.1`, and every credential is a dev-only default from [`.env.example`](.env.example):
copy it to `.env` to change them. With your own `.env`, start full mode with
`--env-file .env --env-file deploy/full.env`, because `--env-file` replaces the default `.env`.
The containers run with Production settings. To try the API in Swagger UI, start with
`SWAGGER_UI=true docker compose up -d --build --wait` (or set `SWAGGER_UI=true` in `.env`), open
<http://localhost:5080/swagger> and **Authorize** with a token from `POST /api/auth/token`.

`docker compose --profile "*" down -v` stops the services of every mode and profile, removes the networks and deletes
the data. A plain `docker compose down` stops only the active profiles and leaves e.g. `gateway` and `redis`
running. `sh scripts/compose-smoke.sh` checks a running stack end to end (CI runs it on every PR).

---

## 3. Feature tour

Each feature lists the smoke script that checks it on a running stack; CI runs them all.

### Core mode

#### Hotels (F-72, B-10)

Two hotels are seeded: the Grand Hotel (id 1, rooms 1-12) and the Red Sea Resort (id 2, rooms 13-20: 3 Standard,
3 Deluxe, 2 Suite). `GET /api/hotels` lists them; search and booking take an optional `hotelId` and use the Grand
Hotel when it is absent, so clients that never name a hotel behave as before. The search page has a hotel selector,
and Staff see only the bookings of their own hotels.
`curl "http://localhost:3000/api/rooms/availability?hotelId=2&checkin=2027-03-01&checkout=2027-03-03"`

#### Guest preferences (F-70, B-08)

`/guest/:id/preferences` saves a room type, floor and bed preference and dietary restrictions from 8 codes (only
with explicit consent). Staff see them on a booking with a current or recent stay, and the search page pre-fills the
room filter from them. Preferences are part of the GDPR export and are deleted on erasure.

#### Real-time updates (F-66, B-13)

`/booking/:id` and `/guest/:id` update live when a booking changes elsewhere (SignalR hub `/hubs/bookings`,
WebSockets only, groups taken from the token, closed when the token expires).

#### Offline (F-67, B-14)

The app is an installable PWA (browser menu: *Install*). After a guest has opened their bookings, they stay readable
offline on that device: read-only, with a banner. After a reload offline (which ends the in-memory session) only
bookings saved in the last 24 hours are shown; nothing is kept longer than 7 days. Changes, sign-in and search need a
connection. Signing out removes the saved bookings (so does **Remove saved bookings** in the offline banner). Staff
and admin pages are never saved. The service worker runs in the built image only (`docker compose up`), not in
`npm run dev`.

#### Event store and CQRS (F-54, F-55, B-21, B-22)

Every booking change is appended to the append-only `BookingEvents` table in the same transaction (the database
refuses UPDATE and DELETE); the AuditLog is projected from the stored events. Availability and guest history read
from separate read models (`read.RoomNightOccupancy`, `read.GuestBookingHistory`) updated in the same transaction,
and `projections verify|rebuild` replays the event store. Design: [ADR 0007](docs/architecture/adr/0007-event-sourced-audit-and-cqrs.md).

### Full mode (`--env-file deploy/full.env`)

#### API gateway (F-50, B-02)

The gateway (YARP, .NET 10, [ADR 0010](docs/architecture/adr/0010-api-gateway-yarp.md)) is the single entry point at
<http://localhost:8080>: `/api/**` goes to the services, everything else to the frontend, and `/internal`,
`/.well-known`, `/health/*` detail, `/metrics` and `/swagger` are never routed (404). It checks the bearer token
before booking-api sees the request (authentication only; roles and ownership stay in the services), validating it
against booking-api's public key (JWKS) with no secret of its own. It applies the ADR 0016 limits (search 30/min per
IP, sign-in 5/min per IP, 300 requests/min per IP and 100 concurrent overall), strips client-sent identity and
tracing headers, sets the security headers where the upstream did not, and passes one `X-Correlation-ID` through.
Port 3000 still works and sends its `/api` calls through the gateway too. `GATEWAY_CORS_ORIGIN` opens CORS for one
development origin (e.g. Vite at `http://localhost:5173`); otherwise there is none. `sh scripts/gateway-smoke.sh`.

#### Availability cache (F-51, B-03)

With `REDIS_HOST=redis` ([ADR 0013](docs/architecture/adr/0013-availability-caching-redis.md)) availability results
are cached for 60 s in Redis (10 s in each booking-api's memory), and a booking, change or cancellation refreshes the
months it touches at once on every instance. Only the anonymous search result is cached; bookings always check the
database. Without Redis (core mode) the cache lives in booking-api's memory. If Redis goes down, searches read the
database and `/health/ready` reports `Degraded`. `sh scripts/cache-smoke.sh`.

#### Integration events (F-52, B-23)

With `RABBITMQ_HOST=rabbitmq` ([ADR 0006](docs/architecture/adr/0006-async-messaging-with-outbox.md)), booking-api
writes every booking create, change and cancellation as an event into an outbox table in the same transaction, and
relays it to the `booking.events` exchange with publisher confirms (`booking-created.v1`, `booking-dates-changed.v1`,
`booking-cancelled.v1`, [AsyncAPI](docs/api/asyncapi.yaml)). Events carry ids, dates and amounts, never names or
e-mail addresses. If RabbitMQ is down, bookings still succeed, readiness reports `Degraded`, and the events are sent
when it is back.

#### E-mail notifications (F-52, B-07)

For every booking, change and cancellation, `notification-worker` e-mails the guest in English and Hebrew: open
<http://localhost:8025> (Mailpit) to read the mail. The worker has its own database (`notification`), reads the
guest's e-mail address from booking-api's internal API with a short-lived service token only when it sends, and never
stores it. A failing send is retried in-process, then after 10 s, 1 min and 5 min, then parked in the
`notification.dead-letter` queue (RabbitMQ UI at <http://localhost:15672>). Duplicates are ignored (inbox by event
id). `sh scripts/messaging-smoke.sh` checks the whole path, including a broker outage.

#### Dynamic pricing (F-53, B-06)

`pricing-api` has its own database (`pricing`).
`GET http://localhost:8080/api/prices/quote?roomType=Suite&checkin=2027-07-01&checkout=2027-07-03` (anonymous,
60/min) returns a per-night breakdown. Every night is $100 until you switch a rule on in `.env`:
`PRICING_SUMMER_SEASON=true` (+25 % in July and August), `PRICING_HOLIDAY_SEASON=true` (+30 % from 20 December to
5 January) or `PRICING_OCCUPANCY_RULE=true` (+20 % on nights when more than 80 % of that room type is booked;
pricing-api follows bookings from the broker and loads the room inventory from booking-api). Rules add up, never
compound. A loyalty member's booking also gets their tier discount: Silver -2 %, Gold -5 %, Platinum -10 %
(`appliedRules` `loyalty:{tier}`). Search shows the public price; the booking is charged the member price, which
booking-api asks for with its own short-lived token, so the anonymous quote route never reveals a guest's tier.
booking-api prices search results, new bookings and changes through pricing-api (`PRICING_URL`); each booking records
`PriceSource` (`Static`, `PricingService` or `Fallback`). If pricing-api is down or slow (1 s budget, 2 retries,
circuit breaker), bookings still succeed at $100/night flagged `Fallback` and counted in `pricing_fallback_total`.
`sh scripts/pricing-smoke.sh` books all Suites for a night and checks the surcharge.

#### Loyalty points (F-71, B-09)

`loyalty-api` has its own database (`loyalty`). Every booking earns 10 points per $1, pending until the check-out day
and posted from then on; a change of dates adjusts them and a cancellation takes them back. Tiers: Silver from 5,000
points, Gold from 10,000, Platinum from 25,000, with a discount and (Gold and up) late checkout; a promotion sends an
e-mail (Mailpit). Sign in as `guest1` / `guest1-demo` and open **Loyalty points** on your bookings page; Staff can open
any guest's page, and an Admin can credit or debit points through the API with a reason code.
`sh scripts/loyalty-smoke.sh`. In core mode the page says the service is not running.

#### Analytics dashboard (F-68, B-15)

`analytics-api` has its own database (`analytics`). Sign in at <http://localhost:8080> as `staff` / `staff-demo` or
`admin` / `admin-demo` and open **Analytics**: occupancy % per day, bookings and cancellations per day, and revenue by
room type for a date range (kept in the URL). analytics-api follows booking events from the broker and loads the room
inventory from booking-api, so it counts bookings made after it started; seed data is not replayed yet. Guests get
403. `sh scripts/analytics-smoke.sh`. In core mode the page says the service is not running.

#### Monitoring (F-64, B-25)

An OpenTelemetry collector receives traces, metrics and logs from every service and writes them as OTLP JSON lines to
`observability/data/{traces,metrics,logs}.jsonl` (rotated, 14 days; on Linux set
`OTELCOL_USER="$(id -u):$(id -g)"` first). One trace follows a booking from the gateway through booking-api, the
outbox and RabbitMQ to the e-mail worker. `pwsh scripts/telemetry-report.ps1` turns the files into a Markdown report
(RED per route, dependencies, business counts). Optional: a live viewer on <http://127.0.0.1:18888>
(`-f deploy/observability/compose.viewer.yaml --profile full --profile viewer`) and Datadog
(`-f deploy/observability/compose.datadog.yaml` with `DD_API_KEY`), both without code changes. Core stack plus
telemetry only: `--env-file deploy/observability.env`. Details and `jq` recipes:
[docs/quality/observability.md](docs/quality/observability.md).

---

## 4. Deployment options

Both options run the same images with the same settings and serve the same URLs and demo users. Run one at a time:
both use ports 3000 and 8080.

| | A - Docker Compose (default) | B - local Kubernetes (F-47, [ADR 0020](docs/architecture/adr/0020-local-kubernetes-with-terragrunt.md)) |
|---|---|---|
| Choose it to | check the assessment quickly with only Docker installed | see a production-style deployment: IaC, Helm, probes, Pod Security, NetworkPolicies, generated Secrets |
| Core stack | `docker compose up -d --build --wait` -> <http://localhost:3000> | `pwsh scripts/k8s.ps1 up` -> <http://localhost:3000> |
| Full stack | `docker compose --env-file deploy/full.env up -d --build --wait` -> <http://localhost:8080> | `pwsh scripts/k8s.ps1 up -Profile full` -> <http://localhost:8080> |
| Stop and reset | `docker compose --profile "*" down -v` | `pwsh scripts/k8s.ps1 down` (deletes the kind cluster) |
| Prerequisites | Docker with Compose v2.20+ | Docker, PowerShell 7, kind 0.33, kubectl 1.37, OpenTofu 1.13, Terragrunt 1.1 (`pwsh scripts/k8s.ps1 tools` checks them and prints install commands) |
| Memory for Docker | 2 GB core, 4 GB full | 4 GB core, 8 GB full (16 GB laptop recommended) |
| First start | ~3-5 min (image build) | ~5-8 min (image build, cluster, side-load) |

<details>
<summary><b>Option B in detail</b> (Terragrunt units, secrets, port forwarding, Windows notes)</summary>

Terragrunt applies four OpenTofu units in order: `cluster` (a one-node kind cluster, ports published on `127.0.0.1`
only), `platform` (namespaces with Pod Security, default-deny NetworkPolicies that mirror the compose networks, and
the compose DNS names `db`, `redis`, `rabbitmq`, `mailpit`), `data` (generated passwords in one Secret per workload,
PostgreSQL, Redis, RabbitMQ, Mailpit) and `apps` (the images compose built, loaded into the node, the migrate Jobs as
Helm hooks, then the services). Passwords are generated at apply time and live only in the cluster and in the
OpenTofu state, which is encrypted with a key generated into the git-ignored `deploy/k8s/.local/`. Development access
is loopback-only while it runs: `pwsh scripts/k8s.ps1 forward db` (5432), `api` (5080), `rabbitmq` (15672), `mailpit`
(8025) or `viewer` (18888, with `up -Profile full -Viewer`). The full profile adds a fifth unit, `observability`
(the collector, writing to the same `observability/data` folder). Details:
[deployment view, section 10](docs/architecture/deployment.md#10-deployment-option-b-local-kubernetes-terragruntterraform).

On Windows clone to a short path without spaces and use `pwsh`, not Windows PowerShell 5.1. Antivirus that inspects
TLS on loopback (Norton's encrypted-connection scanning, for example) breaks OpenTofu's handshake with its own
provider processes (`Plugin did not respond ... x509: certificate signed by unknown authority`): exclude `tofu.exe`
and the clone folder (provider binaries live under `.terragrunt-cache`), or pause that scanning while `up` runs.
Never work around it by disabling the plugin TLS. If the same antivirus stops `git fetch` writing objects
(`unable to write file .git/objects/...`), `git -c fetch.unpackLimit=1 fetch` works around it.

</details>

---

## 5. Tests and quality

| What | Command | Needs |
|------|---------|-------|
| Backend unit tests | `dotnet test tests/Booking.UnitTests` | .NET SDK |
| Backend integration tests | `dotnet test tests/Booking.IntegrationTests` | Docker (Testcontainers starts its own PostgreSQL 18, Redis 8 and RabbitMQ 4.4) |
| Gateway tests | `dotnet test tests/Gateway.IntegrationTests` | .NET SDK (a fake booking-api and SPA on a loopback port) |
| All backend tests | `dotnet test` | Docker |
| Backend coverage report and gate | `dotnet tool restore && sh scripts/coverage.sh` (HTML in `coverage-report/index.html`) | Docker, `jq` |
| Frontend unit and component tests | `cd frontend && npm test` (`npm run test:coverage` for coverage) | Node.js |
| Frontend lint, types, bundle budget | `cd frontend && npm run lint && npm run typecheck && npm run build` | Node.js |
| End-to-end journeys (Playwright) | `docker compose up -d --build --wait`, then `cd frontend && npx playwright install chromium && npm run e2e` | Docker, Node.js |
| Database smoke test | `docker compose up -d --wait db && sh db/tests/smoke.sh` | Docker |
| API contract lint | `cd tools/contracts && npm ci && npm run lint` | Node.js |
| Load tests (k6, F-63) | `docker compose --env-file deploy/full.env build`, then `bash scripts/load-test.sh` (~20 min, report in `tests/load/results/report.md`) | Docker |

CI runs all of them on every pull request ([section 10](#10-continuous-integration-and-releases)).

| Quality evidence | Result | Details |
|------------------|--------|---------|
| Coverage | Domain 97.1 %, Application 96.8 %, frontend 95.7 % lines; CI fails under the gates | [docs/quality/coverage.md](docs/quality/coverage.md) |
| Test map | Which tests cover which endpoint and journey | [docs/quality/test-suites.md](docs/quality/test-suites.md) |
| Load test | All 8 k6 scenarios within budget: search p95 4.0 ms (cache warm), booking create p95 14.3 ms at 10 journeys/s, 800 searches/s, 50 concurrent bookings of one room give 1 x 201 and 49 x 409 | [docs/quality/performance.md](docs/quality/performance.md) |
| Security | Threat model (STRIDE), OWASP ASVS mapping, scans on every PR | [threat model](docs/security/threat-model.md), [ASVS](docs/security/asvs-mapping.md) |

---

## 6. API at a glance

The booking contract is [`docs/api/openapi.yaml`](docs/api/openapi.yaml) (approved at gate G2), served with Swagger UI
at `/swagger`; an integration test fails if the API's routes and the file disagree. Every error is RFC 9457 Problem
Details with a stable `code` and a `traceId`. The other services have their own contracts in [docs/api/](docs/api)
(`pricing-api.yaml`, `loyalty-api.yaml`, `analytics-api.yaml`, `booking-internal.yaml`, `asyncapi.yaml`).

| Method and path | Who | What |
|-----------------|-----|------|
| `POST /api/auth/token` | anyone | Demo login: returns a 30-minute bearer token |
| `GET /api/hotels` | anyone | The hotels (F-72) |
| `GET /api/rooms/availability?checkin=&checkout=` | anyone | **R-05** Rooms free for every night of the stay; optional `hotelId`, `roomType`, `minPrice`, `maxPrice` |
| `POST /api/bookings` | Guest (Staff/Admin with `guestId`) | **R-06** Book a room; 409 `room_unavailable` on overlap |
| `GET /api/bookings/{id}` | owner, Staff, Admin | **R-07** Booking details |
| `PUT /api/bookings/{id}` | owner, Staff, Admin | **R-08** Change room and dates; closes the day before check-in |
| `DELETE /api/bookings/{id}` | owner, Staff, Admin | **R-09** Cancel (soft delete, idempotent 204); closes the day before check-in |
| `GET /api/guests/{id}/bookings?status=&page=&pageSize=` | owner, Staff, Admin | **R-10** Booking history, newest check-in first |
| `GET`, `PUT /api/guests/{id}/preferences` | owner writes; Staff (current or recent stay) and Admin read | Guest preferences (F-70) |
| `GET /api/guests/{id}/export` | owner, Admin | GDPR download of everything held about the guest (JSON, 3 per hour) |
| `DELETE /api/guests/{id}` | owner, Admin | GDPR erasure with `{"confirm":"ERASE"}`: anonymises name, e-mail and phone, keeps bookings; 409 while a stay is current or upcoming |
| `GET /api/audit-log?entityType=&entityId=&from=&to=&page=&pageSize=` | Admin | Audit trail, newest first (ids, dates and amounts only) |
| `GET /api/prices/quote`, `/api/loyalty/**`, `/api/analytics/**` | see their contracts | Full mode, through the gateway |
| `GET /health/live`, `GET /health/ready` | anyone | Liveness (process up) and readiness (the migrated database is readable; 503 otherwise) |

Every create, change and cancel writes an audit row in the same transaction (F-18).

---

## 7. Frontend pages

| Route | What |
|-------|------|
| `/search` | **R-20** Pick a hotel and dates (kept in the URL), filter by room type and price per night (F-61), see free rooms with total prices, **Book** (sign-in first if needed) |
| `/booking/:id` | **R-21** Booking details and status, **Edit dates**, **Cancel booking** with confirmation; read-only once cancelled or from the check-in day; updates live (F-66) |
| `/guest/:id` (`/me` for your own) | **R-22** Booking history in Upcoming / Past / Cancelled tabs, updated live (F-66); "Your data" export and erasure (F-62) |
| `/guest/:id/preferences` | Room and dietary preferences (F-70) |
| `/guest/:id/loyalty` | Points balance, tier and ledger (F-71, full mode) |
| `/analytics` | Occupancy, bookings and revenue reports for Staff and Admin (F-68, full mode) |
| `/login` | Demo login; the token stays in memory, so a page reload signs you out (ADR 0014) |

Mobile-first (usable at 360 px), keyboard accessible, every form validated inline, and every data fetch shows a
loading state. Dates follow the hotel's time zone (D-09). English and Hebrew (F-60): the header button switches the
whole app, right to left in Hebrew; the choice is remembered on the device, and a Hebrew browser opens in Hebrew.

---

## 8. Architecture and documentation

| Topic | Where |
|-------|-------|
| Architecture overview, C4 diagrams, request flow | [docs/architecture/README.md](docs/architecture/README.md) |
| Services and their boundaries | [docs/architecture/services.md](docs/architecture/services.md) |
| Architecture decisions (ADRs) | [docs/architecture/adr/](docs/architecture/adr) |
| Data model, double-booking prevention, migrations, idempotent SQL script | [docs/architecture/data-model.md](docs/architecture/data-model.md) |
| Event contracts | [docs/api/asyncapi.yaml](docs/api/asyncapi.yaml), [docs/architecture/events/](docs/architecture/events) |
| Deployment view: topology, configuration, resilience, caching, observability, option B | [docs/architecture/deployment.md](docs/architecture/deployment.md) |
| Frontend architecture and budgets | [docs/architecture/frontend.md](docs/architecture/frontend.md) |
| API contracts | [docs/api/](docs/api), [docs/api/README.md](docs/api/README.md) |
| Test coverage, test map, observability, performance | [docs/quality/](docs/quality) |
| Threat model and OWASP ASVS mapping | [docs/security/threat-model.md](docs/security/threat-model.md), [docs/security/asvs-mapping.md](docs/security/asvs-mapping.md) |

**Tech stack:** .NET 10 · ASP.NET Core · EF Core 10 · PostgreSQL 18 · YARP · Redis 8 · RabbitMQ 4.4 · SignalR ·
OpenTelemetry · React 19 + TypeScript + Vite · Ant Design 6 · TanStack Query · i18next · xUnit + Testcontainers ·
Vitest + Playwright · k6 · Docker Compose · kind + Terragrunt/OpenTofu + Helm · GitHub Actions.

---

## 9. How the work was planned and run

| What | Where |
|------|-------|
| Requirements (normalised, traceable) | [docs/assignment/requirements.md](docs/assignment/requirements.md) |
| Business intent and vision | [docs/product/vision.md](docs/product/vision.md) |
| Features plan (epics, stories, acceptance criteria) | [docs/product/features-plan.md](docs/product/features-plan.md) |
| Roadmap and time management strategy | [docs/product/roadmap.md](docs/product/roadmap.md) |
| Live roadmap tracker (estimate vs actual per feature) | [ROADMAP.md](ROADMAP.md) / [GitHub milestones](https://github.com/anton-asnitsky/priority-hospitality-assessment/milestones) / [GitHub Project board](https://github.com/users/anton-asnitsky/projects/3) |
| UX flows and wireframes | [docs/product/ux/](docs/product/ux/README.md) |
| AI-DLC process, gates, setup | [docs/aidlc/README.md](docs/aidlc/README.md) |
| Agent teams, RACI, Definition of Done | [docs/teams/README.md](docs/teams/README.md) |
| Agent definitions | [.claude/agents/](.claude/agents) |
| Tech stack rules and decision log (AI-DLC knowledge and memory) | [aidlc/spaces/default/](aidlc/spaces/default), [project memory](aidlc/spaces/default/memory/project.md) |

Each change follows the same path: an `[F-xx]` issue, a `feature/F-xx-*` branch, a PR with `Closes #n` that passes
the `ci-gate` check and the reviews its Definition of Done asks for, then a squash merge with a Conventional Commit.
`pwsh -File scripts/task.ps1 start F-xx` and `end F-xx` record the start, end and actual hours on the project board.

To work on the project with AI-DLC in Claude Code:

```powershell
irm https://github.com/awslabs/aidlc-workflows/releases/latest/download/install.ps1 | iex
./scripts/setup-aidlc.ps1
claude   # then: /aidlc mvp Build the platform described in docs/product/vision.md
```

---

## 10. Continuous integration and releases

Every pull request to `main`, every push to `main` and a weekly scheduled run (Mondays, for advisories published after
a merge) run [`.github/workflows/ci.yml`](.github/workflows/ci.yml):

| Job | What it does |
|-----|--------------|
| `changes` | Detects which stacks exist (a .NET solution at the root, `frontend/package-lock.json`) |
| `backend` | `dotnet restore`, `dotnet format --verify-no-changes`, build with warnings as errors, `dotnet test` with coverlet, ReportGenerator report with a job summary, fails if Domain or Application is under 80 % lines; uploads `coverage-backend` |
| `frontend` | `npm ci`, generated API client must match `docs/api/openapi.yaml`, AntD CSS extraction, `lint`, `typecheck`, `test:coverage` (with coverage thresholds and a job summary), `build` (with the `/search` bundle budget, 260 kB gzip JS); uploads `coverage-frontend` |
| `db` | `docker compose up --wait db`, then `db/tests/smoke.sh` checks PostgreSQL 18, the `booking` database and the least-privilege roles |
| `compose-smoke` | Builds the images, `docker compose up --wait`, then `scripts/compose-smoke.sh` through port 3000 (headers, availability, login, book, 409 on overlap, cancel, `X-Correlation-ID` echo and the matching JSON log line), readiness while the database is stopped, the Playwright E2E journeys (F-44), full mode through the gateway (`compose-smoke.sh` on port 8080 and `scripts/gateway-smoke.sh`, F-50), the availability cache (`scripts/cache-smoke.sh`, F-51), integration events with a broker outage (`scripts/messaging-smoke.sh`, F-52), the search rate limit (`scripts/rate-limit-smoke.sh`, F-46), the k6 smoke through the gateway (`tests/load/smoke.js`, F-63), a restart, and a non-root check; a Trivy gate fails on HIGH/CRITICAL image vulnerabilities that have a fix |
| `contracts-lint` | Redocly CLI lint of `docs/api/openapi.yaml` and `asyncapi validate` of `docs/api/asyncapi.yaml` (tools pinned in `tools/contracts`) |
| `security-scan` | gitleaks over the full git history (`.gitleaks.toml`; reviewed findings in `.gitleaksignore`), Trivy misconfiguration scan of the Dockerfiles, Trivy vulnerability scan of the NuGet and npm lock files (HIGH/CRITICAL with a fix fails). Scanner binaries are pinned and checksum-verified in `scripts/ci/install-scanners.sh` |
| `codeql (csharp, javascript-typescript, actions)` | CodeQL `security-extended`; results under the repository's Security tab |
| `dependency-review` | Pull requests only: fails when a change adds a dependency with a HIGH/CRITICAL advisory |
| `ci-gate` | Aggregates all jobs; **the only required status check on `main`** |

A stack job is skipped (and counts as passed) until that stack exists, so the required check always reports.

**Other workflows.** [`k8s.yml`](.github/workflows/k8s.yml) runs for deployment option B on pull requests that touch
it, nightly and on demand: `iac-lint` (`tofu fmt`, `terragrunt hcl fmt`, `tofu validate` per unit with the committed
provider lock files, `helm lint`, `kubeconform`) and `k8s-smoke` (`pwsh scripts/k8s.ps1 up`, then `-Profile full` in
place, the same `compose-smoke.sh` and `gateway-smoke.sh`, and `scripts/k8s-smoke.sh`: NetworkPolicy negative tests
such as frontend -> `db:5432` must time out, pod hardening, no dev-only secret, pricing and e-mail).
[`load-test.yml`](.github/workflows/load-test.yml) runs on pull requests that touch the load tests and on demand
(optionally with the 30-minute soak): `scripts/load-test.sh` on the full stack, with the report in the job summary and
the `load-test-results` artifact.

### Releases

Pushing a tag `vX.Y.Z` runs [`.github/workflows/release.yml`](.github/workflows/release.yml): the full CI above, then
both images for `linux/amd64` and `linux/arm64` after a Trivy gate, pushed to `ghcr.io/<owner>/booking-api` and
`ghcr.io/<owner>/frontend` (tags `X.Y.Z`, `X.Y`, `sha-<short>`, never `latest`) with an SBOM, provenance and a signed
build attestation, and finally a GitHub Release with the backend and frontend coverage reports and the image digests.
Pull requests that touch the release path run the same build and scan without pushing.

```bash
git tag v1.0.0 && git push origin v1.0.0                                  # release
GHCR_OWNER=anton-asnitsky TAG=1.0.0 docker compose up -d --no-build --wait   # run the released images
gh attestation verify oci://ghcr.io/anton-asnitsky/booking-api:1.0.0 --owner anton-asnitsky
```

GHCR creates new packages as private; make `booking-api` and `frontend` public once (package settings) so a reviewer
can pull them without signing in.

---

## 11. Developer reference

### Run the API and frontend from source

**Prerequisites:** [.NET SDK 10](https://dotnet.microsoft.com/download) (pinned by `global.json`), Node.js 24 LTS
(22.12+ works), Docker with Compose v2.20+, and Git Bash or another POSIX shell on Windows for the `.sh` helpers.

```bash
# 1. Database: PostgreSQL 18 on 127.0.0.1:5432 with dev-only credentials (see .env.example)
cp .env.example .env                # optional, every variable has a dev-only default
docker compose up -d --wait db      # just the database (stop the full stack's booking-api/frontend first)
sh db/tests/smoke.sh                # optional: checks the database and roles

# 2. Schema and seed data, applied as the booking_migrator role
dotnet tool restore
dotnet ef database update --project src/Booking.Infrastructure

# 3. API on http://localhost:5080 (terminal 1). Development settings connect as the runtime role
#    booking_app with the same dev-only password as compose; override with ConnectionStrings__BookingDb
dotnet run --project src/Booking.Api

# 4. Frontend on http://localhost:3000, /api proxied to the API (terminal 2)
cd frontend
npm ci
npm run dev
```

Open <http://localhost:3000>, search for dates, and sign in as **`guest1` / `guest1-demo`** to book. The API's
Swagger UI is at <http://localhost:5080/swagger> (Development only). `docker compose --profile "*" down -v` stops
everything and deletes the data.

```bash
# Backend: Booking service (Clean Architecture, ADR 0003)
dotnet build                      # warnings are errors
dotnet test                       # unit + integration tests

# Frontend
cd frontend
npm run api:generate              # after changing docs/api/openapi.yaml: regenerate src/api/generated (Orval) and commit it
npm run styles:antd && npm run lint && npm run typecheck && npm run test:coverage && npm run build
```

### Database

The init script `db/init/01-create-databases.sh` creates database `booking` and two roles (ADR 0018):
`booking_migrator` (owns the schema, runs migrations) and `booking_app` (the API's runtime role; table grants come
from EF Core migrations).

```bash
# After changing the model: add a migration and regenerate the idempotent script (CI checks both)
dotnet ef migrations add <Name> --project src/Booking.Infrastructure --output-dir Persistence/Migrations
dotnet build -c Release && sh db/generate-script.sh   # Git Bash on Windows
```

The seed holds the Grand Hotel's 12 rooms (101-104 Standard, 201-204 Deluxe, 301-304 Suite), the Red Sea Resort's 8
rooms (101-103 Standard, 201-203 Deluxe, 301-302 Suite) and the demo guests of `guest1` / `guest2` (fixed UUIDv7
ids). Integration tests start their own PostgreSQL 18 with Testcontainers, run the same init script and migrations,
and act as `booking_app`. Migrations are committed and never edited after merge.

### Project layout

| Path | Contents |
|------|----------|
| `Booking.slnx` | Solution; shared settings in `Directory.Build.props`, package versions in `Directory.Packages.props` (central package management, NuGet lock files) |
| `src/Booking.Domain` | Aggregates, value objects, domain errors - no references |
| `src/Booking.Application` | Use cases (hand-written command/query handlers) and ports - references Domain |
| `src/Booking.Infrastructure` | EF Core / Npgsql and other adapters - references Application |
| `src/Booking.Api` | ASP.NET Core composition root, ProblemDetails, health (`/health/live`, `/health/ready`) |
| `tests/Booking.UnitTests` | xUnit v3 + Shouldly; architecture tests enforce the dependency rule (NetArchTest) |
| `tests/Booking.IntegrationTests` | `WebApplicationFactory` API tests (Testcontainers PostgreSQL) |
| `src/Gateway`, `tests/Gateway.IntegrationTests` | YARP edge gateway (F-50, full mode) and its tests against a fake upstream |
| `src/Analytics.Api`, `tests/Analytics.*Tests` | analytics-api read side (F-68, full mode): booking events -> `BookingFacts` -> dashboard reports |
| `src/Loyalty.Api`, `tests/Loyalty.*Tests` | loyalty-api (F-71, full mode): booking events -> points ledger and tiers -> `LoyaltyTierChanged` |
| `frontend/` | Vite + React 19 + strict TypeScript, Ant Design 6 (zero-runtime CSS), React Router, TanStack Query with an Orval-generated client, i18next, React Hook Form + Zod; ESLint + Prettier, Vitest + Testing Library + MSW |
| `deploy/`, `tests/load/`, `observability/` | Compose overlays and option B (Terragrunt, Helm), k6 scenarios, telemetry output |
| `docs/demo/`, `tools/demo/` | The demo video (F-65) and the script that records it from a running full-mode stack |

### Authentication

`POST /api/auth/token` with `{"username": "...", "password": "..."}` returns a 30-minute bearer token for one of the
[demo users](#demo-users) (passwords stored as PBKDF2 hashes in `appsettings.json`). Every endpoint needs a token
unless it is explicitly anonymous (token, availability, hotel list, health). Tokens are signed with ES256 (F-50,
ADR 0014). The private key is an EC P-256 PEM in `Jwt__SigningKey` (`JWT_SIGNING_KEY` in `.env`), or, when that is
empty, a key booking-api generates at start-up (compose and Development do this, so no key is committed and tokens
end with the container). Anything else, an HS256 secret included, stops start-up. The public key is at booking-api's
internal `GET /.well-known/jwks.json`, which the gateway reads; it is not routed publicly. The token endpoint allows 5
attempts per minute per IP and per username, so 5 wrong passwords lock that demo user out for up to a minute
(accepted demo risk RR-01).

### Room availability

`GET /api/rooms/availability?checkin=2027-01-10&checkout=2027-01-13` is anonymous and returns the Active rooms that
are free for every night, priced at $100 per night (A-02) unless pricing rules are on. Check-in may be at most 18
months ahead and a stay at most 30 nights. It is backed by the database function `available_rooms` (plan and rules in
`docs/architecture/data-model.md`).

The search is rate limited (F-46, ADR 0016): 30 searches a minute per client IP, or 60 a minute per user when signed
in, in a sliding window. Past that the API answers 429 `rate_limited` with `Retry-After`, and the search page says how
long to wait and keeps Retry disabled, counting down, until then. Behind the frontend's nginx the client IP is the
browser's: booking-api trusts `X-Forwarded-For` only from the frontend's fixed address on the `edge` network
(`FRONTEND_EDGE_IP`, `ForwardedHeaders__KnownProxies__0`) and takes only the last hop; with no trusted proxy
configured the header is ignored. Limits are set under `RateLimiting:AvailabilitySearch`.

### Booking a room

`POST /api/bookings {roomId, checkIn, checkOut}` with a Guest token books for the guest in the token and answers 201
with a `Location` header. Staff and Admin pass `guestId`. An overlapping booking is a 409 `room_unavailable`, decided
by the database's exclusion constraint, so two simultaneous requests for the same room and dates never both succeed.

Send an `Idempotency-Key: <uuid>` header to make a retry safe (F-52): repeating the request with the same key and body
within 24 hours returns the first booking instead of a 409, even when the retries arrive at the same time, and the
same key with a different body is a 422 `idempotency_key_reused`.

### Errors and validation

Every error is an RFC 9457 `application/problem+json` response with a stable `code` and the `traceId` (see
`docs/api/openapi.yaml`). Validation errors are `ValidationProblemDetails`: `errors` holds the messages and
`errorCodes` the stable codes per camelCase field (for example `checkOut: [checkout_after_checkin]`). Unexpected
failures are a 500 `internal_error` without details; the exception is in the server log under the same `traceId`.

### Logs and correlation IDs

The API writes one compact JSON (CLEF) object per line to stdout (`docker compose logs booking-api`). Every line
carries `service.name` and, inside a request, `correlation.id`. Send `X-Correlation-ID` (1 to 64 letters, digits or
hyphens) to choose the id; anything else is replaced by a new UUIDv7. The response always echoes the id in
`X-Correlation-ID`, errors included, and audit rows store it in `AuditLog.CorrelationId`. Each request is logged once
with method, path (no query string), status and duration; health probes are logged at `Verbose`, so they stay out of
the default output. Levels are set in the `Serilog` section of `appsettings.json` (or
`Serilog__MinimumLevel__Default` in compose). Keep the `Microsoft.AspNetCore` override at `Warning` or higher outside
Development: its `Information` lines log full URLs, query strings included.

Stay dates are checked against "today" in the hotel's time zone, `Hotel__TimeZone` (IANA id, default
`Asia/Jerusalem` in `appsettings.json`, D-09). The API refuses to start when the zone is missing or unknown.

## License

MIT - see [LICENSE](LICENSE).

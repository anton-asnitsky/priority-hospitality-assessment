# Priority Hospitality - Hotel Booking Platform

[![CI](https://github.com/anton-asnitsky/priority-hospitality-assessment/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/anton-asnitsky/priority-hospitality-assessment/actions/workflows/ci.yml)

Take-home assessment for Priority Hospitality: a hotel booking platform with a
**.NET / EF Core Booking microservice** and a **React** frontend, delivered with
the **AWS AI-Driven Development Life Cycle (AI-DLC)** by agent-based teams.

> **Status:** the mandatory scope (M0-M3) is complete; bonus milestones are in progress.
> Track progress in [ROADMAP.md](ROADMAP.md).

**Contents:** [Quick start](#quick-start) · [Deployment options](#choose-a-deployment-option) · [Tests](#running-the-tests) · [API](#api-at-a-glance) ·
[Frontend](#frontend-pages) · [Documentation](#documentation) · [Project map](#project-map) ·
[CI](#continuous-integration) · [Development details](#development-details)

## Quick start

**Prerequisites:** Docker with Compose v2.20+ (Docker Desktop, or Docker Engine on Linux). Nothing else.

```bash
git clone https://github.com/anton-asnitsky/priority-hospitality-assessment.git
cd priority-hospitality-assessment
docker compose up -d --build --wait     # first build takes a few minutes
```

Open <http://localhost:3000>, search for dates, and sign in as **`guest1` / `guest1-demo`** to book, then
change or cancel the booking. `staff` / `staff-demo` sees the Grand Hotel's bookings, `staff2` / `staff2-demo` the Red Sea Resort's, and
`admin` / `admin-demo` every booking.

| Container | What it does | Reach it at |
|-----------|--------------|-------------|
| `db` | PostgreSQL 18 with least-privilege roles | `127.0.0.1:5432` |
| `migrate` | Applies `db/scripts/booking.sql` (schema + 12 rooms + demo guests) as `booking_migrator`, then exits | - |
| `booking-api` | The Booking API (.NET 10, non-root, read-only file system), as `booking_app` | <http://localhost:5080/health/ready> |
| `frontend` | The React app on unprivileged nginx; proxies `/api` to `booking-api` (to `gateway` in full mode) | <http://localhost:3000> |
| `gateway` | Full mode only (`--env-file deploy/full.env`): YARP edge gateway, the single entry point | <http://localhost:8080> |
| `redis` | Full mode (or `--profile cache` with `REDIS_HOST=redis`): availability cache, internal only | - |
| `rabbitmq` | Full mode (or `--profile messaging`): message broker, vhost `/hotel`, one user per service; AMQP internal only | <http://localhost:15672> (`admin` / `dev-only-rabbitmq-admin`) |

Every port is bound to `127.0.0.1`, and every credential is a dev-only default from
[`.env.example`](.env.example): copy it to `.env` to change them. `docker compose --profile "*" down -v` stops every
service of every mode (core, full, optional profiles), removes the networks and deletes the data; a plain
`docker compose down` stops only the services of the active profiles and leaves e.g. `gateway` and `redis`
running, so their networks stay too; `sh scripts/compose-smoke.sh` checks a running stack end to end (CI runs it on every PR).
The containers run with Production settings. To try the API in Swagger UI, start the stack with
`SWAGGER_UI=true docker compose up -d --build --wait` (or set `SWAGGER_UI=true` in `.env`) and open
<http://localhost:5080/swagger>: **Authorize** with a token from `POST /api/auth/token`.

**Full mode with the API gateway (F-50, ADR 0010).** `docker compose --env-file deploy/full.env up -d --build --wait`
(with your own `.env`: `--env-file .env --env-file deploy/full.env`, because `--env-file` replaces the default `.env`)
adds `gateway` (YARP, .NET 10) and makes it the single entry point at <http://localhost:8080>: `/api/**` goes to
booking-api, everything else to the frontend, and `/internal`, `/.well-known`, `/health/*` detail, `/metrics` and
`/swagger` are never routed (404). The gateway checks the bearer token before booking-api sees the request
(authentication only; roles and ownership stay in booking-api), validating it against booking-api's public key
(JWKS) with no secret of its own. It applies the ADR 0016 limits (search 30/min per IP, sign-in 5/min per IP, 300
requests/min per IP and 100 concurrent overall), strips client-sent identity and tracing headers, sets the security
headers where the upstream did not, and passes one `X-Correlation-ID` through to booking-api's logs. Port 3000
still works and sends its `/api` calls through the gateway too. `GATEWAY_CORS_ORIGIN` opens CORS for one
development origin (e.g. Vite at `http://localhost:5173`); otherwise there is none. Stop it with
`docker compose --profile "*" down -v`; `sh scripts/gateway-smoke.sh` checks it (CI runs both modes).

**Availability cache (F-51, ADR 0013).** Full mode also starts `redis` and sets `REDIS_HOST=redis`: availability
results are cached for 60 s in Redis (10 s in each booking-api's memory), and a booking, change or cancellation
refreshes the months it touches at once on every instance. Only the anonymous search result is cached; bookings
always check the database. Without Redis (core mode) the cache lives in booking-api's memory. If Redis goes down,
searches read the database and `/health/ready` reports `Degraded`. `sh scripts/cache-smoke.sh` checks it.

**Integration events (F-52, ADR 0006).** With `RABBITMQ_HOST=rabbitmq`, booking-api writes every booking create,
change and cancellation as an event into an outbox table in the same transaction, and relays it to the
`booking.events` exchange with publisher confirms (`booking-created.v1`, `booking-dates-changed.v1`,
`booking-cancelled.v1`, [AsyncAPI](docs/api/asyncapi.yaml)). Events carry ids, dates and amounts, never names or
e-mail addresses. If RabbitMQ is down, bookings still succeed, readiness reports `Degraded`, and the events are sent
when it is back. Full mode (`deploy/full.env`) switches messaging on.

**E-mail notifications (F-52, B-07).** Full mode also starts `notification-worker` and Mailpit (mock SMTP). For every
booking, change and cancellation the worker e-mails the guest in English and Hebrew: open
**http://localhost:8025** to read the mail. The worker has its own database (`notification`, created and migrated by
the one-shot `notification-db-init` and `notification-migrate` services), reads the guest's e-mail address from
booking-api's internal API with a short-lived service token only when it sends, and never stores it. A failing send is
retried in-process, then after 10 s, 1 min and 5 min, then parked in the `notification.dead-letter` queue (RabbitMQ UI
at http://localhost:15672, user `admin`). Duplicates are ignored (inbox by event id). `sh scripts/messaging-smoke.sh`
checks the whole path, including a broker outage.

**Dynamic pricing (F-53, B-06).** Full mode also starts `pricing-api` with its own database (`pricing`, created and
migrated by `pricing-db-init` and `pricing-migrate`). `GET http://localhost:8080/api/prices/quote?roomType=Suite&checkin=2027-07-01&checkout=2027-07-03`
(through the gateway, anonymous, 60/min) returns a per-night breakdown. Every night is $100 until you switch a rule on in
`.env`: `PRICING_SUMMER_SEASON=true` (+25 % in July and August), `PRICING_HOLIDAY_SEASON=true` (+30 % from 20 December to
5 January) or `PRICING_OCCUPANCY_RULE=true` (+20 % on nights when more than 80 % of that room type is booked; pricing-api
follows bookings from the broker and loads the room inventory from booking-api). Rules add up, never compound. With
loyalty (F-71, full mode) a member's booking also gets their tier discount: Silver -2 %, Gold -5 %, Platinum -10 %
(`appliedRules` `loyalty:{tier}`). Search shows the public price; the booking is charged the member price, which
booking-api asks for with its own short-lived token, so the anonymous quote route never reveals a guest's tier.
`sh scripts/pricing-smoke.sh` books all Suites for a night and checks the surcharge. In full mode booking-api prices
search results, new bookings and changes through pricing-api (`PRICING_URL`); each booking records `PriceSource`
(`Static`, `PricingService` or `Fallback`). If pricing-api is down or slow (1 s budget, 2 retries, circuit breaker),
bookings still succeed at $100/night flagged `Fallback` and counted in `pricing_fallback_total`.

**Hotels (F-72, B-10).** Two hotels are seeded: the Grand Hotel (id 1, rooms 1-12) and the Red Sea Resort (id 2,
rooms 13-20). `GET /api/hotels` lists them; search and booking take an optional `hotelId` and use the Grand Hotel when
it is absent, so clients that never name a hotel behave as before
(`curl "http://localhost:3000/api/rooms/availability?hotelId=2&checkin=2027-03-01&checkout=2027-03-03"`).

**Analytics dashboard (F-68, B-15).** Full mode also starts `analytics-api` with its own database (`analytics`, created
and migrated by `analytics-db-init` and `analytics-migrate`). Sign in at <http://localhost:8080> as `staff` / `staff-demo`
or `admin` / `admin-demo` and open **Analytics**: occupancy % per day, bookings and cancellations per day, and revenue
by room type for a date range (kept in the URL). analytics-api follows booking events from the broker and loads the room
inventory from booking-api, so it counts bookings made after it started; seed data is not replayed yet. Guests get 403.
`sh scripts/analytics-smoke.sh` books and cancels through the gateway and checks all three reports. In core mode the page
says the service is not running.

**Loyalty points (F-71, B-09).** Full mode also starts `loyalty-api` with its own database (`loyalty`, created and
migrated by `loyalty-db-init` and `loyalty-migrate`). Every booking earns 10 points per $1, pending until the check-out
day and posted from then on; a change of dates adjusts them and a cancellation takes them back. Tiers: Silver from
5,000 points, Gold from 10,000, Platinum from 25,000, with a discount and (Gold and up) late checkout; a promotion sends
an e-mail (Mailpit). Sign in as `guest1` / `guest1-demo` and open **Loyalty points** on your bookings page; Staff can
open any guest's page, and an Admin can credit or debit points through the API with a reason code.
`sh scripts/loyalty-smoke.sh` checks access, earning and reversal through the gateway. In core mode the page says the
service is not running.

### Development setup (API and frontend from source)

**Prerequisites:** [.NET SDK 10](https://dotnet.microsoft.com/download) (pinned by `global.json`),
Node.js 24 LTS (22.12+ works), Docker with Compose v2.20+, and Git Bash or another POSIX shell on Windows
for the `.sh` helpers.

```bash
# 1. Database: PostgreSQL 18 on 127.0.0.1:5432 with dev-only credentials (see .env.example)
docker compose up -d --wait db      # just the database (stop the full stack's booking-api/frontend first)

# 2. Schema and seed data (12 rooms, demo guests), applied as the booking_migrator role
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

Open <http://localhost:3000>, search for dates, and sign in as **`guest1` / `guest1-demo`** to book.
The API's Swagger UI is at <http://localhost:5080/swagger> (Development only): **Authorize** with a token from
`POST /api/auth/token` to try the protected endpoints.
`docker compose --profile "*" down -v` stops everything and deletes the data.

**Monitoring (F-64, B-25).** Full mode also starts an OpenTelemetry collector: every service exports traces, metrics
and logs, written as OTLP JSON lines to `observability/data/{traces,metrics,logs}.jsonl` (rotated, 14 days; on Linux
set `OTELCOL_USER="$(id -u):$(id -g)"` first). One trace follows a booking from the gateway through booking-api, the
outbox and RabbitMQ to the e-mail worker. `pwsh scripts/telemetry-report.ps1` turns the files into a Markdown report
(RED per route, dependencies, business counts). Optional: a live viewer on http://127.0.0.1:18888
(`-f deploy/observability/compose.viewer.yaml --profile full --profile viewer`) and Datadog (`-f deploy/observability/compose.datadog.yaml`
with `DD_API_KEY`), both without code changes. Core stack plus telemetry only: `--env-file deploy/observability.env`.
Details and `jq` recipes: [docs/quality/observability.md](docs/quality/observability.md).

## Choose a deployment option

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

**Option B in short.** Terragrunt applies four OpenTofu units in order: `cluster` (a one-node kind cluster, ports
published on `127.0.0.1` only), `platform` (namespaces with Pod Security, default-deny NetworkPolicies that mirror
the compose networks, and the compose DNS names `db`, `redis`, `rabbitmq`, `mailpit`), `data` (generated passwords
in one Secret per workload, PostgreSQL, Redis, RabbitMQ, Mailpit) and `apps` (the images compose built, loaded into
the node, the migrate Jobs as Helm hooks, then the services). Passwords are generated at apply time and live only in
the cluster and in the OpenTofu state, which is encrypted with a key generated into the git-ignored
`deploy/k8s/.local/`. Development access is loopback-only while it runs: `pwsh scripts/k8s.ps1 forward db` (5432),
`api` (5080), `rabbitmq` (15672), `mailpit` (8025) or `viewer` (18888, with `up -Profile full -Viewer`). The full
profile adds a fifth unit, `observability` (the collector, writing to the same `observability/data` folder). Details: [deployment view, section 10](docs/architecture/deployment.md#10-deployment-option-b-local-kubernetes-terragruntterraform).
On Windows clone to a short path without spaces and use `pwsh`, not Windows PowerShell 5.1. Antivirus that inspects TLS on
loopback (Norton's encrypted-connection scanning, for example) breaks OpenTofu's handshake with its own provider
processes (`Plugin did not respond ... x509: certificate signed by unknown authority`): exclude `tofu.exe` and the
clone folder (provider binaries live under `.terragrunt-cache`), or pause that scanning while `up` runs. Never work
around it by disabling the plugin TLS. If the same antivirus stops `git fetch` writing objects (`unable to write file
.git/objects/...`), `git -c fetch.unpackLimit=1 fetch` works around it.

## Running the tests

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

CI runs all of them on every pull request (see [Continuous integration](#continuous-integration)).
Coverage baseline and gates: [docs/quality/coverage.md](docs/quality/coverage.md) (Domain 97.1 %, Application 96.8 %,
frontend 95.7 % lines). Which tests cover which endpoint and journey: [docs/quality/test-suites.md](docs/quality/test-suites.md).
Load test results against the performance budget: [docs/quality/performance.md](docs/quality/performance.md).

## API at a glance

The contract is [`docs/api/openapi.yaml`](docs/api/openapi.yaml) (approved at gate G2), served with Swagger UI
at `/swagger` in Development; an integration test fails if the API's routes and the file disagree. Every error is
RFC 9457 Problem Details with a stable `code` and a `traceId`.

| Method and path | Who | What |
|-----------------|-----|------|
| `POST /api/auth/token` | anyone | Demo login: returns a 30-minute bearer token |
| `GET /api/rooms/availability?checkin=&checkout=` | anyone | Rooms free for every night of the stay, $100 per night |
| `POST /api/bookings` | Guest (Staff/Admin with `guestId`) | Book a room; 409 `room_unavailable` on overlap |
| `GET /api/bookings/{id}` | owner, Staff, Admin | Booking details |
| `PUT /api/bookings/{id}` | owner, Staff, Admin | Change room and dates; closes the day before check-in |
| `DELETE /api/bookings/{id}` | owner, Staff, Admin | Cancel (soft delete, idempotent 204); closes the day before check-in |
| `GET /api/guests/{id}/bookings?status=&page=&pageSize=` | owner, Staff, Admin | Booking history, newest check-in first |
| `GET /api/guests/{id}/export` | owner, Admin | GDPR download of everything held about the guest (JSON, 3 per hour) |
| `DELETE /api/guests/{id}` | owner, Admin | GDPR erasure with `{"confirm":"ERASE"}`: anonymises name, e-mail and phone, keeps bookings; 409 while a stay is current or upcoming |
| `GET /api/audit-log?entityType=&entityId=&from=&to=&page=&pageSize=` | Admin | Audit trail, newest first (ids, dates and amounts only) |
| `GET /health/live`, `GET /health/ready` | anyone | Liveness (process up) and readiness (the migrated database is readable; 503 otherwise) |

Every create, change and cancel writes an audit row in the same transaction (F-18).

## Frontend pages

| Route | What |
|-------|------|
| `/search` | Pick dates (kept in the URL), filter by room type and price per night (F-61), see free rooms with total prices, **Book** (sign-in first if needed) |
| `/booking/:id` | Booking details and status, **Edit dates**, **Cancel booking** with confirmation; read-only once cancelled or from the check-in day; updates live when the booking changes elsewhere (F-66) |
| `/guest/:id` (`/me` for your own) | Booking history in Upcoming / Past / Cancelled tabs, updated live (F-66) |
| `/login` | Demo login; the token stays in memory, so a page reload signs you out (ADR 0014) |

**Offline (F-67).** The app is an installable PWA (browser menu: *Install*). After a guest has opened their bookings, they stay readable offline on that device: read-only, with a banner. After a reload offline (which ends the in-memory session) only bookings saved in the last 24 hours are shown; nothing is kept longer than 7 days. Changes, sign-in and search need a connection. Signing out removes the saved bookings (so does **Remove saved bookings** in the offline banner). Staff and admin pages are never saved. The service worker runs in the built image only (`docker compose up`), not in `npm run dev`.

Mobile-first (usable at 360 px), keyboard accessible, every form validated inline, and every data fetch
shows a loading state. Dates follow the hotel's time zone (D-09). English and Hebrew (F-60): the header button
switches the whole app, right to left in Hebrew; the choice is remembered on the device, and a Hebrew browser opens in
Hebrew.

## Documentation

| Topic | Where |
|-------|-------|
| Architecture overview, C4 diagrams, request flow | [docs/architecture/README.md](docs/architecture/README.md) |
| Architecture decisions (ADRs) | [docs/architecture/adr/](docs/architecture/adr) |
| Data model, double-booking prevention, migrations, idempotent SQL script | [docs/architecture/data-model.md](docs/architecture/data-model.md) |
| Frontend architecture and budgets | [docs/architecture/frontend.md](docs/architecture/frontend.md) |
| API contract and later endpoints | [docs/api/openapi.yaml](docs/api/openapi.yaml), [docs/api/README.md](docs/api/README.md) |
| Test coverage: baseline, gates, report locations | [docs/quality/coverage.md](docs/quality/coverage.md) |
| Observability: telemetry files, report, viewer, Datadog | [docs/quality/observability.md](docs/quality/observability.md) |
| Performance: k6 load test results, budget, findings | [docs/quality/performance.md](docs/quality/performance.md), [tests/load/](tests/load) |
| Threat model and OWASP ASVS mapping | [docs/security/threat-model.md](docs/security/threat-model.md), [docs/security/asvs-mapping.md](docs/security/asvs-mapping.md) |
| Decision log | [aidlc/spaces/default/memory/project.md](aidlc/spaces/default/memory/project.md) |

## Project map
| What | Where |
|------|-------|
| Requirements (normalised, traceable) | [docs/assignment/requirements.md](docs/assignment/requirements.md) |
| Business intent & vision | [docs/product/vision.md](docs/product/vision.md) |
| Features plan (epics, stories, acceptance criteria) | [docs/product/features-plan.md](docs/product/features-plan.md) |
| Roadmap & time management strategy | [docs/product/roadmap.md](docs/product/roadmap.md) |
| Live roadmap tracker | [ROADMAP.md](ROADMAP.md) / [GitHub milestones](https://github.com/anton-asnitsky/priority-hospitality-assessment/milestones) / [GitHub Project board](https://github.com/users/anton-asnitsky/projects/3) |
| UX flows & wireframes | [docs/product/ux/](docs/product/ux/README.md) |
| AI-DLC process, gates, setup | [docs/aidlc/README.md](docs/aidlc/README.md) |
| Agent teams, RACI, Definition of Done | [docs/teams/README.md](docs/teams/README.md) |
| Agent definitions | [.claude/agents/](.claude/agents) |
| Tech stack & rules (AI-DLC knowledge/memory) | [aidlc/spaces/default/](aidlc/spaces/default) |

## Tech stack
.NET 10 · ASP.NET Core · EF Core 10 · PostgreSQL 18 · React 19 + TypeScript + Vite ·
xUnit + Testcontainers · Vitest + Playwright · Docker Compose · GitHub Actions.

## Continuous integration
Every pull request to `main`, every push to `main` and a weekly scheduled run (Mondays, for advisories published after a merge) run [`.github/workflows/ci.yml`](.github/workflows/ci.yml):

| Job | What it does |
|-----|--------------|
| `changes` | Detects which stacks exist (a .NET solution at the root, `frontend/package-lock.json`) |
| `backend` | `dotnet restore`, `dotnet format --verify-no-changes`, build with warnings as errors, `dotnet test` with coverlet, ReportGenerator report with a job summary, fails if Domain or Application is under 80 % lines; uploads `coverage-backend` |
| `frontend` | `npm ci`, generated API client must match `docs/api/openapi.yaml`, AntD CSS extraction, `lint`, `typecheck`, `test:coverage` (with coverage thresholds and a job summary), `build` (with the `/search` bundle budget, 260 kB gzip JS); uploads `coverage-frontend` |
| `db` | `docker compose up --wait db`, then `db/tests/smoke.sh` checks PostgreSQL 18, the `booking` database and the least-privilege roles |
| `compose-smoke` | Builds the images (booking-api, frontend, gateway), `docker compose up --wait` (db, migrate, booking-api, frontend), then `scripts/compose-smoke.sh` through port 3000 (headers, availability, login, book, 409 on overlap, cancel, `X-Correlation-ID` echo and the matching JSON log line), readiness while the database is stopped, the Playwright E2E journeys (F-44), full mode through the gateway (`compose-smoke.sh` on port 8080 and `scripts/gateway-smoke.sh`, F-50), the availability cache (`scripts/cache-smoke.sh`, F-51), integration events with a broker outage (`scripts/messaging-smoke.sh`, F-52), the search rate limit (`scripts/rate-limit-smoke.sh`, F-46), the k6 smoke through the gateway (`tests/load/smoke.js`, F-63), a restart, and a non-root check; a Trivy gate fails on HIGH/CRITICAL image vulnerabilities that have a fix |
| `contracts-lint` | Redocly CLI lint of `docs/api/openapi.yaml` and `asyncapi validate` of `docs/api/asyncapi.yaml` (tools pinned in `tools/contracts`) |
| `security-scan` | gitleaks over the full git history (`.gitleaks.toml`; reviewed findings in `.gitleaksignore`), Trivy misconfiguration scan of the Dockerfiles, Trivy vulnerability scan of the NuGet and npm lock files (HIGH/CRITICAL with a fix fails). Scanner binaries are pinned and checksum-verified in `scripts/ci/install-scanners.sh` |
| `codeql (csharp, javascript-typescript, actions)` | CodeQL `security-extended`; results under the repository's Security tab |
| `dependency-review` | Pull requests only: fails when a change adds a dependency with a HIGH/CRITICAL advisory |
| `ci-gate` | Aggregates all jobs; **the only required status check on `main`** |

Deployment option B has its own workflow, [`.github/workflows/k8s.yml`](.github/workflows/k8s.yml), on pull requests
that touch it, nightly and on demand: `iac-lint` (`tofu fmt`, `terragrunt hcl fmt`, `tofu validate` per unit with the
committed provider lock files, `helm lint`, `kubeconform`) and `k8s-smoke` (`pwsh scripts/k8s.ps1 up`, then
`-Profile full` in place, the same `compose-smoke.sh` and `gateway-smoke.sh`, and `scripts/k8s-smoke.sh`: NetworkPolicy
negative tests such as frontend -> `db:5432` must time out, pod hardening, no dev-only secret, pricing and e-mail).

The load test has its own workflow, [`.github/workflows/load-test.yml`](.github/workflows/load-test.yml), on pull
requests that touch it and on demand (optionally with the 30-minute soak): `load-test` runs `scripts/load-test.sh` on
the full stack and puts the report in the job summary and the `load-test-results` artifact
([docs/quality/performance.md](docs/quality/performance.md)).

A stack job is skipped (and counts as passed) until that stack exists, so the
required check always reports. Run the contract lint locally with
`cd tools/contracts && npm ci && npm run lint`.

### Releases

Pushing a tag `vX.Y.Z` runs [`.github/workflows/release.yml`](.github/workflows/release.yml): the full CI
above, then both images for `linux/amd64` and `linux/arm64` after a Trivy gate, pushed to
`ghcr.io/<owner>/booking-api` and `ghcr.io/<owner>/frontend` (tags `X.Y.Z`, `X.Y`, `sha-<short>`, never
`latest`) with an SBOM, provenance and a signed build attestation, and finally a GitHub Release with the
backend and frontend coverage reports and the image digests. Pull requests that touch the release path
run the same build and scan without pushing.

```bash
git tag v1.0.0 && git push origin v1.0.0                                  # release
GHCR_OWNER=anton-asnitsky TAG=1.0.0 docker compose up -d --no-build --wait   # run the released images
gh attestation verify oci://ghcr.io/anton-asnitsky/booking-api:1.0.0 --owner anton-asnitsky
```

GHCR creates new packages as private; make `booking-api` and `frontend` public once (package settings)
so a reviewer can pull them without signing in.

## Development details

```bash
# Database: PostgreSQL 18 on 127.0.0.1:5432 (dev-only credentials, see .env.example)
cp .env.example .env              # optional, every variable has a dev-only default
docker compose up -d --wait db
sh db/tests/smoke.sh              # checks the database and roles
docker compose --profile "*" down -v   # stop everything and reset the data
```

The init script `db/init/01-create-databases.sh` creates database `booking` and two
roles (ADR 0018): `booking_migrator` (owns the schema, runs migrations) and
`booking_app` (the API's runtime role; table grants come from EF Core migrations).

```bash
# Schema + seed (EF Core migrations in src/Booking.Infrastructure/Persistence/Migrations),
# applied as booking_migrator (ConnectionStrings__BookingMigrator, dev-only default)
dotnet tool restore
dotnet ef database update --project src/Booking.Infrastructure
# After changing the model: add a migration and regenerate the idempotent script (CI checks both)
dotnet ef migrations add <Name> --project src/Booking.Infrastructure --output-dir Persistence/Migrations
dotnet build -c Release && sh db/generate-script.sh   # Git Bash on Windows
```

The seed holds the Grand Hotel's 12 rooms (101-104 Standard, 201-204 Deluxe, 301-304 Suite)
and the demo guests of `guest1` / `guest2` (fixed UUIDv7 ids). Integration tests start their own
PostgreSQL 18 with Testcontainers, run the same init script and migrations, and act as `booking_app`.

```bash
# Backend: Booking service (Clean Architecture, ADR 0003)
dotnet build                      # warnings are errors
dotnet test                       # unit + integration tests
dotnet run --project src/Booking.Api   # http://localhost:5080/health/live

# Frontend: React + TypeScript + Vite
cd frontend
npm ci
npm run dev                       # http://localhost:3000, /api proxied to :5080; sign in as guest1 / guest1-demo
npm run api:generate              # after changing docs/api/openapi.yaml: regenerate src/api/generated (Orval) and commit it
npm run styles:antd && npm run lint && npm run typecheck && npm run test:coverage && npm run build
```

| Path | Contents |
|------|----------|
| `Booking.slnx` | Solution; shared settings in `Directory.Build.props`, package versions in `Directory.Packages.props` (central package management, NuGet lock files) |
| `src/Booking.Domain` | Aggregates, value objects, domain errors - no references |
| `src/Booking.Application` | Use cases (hand-written command/query handlers) and ports - references Domain |
| `src/Booking.Infrastructure` | EF Core / Npgsql and other adapters - references Application |
| `src/Booking.Api` | ASP.NET Core composition root, ProblemDetails, health (`/health/live`, `/health/ready`) |
| `tests/Booking.UnitTests` | xUnit v3 + Shouldly; architecture tests enforce the dependency rule (NetArchTest) |
| `tests/Booking.IntegrationTests` | `WebApplicationFactory` API tests (Testcontainers PostgreSQL from F-10) |
| `src/Gateway`, `tests/Gateway.IntegrationTests` | YARP edge gateway (F-50, full mode) and its tests against a fake upstream |
| `src/Analytics.Api`, `tests/Analytics.*Tests` | analytics-api read side (F-68, full mode): booking events -> `BookingFacts` -> dashboard reports |
| `src/Loyalty.Api`, `tests/Loyalty.*Tests` | loyalty-api (F-71, full mode): booking events -> points ledger and tiers -> `LoyaltyTierChanged` |
| `frontend/` | Vite + React 19 + strict TypeScript, Ant Design 6 (zero-runtime CSS), React Router, TanStack Query with an Orval-generated client, i18next, React Hook Form + Zod; ESLint + Prettier, Vitest + Testing Library + MSW |

### Demo users (mock authentication, A-05 / ADR 0014)
`POST /api/auth/token` with `{"username": "...", "password": "..."}` returns a 30-minute bearer token.
These passwords are public on purpose (demo only; stored as PBKDF2 hashes in `appsettings.json`).

| Username | Password | Role | Guest |
|----------|----------|------|-------|
| `guest1` | `guest1-demo` | Guest | Avery Demo (`0193f1c2-8d4e-7b3a-9f10-2c4d6e8fa1b3`) |
| `guest2` | `guest2-demo` | Guest | Jordan Demo (`0193f1c2-9a7b-7c3d-8e5f-6a7b8c9d0e1f`) |
| `staff` | `staff-demo` | Staff (Grand Hotel, `hotel_ids` `["1"]`) | - |
| `staff2` | `staff2-demo` | Staff (Red Sea Resort, `hotel_ids` `["2"]`) | - |
| `admin` | `admin-demo` | Admin | - |

Every endpoint needs a token unless it is explicitly anonymous (token, availability, hotel list, health).
Tokens are signed with ES256 (F-50, ADR 0014). The private key is an EC P-256 PEM in `Jwt__SigningKey`
(`JWT_SIGNING_KEY` in `.env`), or, when that is empty, a key booking-api generates at start-up (compose and
Development do this, so no key is committed and tokens end with the container). Anything else, an HS256
secret included, stops start-up. The public key is at booking-api's internal `GET /.well-known/jwks.json`,
which the gateway reads; it is not routed publicly. The token endpoint allows 5 attempts per minute per IP and per username,
so 5 wrong passwords lock that demo user out for up to a minute (accepted demo risk RR-01).

### Room availability

`GET /api/rooms/availability?checkin=2027-01-10&checkout=2027-01-13` is anonymous and returns the
Active rooms that are free for every night, priced at $100 per night (A-02). Check-in may be at most
18 months ahead and a stay at most 30 nights. It is backed by the
database function `available_rooms` (plan and rules in `docs/architecture/data-model.md`).

The search is rate limited (F-46, ADR 0016): 30 searches a minute per client IP, or 60 a minute per user
when signed in, in a sliding window. Past that the API answers 429 `rate_limited` with `Retry-After`, and
the search page says how long to wait and keeps Retry disabled, counting down, until then. Behind the frontend's nginx the client IP is the browser's:
booking-api trusts `X-Forwarded-For` only from the frontend's fixed address on the `edge` network
(`FRONTEND_EDGE_IP`, `ForwardedHeaders__KnownProxies__0`) and takes only the last hop; with no trusted
proxy configured the header is ignored. Limits are set under `RateLimiting:AvailabilitySearch`.

### Booking a room

`POST /api/bookings {roomId, checkIn, checkOut}` with a Guest token books for the guest in the token
and answers 201 with a `Location` header. Staff and Admin pass `guestId`. An overlapping booking is a
409 `room_unavailable`, decided by the database's exclusion constraint, so two simultaneous requests
for the same room and dates never both succeed.

Send an `Idempotency-Key: <uuid>` header to make a retry safe (F-52): repeating the request with the same key and body
within 24 hours returns the first booking instead of a 409, even when the retries arrive at the same time, and the
same key with a different body is a 422 `idempotency_key_reused`.

### Errors and validation

Every error is an RFC 9457 `application/problem+json` response with a stable `code` and the `traceId`
(see `docs/api/openapi.yaml`). Validation errors are `ValidationProblemDetails`: `errors` holds the messages
and `errorCodes` the stable codes per camelCase field (for example `checkOut: [checkout_after_checkin]`).
Unexpected failures are a 500 `internal_error` without details; the exception is in the server log under the same `traceId`.

### Logs and correlation IDs

The API writes one compact JSON (CLEF) object per line to stdout (`docker compose logs booking-api`).
Every line carries `service.name` and, inside a request, `correlation.id`. Send `X-Correlation-ID`
(1 to 64 letters, digits or hyphens) to choose the id; anything else is replaced by a new UUIDv7. The
response always echoes the id in `X-Correlation-ID`, errors included, and audit rows store it in
`AuditLog.CorrelationId`. Each request is logged once with method, path (no query string), status and
duration; health probes are logged at `Verbose`, so they stay out of the default output. Levels are set
in the `Serilog` section of `appsettings.json` (or `Serilog__MinimumLevel__Default` in compose). Keep the
`Microsoft.AspNetCore` override at `Warning` or higher outside Development: its `Information` lines log full
URLs, query strings included.

Stay dates are checked against "today" in the hotel's time zone, `Hotel__TimeZone` (IANA id, default
`Asia/Jerusalem` in `appsettings.json`, D-09). The API refuses to start when the zone is missing or unknown.

To work on the project with AI-DLC in Claude Code:

```powershell
irm https://github.com/awslabs/aidlc-workflows/releases/latest/download/install.ps1 | iex
./scripts/setup-aidlc.ps1
claude   # then: /aidlc mvp Build the platform described in docs/product/vision.md
```

## License
MIT - see [LICENSE](LICENSE).

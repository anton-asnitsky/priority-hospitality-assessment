# Priority Hospitality - Hotel Booking Platform

[![CI](https://github.com/anton-asnitsky/priority-hospitality-assessment/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/anton-asnitsky/priority-hospitality-assessment/actions/workflows/ci.yml)

Take-home assessment for Priority Hospitality: a hotel booking platform with a
**.NET / EF Core Booking microservice** and a **React** frontend, delivered with
the **AWS AI-Driven Development Life Cycle (AI-DLC)** by agent-based teams.

> **Status:** project set up; Ideation/Inception artifacts awaiting approval.
> Track progress in [ROADMAP.md](ROADMAP.md).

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

## Tech stack (proposed)
.NET 10 · ASP.NET Core · EF Core 10 · PostgreSQL 18 · React 19 + TypeScript + Vite ·
xUnit + Testcontainers · Vitest + Playwright · Docker Compose · GitHub Actions.

## Continuous integration
Every pull request to `main` and every push to `main` runs [`.github/workflows/ci.yml`](.github/workflows/ci.yml):

| Job | What it does |
|-----|--------------|
| `changes` | Detects which stacks exist (a .NET solution at the root, `frontend/package-lock.json`) |
| `backend` | `dotnet restore`, `dotnet format --verify-no-changes`, build with warnings as errors, `dotnet test` with coverlet; uploads `coverage-backend` |
| `frontend` | `npm ci`, generated API client must match `docs/api/openapi.yaml`, AntD CSS extraction, `lint`, `typecheck`, `test:coverage`, `build` (with the `/search` bundle budget, 260 kB gzip JS); uploads `coverage-frontend` |
| `db` | `docker compose up --wait db`, then `db/tests/smoke.sh` checks PostgreSQL 18, the `booking` database and the least-privilege roles |
| `contracts-lint` | Redocly CLI lint of `docs/api/openapi.yaml` and `asyncapi validate` of `docs/api/asyncapi.yaml` (tools pinned in `tools/contracts`) |
| `ci-gate` | Aggregates all jobs; **the only required status check on `main`** |

A stack job is skipped (and counts as passed) until that stack exists, so the
required check always reports. Run the contract lint locally with
`cd tools/contracts && npm ci && npm run lint`.

## Getting started
Prerequisites: [.NET SDK 10](https://dotnet.microsoft.com/download) (pinned by `global.json`)
and Node.js 24 LTS (22.12+ works), and Docker with Compose v2.20+.

```bash
# Database: PostgreSQL 18 on 127.0.0.1:5432 (dev-only credentials, see .env.example)
cp .env.example .env              # optional, every variable has a dev-only default
docker compose up -d --wait db
sh db/tests/smoke.sh              # checks the database and roles
docker compose down -v            # stop and reset the data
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
| `frontend/` | Vite + React 19 + strict TypeScript, Ant Design 6 (zero-runtime CSS), React Router, TanStack Query with an Orval-generated client, i18next, React Hook Form + Zod; ESLint + Prettier, Vitest + Testing Library + MSW |

### Demo users (mock authentication, A-05 / ADR 0014)
`POST /api/auth/token` with `{"username": "...", "password": "..."}` returns a 30-minute bearer token.
These passwords are public on purpose (demo only; stored as PBKDF2 hashes in `appsettings.json`).

| Username | Password | Role | Guest |
|----------|----------|------|-------|
| `guest1` | `guest1-demo` | Guest | Avery Demo (`0193f1c2-8d4e-7b3a-9f10-2c4d6e8fa1b3`) |
| `guest2` | `guest2-demo` | Guest | Jordan Demo (`0193f1c2-9a7b-7c3d-8e5f-6a7b8c9d0e1f`) |
| `staff` | `staff-demo` | Staff | - |
| `admin` | `admin-demo` | Admin | - |

Every endpoint needs a token unless it is explicitly anonymous (token, availability, health).
The signing key comes from `Jwt__SigningKey`; the dev key in `appsettings.Development.json` is
refused outside Development. The token endpoint allows 5 attempts per minute per IP and per username,
so 5 wrong passwords lock that demo user out for up to a minute (accepted demo risk RR-01).

### Room availability

`GET /api/rooms/availability?checkin=2027-01-10&checkout=2027-01-13` is anonymous and returns the
Active rooms that are free for every night, priced at $100 per night (A-02). Check-in may be at most
18 months ahead and a stay at most 30 nights. It is backed by the
database function `available_rooms` (plan and rules in `docs/architecture/data-model.md`).

### Booking a room

`POST /api/bookings {roomId, checkIn, checkOut}` with a Guest token books for the guest in the token
and answers 201 with a `Location` header. Staff and Admin pass `guestId`. An overlapping booking is a
409 `room_unavailable`, decided by the database's exclusion constraint, so two simultaneous requests
for the same room and dates never both succeed.

### Errors and validation

Every error is an RFC 9457 `application/problem+json` response with a stable `code` and the `traceId`
(see `docs/api/openapi.yaml`). Validation errors are `ValidationProblemDetails`: `errors` holds the messages
and `errorCodes` the stable codes per camelCase field (for example `checkOut: [checkout_after_checkin]`).
Unexpected failures are a 500 `internal_error` without details; the exception is in the server log under the same `traceId`.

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

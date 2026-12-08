# Project-Level Rules

> Project-specific specialisation and corrections. Loaded after `org.md` and
> `team.md` as strict-additive guidance (AI-DLC memory layer).
> Seeded at project setup (2026-12-06); Practices Discovery affirms or amends.

## Way of Working

- GitHub Flow: short-lived `feature/F-xx-short-name` (or `fix/`, `chore/`,
  `docs/`) branches from `main`; every change lands through a pull request.
- PRs are small, link their issue (`Closes #n`), and are **squash-merged**.
- Conventional Commits (`feat(booking): ...`, `fix(api): ...`, `docs: ...`).
- Every unit of work is an issue `[F-xx]` in a GitHub milestone (`M0`..`M7`);
  `ROADMAP.md` is the human-readable tracker and is updated on merge.
- **Integration branch**: main

## Walking Skeleton

Milestone M0 delivers a walking skeleton: .NET solution + React app + PostgreSQL
in docker-compose + CI building and testing both, with one end-to-end call
(`GET /api/rooms/availability`) wired before feature work starts.

## Testing Posture

Test pyramid: domain/application unit tests (xUnit) first; API integration tests
on real PostgreSQL (Testcontainers) for every endpoint incl. negative paths;
Playwright E2E for the three critical journeys. Coverage report on every CI run.

## Guard Policy

strict

## Deployment

Local deployment for the assessment, two options with the same images and the
same environment variables: **Docker Compose** (`docker compose up`, option A,
the default and source of truth for the mandatory stack) or a **local Kubernetes
cluster (kind) provisioned with Terragrunt + OpenTofu/Terraform** (option B,
`pwsh scripts/k8s.ps1 up`, ADR 0020); the reviewer chooses. Images are published
to GHCR on `v*` tags. No paid cloud resources without a human decision.

## Code Style

- .NET: `.editorconfig` + analyzers, warnings as errors, file-scoped namespaces,
  `async` + `CancellationToken` end to end, records for DTOs.
- TypeScript: strict mode, ESLint + Prettier, function components + hooks.

## Tech Stack

See `aidlc/spaces/default/knowledge/aidlc-shared/technical-environment.md`.
.NET 10 + EF Core 10 + PostgreSQL 18; React 19 + TypeScript + Vite.

## Decided

- DECIDED: Database is PostgreSQL (assignment allows SQL Server/PostgreSQL) (Stage intent-capture, 2026-12-06)
- DECIDED: Mandatory scope (M1-M3) ships before any bonus milestone (Stage scope-definition, 2026-12-06)
- DECIDED: All 25 bonuses (B-01..B-25) are in the product scope, delivered as milestones M4-M7 after the mandatory scope (Stage scope-definition, 2026-12-06)
- DECIDED: Team structure = Product, Architecture, Development, DevOps, DBA, Security + AI-DLC steward (Stage team-formation, 2026-12-06)
- DECIDED: Gate G1 (vision, scope, team formation) approved by Anton (Stage approval-handoff, 2026-12-06)
- DECIDED: No MassTransit; messaging uses RabbitMQ with the official RabbitMQ.Client and an in-house transactional outbox/inbox behind IMessagePublisher / IIntegrationEventHandler (ADR 0006, D-01) (Human decision, 2026-12-06)
- DECIDED: Ant Design (AntD) is the React component library (ADR 0009, D-13) (Human decision, 2026-12-06)
- DECIDED: The React SPA API client is generated from OpenAPI with Orval (TanStack Query hooks, Zod, MSW); Kiota not used for the SPA (Human decision, 2026-12-06)
- DECIDED: Observability is full OpenTelemetry (traces, metrics, logs); the first exporter is text files (OTel Collector file exporter, OTLP JSON lines); a Datadog exporter is supported but not configured (off by default, enabled only by configuration + DD_API_KEY); no Grafana/LGTM or Aspire dashboard (ADR 0012, D-07) (Human decision, 2026-12-06; amended at G2 by D-19: an opt-in Aspire dashboard viewer profile is allowed, files stay the default)
- DECIDED: A second deployment option - a locally running Kubernetes cluster provisioned with Terragrunt/Terraform IaC - lives alongside Docker Compose and the reviewer chooses which one to use; Compose stays the default for the mandatory stack, both use the same images and configuration (ADR 0020, D-20) (Human decision, 2026-12-06)
- DECIDED: Integration events are described by an AsyncAPI 3.0 document (`docs/api/asyncapi.yaml`) whose payloads `$ref` the JSON Schemas; CloudEvents mapped, not adopted (ADR 0019, D-16) (Human direction, 2026-12-06)
- DECIDED: Gate G2 (architecture, domain design, units, contracts) approved by Anton; ADRs 0003-0020 Accepted as a set with the outcomes below (D-12) (Stage G2 approval, 2026-12-06)
- DECIDED: No MediatR; command/query handlers are hand-written behind application ports (ADR 0003, D-02) (Stage G2 approval, 2026-12-06)
- DECIDED: `Guests.Id` and `Bookings.Id` are UUIDv7; rooms and hotels keep integer ids (ADR 0017, D-03) (Stage G2 approval, 2026-12-06)
- DECIDED: Another guest's booking or history returns 403 (not 404) (D-04, RR-06) (Stage G2 approval, 2026-12-06)
- DECIDED: If Pricing is unavailable the booking is created at the static $100/night fallback, recorded as `PriceSource = Fallback` and metered; no 503 (ADR 0008, D-05) (Stage G2 approval, 2026-12-06)
- DECIDED: The AWS cloud target is documentation only; no paid cloud deployment (ADR 0011, D-06) (Stage G2 approval, 2026-12-06)
- DECIDED: `Idempotency-Key` on `POST /api/bookings` is implemented in M5 together with the outbox; documented as optional before (D-08) (Stage G2 approval, 2026-12-06)
- DECIDED: Time ("UTC in DB, Hotels timezone in UI"): all timestamps are `timestamptz` stored in UTC; stay dates (check-in/out) are calendar dates; the UI displays and validates dates in the hotel's time zone, and the API applies the same hotel-zone "today" rule so UI and API agree (config for Hotel 1, `Hotels.TimeZone` from M7) (D-09) (Stage G2 approval, 2026-12-06)
- DECIDED: Two additional deployables: `analytics-api` (M6) and `loyalty-api` (M7); preferences and multi-property stay modules of Booking (ADR 0004, D-10) (Stage G2 approval, 2026-12-06)
- DECIDED: Residual risks RR-01..RR-17 accepted as documented in the threat model section 6, with their revisit triggers (D-11) (Stage G2 approval, 2026-12-06)
- DECIDED: Residual risk RR-18 (F-50 full-mode edge gaps: loopback API port, internal HTTP JWKS, per-process ephemeral key) accepted as documented in the threat model section 6, with its revisit trigger (Anton, decision card, 2026-12-07)
- DECIDED: Residual risk RR-19 (F-52 published demo service-client secret `dev-only-notification-client`, refused outside Development unless `ALLOW_DEMO_CLIENT_SECRET` is true) accepted as documented in the threat model section 6, with its revisit trigger (Anton, project thread, 2026-12-07)
- DECIDED: RR-19 extended to the F-53 `pricing` demo client `dev-only-pricing-client` (scope `rooms.read`, room reference data only), same guard and revisit trigger (Anton, decision card, 2026-12-07)
- DECIDED: CSS nonce fallback pre-approved: if AntD zero-runtime mode still injects `<style>`, the frontend nginx emits a per-response style nonce; `'unsafe-inline'` for styles stays forbidden (ADR 0016 / 0009, D-14) (Stage G2 approval, 2026-12-06)
- DECIDED: .NET service-to-service HTTP clients are Kiota C# clients from M5 (booking-api -> pricing-api, notification-worker -> booking `/internal/*`), generated from provider-owned OpenAPI documents and wrapped behind the existing ports; Kiota retry/redirect handlers off, resilience per ADR 0008 (ADR 0008, D-15) (Stage G2 approval, 2026-12-06)
- DECIDED: Data access stays EF Core LINQ + SaveChanges for aggregates with a tested per-table grant matrix for `booking_app`; PostgreSQL routines only for set-based reads and infrastructure (`available_rooms` M1, `outbox_claim` M5), `SECURITY INVOKER` by default; Npgsql auto-prepare + EF compiled queries on hot paths; sealing all access behind routines rejected, write sealing via EF Core stored-procedure mapping kept as an upgrade path (ADR 0018, D-17) (Stage G2 approval, 2026-12-06)
- DECIDED: Logging keeps Serilog (JSON console to stdout + `Serilog.Sinks.OpenTelemetry` to the collector); correlation id via LogContext enricher, PII redaction via destructuring policies; traces and metrics via the OpenTelemetry SDK (ADR 0012, D-18 - deviation from the ILogger -> OTel recommendation) (Stage G2 approval, 2026-12-06)
- DECIDED: B-25 dashboards: Datadog dashboards and monitors as code + file-based telemetry report, plus an opt-in local Aspire dashboard viewer (compose profile `viewer`, localhost-only, fed by the same collector); the file exporter stays the default (ADR 0012, D-19) (Stage G2 approval, 2026-12-06)
- DECIDED: ECS Fargate stays the reference cloud target; EKS is documented as a variant (ADR 0020 / 0011, D-21) (Stage G2 approval, 2026-12-06)
- DECIDED: OpenTofu is the pinned IaC binary under Terragrunt; modules stay Terraform-compatible (ADR 0020, D-22) (Stage G2 approval, 2026-12-06)
- DECIDED: `k8s-smoke` runs on deploy-path PRs + nightly + manual; `iac-lint` on every PR touching `deploy/k8s/**` (ADR 0020, D-23) (Stage G2 approval, 2026-12-06)
- DECIDED: Deployment option B (kind + Terragrunt + OpenTofu + umbrella Helm chart, F-47) is delivered after M5, not in M4 (ADR 0020, D-24 - deviation from the M4 recommendation) (Stage G2 approval, 2026-12-06)
- DECIDED: Test assertions use **Shouldly** (BSD-3); FluentAssertions v8+ is commercially licensed and not used (F-01, PR #55) (Human decision, 2026-12-06)
- DECIDED: xUnit v3 test projects run through the **VSTest** runner (`IsTestingPlatformApplication=false`) so `dotnet test --collect "XPlat Code Coverage"` + coverlet and trx keep working on the .NET 10 SDK; revisit when CI moves to Microsoft.Testing.Platform (F-01, PR #55) (Human decision, 2026-12-06)
- DECIDED: Frontend pins **TypeScript 6.0.x** until typescript-eslint supports TypeScript 7 (F-01, PR #55) (Human decision, 2026-12-06)
- DECIDED: Booking horizon: check-in at most **18 months** after the hotel's today, enforced by the API (`checkin_too_far`) as the SPA date picker already does (F-12, PR #65) (Human decision, 2026-12-07)

- DECIDED: The last day to change a booking (F-14 `PUT`) is the **day before check-in** in the hotel's time zone (D-09). From the check-in day, or once the booking is not `Confirmed`, the API returns 409 `booking_not_modifiable`. Cancellation (F-15) uses the same cutoff (Human decision, 2026-12-07)
- DECIDED: Cancellation (F-15 `DELETE`) follows the same cutoff as changes: the last day to cancel is the **day before check-in** in the hotel's time zone; from the check-in day, or once not `Confirmed`, the API returns 409 `booking_not_modifiable`. Cancelling an already cancelled booking returns 204 with no new audit row (Human decision, 2026-12-07)
- DECIDED: The `/search` initial JS budget is **220 kB gzip** (was 150 kB). The F-20 shell measured 208 kB with the approved stack (React DOM, AntD, React Router, i18next), so the stack stays and `npm run build` enforces the new limit; CSS stays at 50 kB (Human decision, 2026-12-07)
- DECIDED: The `/search` initial JS budget is raised again to **260 kB gzip**. The real F-21 page measures 243 kB: React Hook Form and Zod add about 26 kB to the 208 kB shell, and without them it would still be about 225 kB. The form stack stays (Human decision, 2026-12-07)
- DECIDED: RR-20 (telemetry files and CI artifacts readable by whoever can read the folder, demo data only) and RR-21 (unauthenticated OTLP ingest into the local collector) are **accepted** (Anton, 2026-12-08, F-64 security review). Revisit when real personal data or a shared or hosted environment is involved: no file exporter or telemetry artifacts, and collector authentication per service.
- DECIDED: RR-30 (F-70 consent to keep dietary restrictions recorded as a timestamp only: no wording version, no consent/withdrawal history) is **accepted** (Anton, decision card, 2026-12-08). Revisit before real personal data or when the consent wording changes: store the consent text version and a consent/withdrawal log.
- DECIDED: RR-33 (F-71 points for booked, not stayed, nights), RR-34 (F-71 adjustments by one Admin, no idempotency key, actor kept as a role in the ledger) and RR-35 (F-71 loyalty data exported by loyalty-api, not in the booking export) are **accepted** (Anton, project thread, 2026-12-08), with the revisit triggers in the threat model section 6.

## Proposed (not decided)

None open after G2 (2026-12-06); D-17..D-19 and D-21..D-24 moved to Decided.

## Forbidden

- NEVER commit secrets, real `.env` files or connection strings with passwords (seeded 2026-12-06 - affirm at Practices Discovery)
- NEVER edit a migration that has been merged to `main` (seeded 2026-12-06 - affirm at Practices Discovery)
- NEVER use the EF Core InMemory provider for integration tests (seeded 2026-12-06 - affirm at Practices Discovery)

## Mandated

- ALWAYS start a task with `scripts/task.ps1 start F-xx` (Status In Progress + Started At) before any work on it (seeded 2026-12-06 - affirm at Practices Discovery)
- ALWAYS end a task with `scripts/task.ps1 end F-xx` (Status Done + Ended At + Actual (h)) when it is merged (seeded 2026-12-06 - affirm at Practices Discovery)
- ALWAYS commit EF Core migrations and regenerate `db/scripts/booking.sql` with them (seeded 2026-12-06 - affirm at Practices Discovery)
- ALWAYS return RFC 7807 ProblemDetails for errors (seeded 2026-12-06 - affirm at Practices Discovery)
- ALWAYS link a PR to an `[F-xx]` issue and keep the OpenAPI contract in sync (seeded 2026-12-06 - affirm at Practices Discovery)

## Corrections

<!-- Project-specific corrections from human feedback. -->
<!-- Format: NEVER/ALWAYS [behavior] (learned [date]) -->

## Scope Overrides

<!-- Custom scope rules for this project. -->

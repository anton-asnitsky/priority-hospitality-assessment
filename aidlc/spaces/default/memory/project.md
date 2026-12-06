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
- DECIDED: Observability is full OpenTelemetry (traces, metrics, logs); the first exporter is text files (OTel Collector file exporter, OTLP JSON lines); a Datadog exporter is supported but not configured (off by default, enabled only by configuration + DD_API_KEY); no Grafana/LGTM or Aspire dashboard (ADR 0012, D-07) (Human decision, 2026-12-06)
- DECIDED: A second deployment option - a locally running Kubernetes cluster provisioned with Terragrunt/Terraform IaC - lives alongside Docker Compose and the reviewer chooses which one to use; Compose stays the default for the mandatory stack, both use the same images and configuration (ADR 0020, D-20) (Human decision, 2026-12-06)

## Proposed (not decided)

- PROPOSED: Data access stays EF Core LINQ + SaveChanges for aggregates with a tested per-table grant matrix for `booking_app`; PostgreSQL routines only for set-based reads and infrastructure (availability function M1, outbox claim M5), `SECURITY INVOKER` by default; sealing all access behind routines is not recommended, sealing writes via EF Core stored-procedure mapping kept as an upgrade path (ADR 0018, in answer to Anton's "consider" direction) (dba-tech-leader, 2026-12-06 - awaiting Anton at G2, D-17)
- PROPOSED: Logging goes through ILogger -> OpenTelemetry logs (built-in JSON console to stdout + OTLP); Serilog removed from the allow-list; collector not part of the mandatory stack (ADR 0012) (arch-cloud-architect, 2026-12-06 - awaiting Anton at G2, D-18)
- PROPOSED: B-25 dashboards are answered by Datadog dashboards and monitors as code plus a file-based telemetry report; no local dashboard UI (ADR 0012) (arch-cloud-architect, 2026-12-06 - awaiting Anton at G2, D-19)
- PROPOSED: Deployment option B uses kind + Terragrunt 1.1 + OpenTofu (Terraform-compatible HCL) + one umbrella Helm chart, official images only, plain StatefulSets instead of operators, YARP via NodePort (Envoy Gateway optional); ECS Fargate stays the reference cloud target with EKS documented as a variant; k8s-smoke CI on path-filtered PRs + nightly; delivered as F-47 in M4 (ADR 0020) (arch-cloud-architect, 2026-12-06 - awaiting Anton at G2, D-21..D-24)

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

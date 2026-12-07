# Technical environment - Priority Hospitality hotel booking platform

> AI-DLC team knowledge: every stage reads this file. Owned by the Dev Tech
> Leader; changes go through an ADR in `docs/architecture/adr/`.
> Status: **approved baseline** - approved by Anton at gate **G2**, 2026-12-06
> (decisions D-01..D-24 in `docs/architecture/README.md`).

## 1. Languages and versions
| Area | Choice | Notes |
|------|--------|-------|
| Backend | C# on **.NET 10 (LTS)**, ASP.NET Core Web API | `Nullable` + `TreatWarningsAsErrors` on |
| ORM | **Entity Framework Core 10** + Npgsql provider | Code-first migrations, committed. Data access (ADR 0018, D-17 approved at G2 2026-12-06): LINQ + `SaveChanges` for aggregates; PostgreSQL routines only for set-based reads / infrastructure (`available_rooms` M1, `outbox_claim` M5), `SECURITY INVOKER`, DDL via `migrationBuilder.Sql`; runtime role `booking_app` with a tested per-table grant matrix; Npgsql auto-prepare + EF compiled queries on hot paths |
| Database | **PostgreSQL 18** (Docker) | Assignment allows SQL Server or PostgreSQL; PostgreSQL chosen for range types / exclusion constraints and a free cross-platform container |
| Frontend | **TypeScript (strict)** + **React 19**, **Vite** | SPA |
| Node | **Node.js 24 LTS**, npm | lock file committed |

## 2. Package managers
NuGet with Central Package Management (`Directory.Packages.props`); npm.

## 3. Frameworks and libraries (allow list)
- API: ASP.NET Core (controllers), Swashbuckle or `Microsoft.AspNetCore.OpenApi` + Swagger UI / Scalar.
- Validation: FluentValidation. Errors: RFC 7807 `ProblemDetails`.
- Logging (human decision at G2 2026-12-06, D-18, ADR 0012): **Serilog**
  (`Serilog.AspNetCore`, application code logs through `ILogger<T>` /
  `[LoggerMessage]`) with the compact JSON formatter to stdout and
  **`Serilog.Sinks.OpenTelemetry`** (OTLP to the collector when
  `OTEL_EXPORTER_OTLP_ENDPOINT` is set); `correlation.id` pushed into
  `LogContext` by middleware (`Enrich.FromLogContext`), trace/span ids from the
  active `Activity`; PII redaction via destructuring policies + `[NotLogged]`-style
  masking of e-mail, phone, names and tokens.
- Service-to-service HTTP clients (human decision at G2 2026-12-06, D-15, ADR 0008):
  **Kiota C#** from M5 (`Microsoft.Kiota.Bundle`, MIT) generated from
  provider-owned OpenAPI documents and wrapped behind application ports
  (e.g. `PricingServiceClient : IPricingProvider`); Kiota retry/redirect
  handlers not attached, resilience via `Microsoft.Extensions.Http.Resilience`
  (ADR 0008). The SPA keeps Orval.
- Observability (human decision 2026-12-06, D-07, ADR 0012): **full OpenTelemetry**
  (traces, metrics, logs) via the OpenTelemetry .NET SDK (`OpenTelemetry.Extensions.Hosting`,
  OTLP exporter, ASP.NET Core / HttpClient / runtime instrumentation, `Npgsql`
  tracing, StackExchange.Redis instrumentation pinned beta; no EF Core
  instrumentation) -> **OpenTelemetry Collector contrib** (pinned) whose first
  exporter is the **file exporter** (OTLP JSON lines, 14-day rotation).
  **Datadog exporter + connector: supported but not configured** (collector
  config fragment, enabled only with `DD_API_KEY`). Optional local viewer
  (D-19, G2 2026-12-06): **Aspire dashboard** standalone container
  (`mcr.microsoft.com/dotnet/aspire-dashboard`, pinned tag, MIT) in the opt-in
  compose profile `viewer`, fed by the same collector, bound to `127.0.0.1`
  only; never in the default stacks. No Grafana/LGTM containers.
- Auth: `Microsoft.AspNetCore.Authentication.JwtBearer` (mock issuer, demo users).
- Health: `Microsoft.Extensions.Diagnostics.HealthChecks` (+ `AspNetCore.HealthChecks.NpgSql`).
- Rate limiting: built-in `Microsoft.AspNetCore.RateLimiting`.
- Gateway (bonus): **YARP**. Cache (bonus): **Redis** via `IDistributedCache`/`HybridCache`.
  Messaging (bonus): **RabbitMQ** via the official **`RabbitMQ.Client` 7.x**
  (Apache-2.0 / MPL-2.0) with an in-house transactional outbox / inbox
  (`BuildingBlocks.Messaging`, ADR 0006). **No MassTransit** (human decision,
  2026-12-06). Mock SMTP (bonus): **Mailpit**, sent with **MailKit** (MIT; F-52 - `System.Net.Mail.SmtpClient`
  is not recommended by Microsoft for new code). Kiota CLI pinned in `dotnet-tools.json` (`scripts/generate-clients.sh`).
  Contracts: **OpenAPI 3.1** (`docs/api/openapi.yaml`) for HTTP and **AsyncAPI 3.0**
  (`docs/api/asyncapi.yaml`, ADR 0019) for events, payloads as JSON Schema; both linted in CI
  (`@asyncapi/cli` pinned, CI only).
- Frontend: **Ant Design 6** (`antd`, `@ant-design/icons`; component library,
  human decision 2026-12-06) themed by design tokens via `ConfigProvider` in
  zero-runtime mode with build-time CSS (`@ant-design/static-style-extract`);
  React Router, TanStack Query, Orval, **React Hook Form + Zod** for form state
  and validation (AntD `Form.Item` for layout only, no AntD `rules`), dayjs
  (AntD date pickers), i18next + AntD `direction`/`he_IL` (bonus RTL). ADR 0009.

## 4. Deployment model
**Local only** for the assessment, two options running the **same images and
the same environment variables** (no application code knows which one is used):

- **Option A - Docker Compose (default)**, source of truth for the mandatory
  stack: `docker compose up` (core) / `docker compose --env-file deploy/full.env up` (full).
- **Option B - local Kubernetes** (human decision 2026-12-06, D-20, ADR 0020; delivered after M5, D-24):
  kind cluster provisioned by **Terragrunt** driving **OpenTofu** (Terraform-compatible
  HCL), one umbrella Helm chart (`deploy/k8s/charts/hotel`) + a data chart,
  official upstream images, NetworkPolicies mirroring the compose networks:
  `pwsh scripts/k8s.ps1 up [-Profile core|full] [-Datadog] [-Viewer]`, or
  `terragrunt run --all apply` in `deploy/k8s/live/local`.

CI/CD on GitHub Actions; images published to GHCR on version tags. No paid
cloud resources unless the human decides otherwise (reference cloud: ECS Fargate,
documentation only - D-06; EKS documented as a variant - D-21, both decided at G2
2026-12-06). Option B is delivered as F-47 **after M5** (D-24); Compose is the
only deployment path until then.

### 4.1 Deployment tooling (option B, after M5; pinned in `deploy/k8s/versions.hcl`)
| Tool | Version (baseline 2026-12) | Notes |
|------|----------------------------|-------|
| kind | v0.33.x; node image `kindest/node:v1.37.x` pinned by digest | Default CNI (kindnet) enforces NetworkPolicy |
| kubectl | 1.37.x | Within one minor of the node |
| OpenTofu | 1.13.x (default binary, D-22) | State encryption on; Terraform 1.17.x supported via `TG_TF_PATH=terraform` (plaintext local state, warning) |
| Terragrunt | 1.1.x | `terragrunt run --all <cmd>`; explicit units `cluster`, `platform`, `data`, `observability`, `apps` |
| Helm CLI | 4.x | Chart development and CI lint only; apply via the Terraform `helm` provider 3.x |
| Providers | `tehcyx/kind`, `hashicorp/kubernetes` 3.x, `hashicorp/helm` 3.x, `hashicorp/random` | Versions pinned; `.terraform.lock.hcl` committed with hashes for linux, windows and darwin |
| Optional edge | Envoy Gateway 1.10.x (Gateway API) | Off by default; YARP stays the application gateway (ADR 0010) |
| Host | Docker Desktop (WSL2 on Windows) or Docker Engine; PowerShell 7 | Docker memory 4 GB core / 8 GB full |

## 5. Test frameworks
- Backend: xUnit v3 (VSTest runner), **Shouldly** (FluentAssertions v8+ is commercial - Anton, 2026-12-06), NSubstitute,
  `WebApplicationFactory` + **Testcontainers** (PostgreSQL) for integration tests,
  coverlet + ReportGenerator for coverage.
- Frontend: Vitest, React Testing Library, MSW; Playwright for E2E.
- Load: k6.
- Coverage target: domain + application layers >= 80 % lines; overall reported.

## 6. Prohibited
| Prohibited | Reason | Use instead |
|------------|--------|-------------|
| EF Core InMemory provider for integration tests | Doesn't enforce constraints/transactions -> false confidence on double-booking | Testcontainers PostgreSQL |
| Committing secrets / real `.env` | Public repository | `.env.example` + user-secrets / env vars |
| JWT in `localStorage` | XSS token theft | In-memory token (demo) |
| Returning exception details / stack traces | Information disclosure | ProblemDetails with `traceId` |
| AutoMapper-style reflection mappers in domain | Hidden coupling, hard to review | Explicit mapping extensions |
| Editing a merged migration | Breaks deployed databases | New migration |
| `float`/`double` for money | Rounding errors | `decimal` / `numeric(10,2)` |
| MassTransit | Human decision 2026-12-06 (v9+ is commercially licensed; v8 support window ends 2026) | `RabbitMQ.Client` + in-house outbox/inbox (ADR 0006) |
| Vendor telemetry agents or SDKs in service images (`dd-trace-dotnet`, Datadog RUM, App Insights SDK) | Human decision 2026-12-06 (D-07): full OpenTelemetry; Datadog only as an optional collector exporter; RUM would widen CSP | OpenTelemetry SDKs -> OTel Collector (ADR 0012) |
| Runtime CSS-in-JS that injects `<style>` (AntD runtime mode, `antd-style`, styled-components) | Breaks the strict CSP `style-src 'self'` (ADR 0016) | AntD `zeroRuntime` + extracted CSS, CSS Modules |
| `FromSqlRaw` / `ExecuteSqlRaw` / `SqlQueryRaw`, or any SQL built by string concatenation / interpolation outside the parameterising APIs (ADR 0018) | SQL injection (T-16) | LINQ; `FromSql` / `SqlQuery` / `ExecuteSql` with interpolated parameters; `migrationBuilder.Sql` for DDL |
| Dynamic SQL in PL/pgSQL built by concatenation (`EXECUTE '...' \|\| p`) (ADR 0018) | Injection inside the database | Static SQL; `format('%I', ...)` + `EXECUTE ... USING` if unavoidable |
| `SECURITY DEFINER` routine without pinned `search_path`, granted to `PUBLIC`, or owned by `booking_migrator` / a superuser (ADR 0018) | Privilege escalation (T-52) | `SECURITY INVOKER`; reviewed definer routine with a `NOLOGIN` minimal owner, `SET search_path = pg_catalog, public, pg_temp`, `REVOKE ... FROM PUBLIC` |
| Business rules (pricing, stay validation, status transitions) in stored procedures / triggers (ADR 0018) | Splits the aggregate; untestable by unit tests (ADR 0003) | Domain layer; the database keeps declarative integrity (constraints, exclusion, checks, append-only triggers) |
| Migrations that read routine SQL from a mutable file at apply time (ADR 0018) | Silently changes a merged migration | Full `CREATE OR REPLACE` text embedded in each new migration |
| Committing IaC state (`*.tfstate`, `*.tfstate.backup`), plan files, `.terraform/`, `.terragrunt-cache/`, kubeconfigs, or `*.tfvars` / `env.hcl` values containing secrets (ADR 0020) | State and kubeconfig hold credentials (T-57, T-58) | Git-ignored local state encrypted by OpenTofu; secrets generated by IaC or passed from the shell |
| `:latest` or unpinned image tags, unpinned chart versions, missing `.terraform.lock.hcl` / `Chart.lock` (ADR 0020) | Non-reproducible deploys, supply chain (T-59) | Version tags + digests, pinned charts, committed lock files |
| Bitnami charts and images (ADR 0020) | 2025 catalog changes: free images limited, legacy archive without updates | Official upstream images (`postgres`, `redis`, `rabbitmq`, `axllent/mailpit`, `otel/...`) and own chart templates |
| ingress-nginx (community Ingress NGINX controller) (ADR 0020) | Retired March 2026: no further fixes or security patches | YARP via NodePort locally; Envoy Gateway (Gateway API) if an in-cluster edge is needed |
| Mounting the ServiceAccount token into application pods or granting them RBAC (ADR 0020) | API-server abuse from a compromised pod (T-55) | `automountServiceAccountToken: false`, dedicated ServiceAccount without bindings |

## 7. Security basics
- Users sign in via `POST /api/auth/token` with hard-coded demo users (assignment
  A-05); JWT bearer validated (issuer, audience, lifetime, signing key from config).
- Roles: Guest, Staff, Admin (bonus B-16); guests can only see their own data.
- Input validated at the API edge (FluentValidation) and mirrored client-side (Zod).
- Secrets via environment variables; dev defaults are clearly non-production.

## 8. Example shape
```csharp
// Endpoint (thin) -> Application use case -> Domain rule -> Repository
[HttpPost("api/bookings")]
[ProducesResponseType<BookingDto>(StatusCodes.Status201Created)]
[ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
public async Task<IActionResult> Create(CreateBookingRequest request, CancellationToken ct)
{
    var booking = await _createBooking.HandleAsync(request, User.GetUserId(), ct);
    return CreatedAtAction(nameof(GetById), new { id = booking.Id }, booking);
}
```
```csharp
[Fact]
public void Nights_times_rate_is_total_amount()
{
    var stay = StayPeriod.Create(new(2027, 1, 10), new(2027, 1, 13));
    Pricing.Total(stay).Should().Be(300m);
}
```

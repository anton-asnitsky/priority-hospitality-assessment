# Deployment view

> **Owner:** `arch-cloud-architect` - **Implemented by:** `devops-tech-leader`
> **Reviewed by:** `arch-architecture-lead`, `arch-security-architect`, `dba-tech-leader`, `dev-qa-engineer`
> **AI-DLC:** Construction 3.2/3.3 NFR Requirements & Design, 3.4 Infrastructure Design; Operation 4.2 Environment Provisioning, 4.4 Observability Setup (design)
> **Status:** Proposed - awaiting gate **G2** - **Date:** 2026-12-06
> **Traces:** R-02, R-32, S-07, S-08, S-09, B-01..B-05, B-07, B-13, B-18, B-20, B-23..B-25 - F-03, F-32, F-40..F-43, F-46, F-50..F-53, F-63, F-64, F-66
> **ADRs:** [0010 Gateway (YARP)](adr/0010-api-gateway-yarp.md), [0011 Topology & cloud target](adr/0011-deployment-topology-and-cloud-target.md), [0012 Observability](adr/0012-observability-opentelemetry.md), [0013 Availability caching](adr/0013-availability-caching-redis.md). Service boundaries and contracts (software architect): [0003](adr/0003-clean-architecture-in-services.md), [0004](adr/0004-service-decomposition-and-evolution.md), [0005](adr/0005-double-booking-prevention.md), [0006](adr/0006-async-messaging-with-outbox.md), [0007](adr/0007-event-sourced-audit-and-cqrs.md), [0008](adr/0008-pricing-integration.md), [0009](adr/0009-frontend-architecture.md); security (security architect): [0014](adr/0014-identity-and-access.md), [0015](adr/0015-gdpr-erasure-with-event-sourcing.md), [0016](adr/0016-edge-protection-rate-limiting-and-headers.md); ids: [0017](adr/0017-public-identifiers-uuidv7.md). Service catalogue: [`services.md`](services.md); overview: [`README.md`](README.md).

## 1. Principles

| # | Principle | Consequence |
|---|-----------|-------------|
| P1 | **One command from a clean clone** | `docker compose up` starts the mandatory stack with no `.env` (all values have dev-safe interpolation defaults). |
| P2 | **Mandatory scope stands alone** | M0-M3 run with `db + migrate + booking-api + frontend` only. Every bonus service is behind a compose **profile**. |
| P3 | **Capability is switched on by configuration, not code** | An adapter is active only when its setting is present (`ConnectionStrings__Redis`, `RabbitMq__Host`, `Pricing__BaseUrl`, `OTEL_EXPORTER_OTLP_ENDPOINT`). Empty means a safe in-process fallback. Same images run locally, in CI and in the cloud. |
| P4 | **12-factor** | Config in env vars, logs to stdout, stateless processes, backing services attached by URL, build once and promote the same digest. |
| P5 | **Degrade, don't fail** | Only PostgreSQL is a hard dependency of booking. Redis, RabbitMQ, Pricing and SMTP outages degrade features but never block a booking (section 7). |
| P6 | **Correctness lives in the database** | Cache and broker are never on the booking write path. Double-booking is prevented by the PostgreSQL exclusion constraint (F-10). |

## 2. Compose topology

### 2.1 Diagram

```mermaid
flowchart LR
  user(["Browser"])

  subgraph host["Docker host (developer laptop / CI runner)"]
    subgraph edge["network: edge (published ports)"]
      fe["frontend<br/>nginx-unprivileged + SPA<br/>:3000"]
      gw["gateway<br/>YARP .NET 10<br/>:8080<br/>profile: gateway"]
    end

    subgraph internal["network: internal (no public ports; loopback-only dev ports)"]
      api["booking-api<br/>.NET 10<br/>127.0.0.1:5080"]
      mig["migrate<br/>EF Core bundle<br/>(one-shot)"]
      pr["pricing-api<br/>.NET 10<br/>profile: pricing"]
      nw["notification-worker<br/>.NET 10<br/>profile: messaging"]
      an["analytics-api M6<br/>.NET 10<br/>profile: analytics"]
      ly["loyalty-api M7<br/>.NET 10<br/>profile: loyalty"]
      db[("PostgreSQL 18<br/>db per service: booking, pricing,<br/>notification, analytics, loyalty<br/>127.0.0.1:5432")]
      rd[("Redis 8<br/>profile: cache")]
      mq[["RabbitMQ 4<br/>127.0.0.1:15672<br/>profile: messaging"]]
      mp["Mailpit<br/>SMTP 1025<br/>127.0.0.1:8025<br/>profile: messaging"]
    end

    subgraph obs["network: observability"]
      col["otel-collector<br/>contrib, OTLP 4317/4318<br/>profile: observability"]
      files[("bind ./observability/data<br/>traces, metrics, logs .jsonl")]
    end
  end
  dd["Datadog<br/>optional, off by default"]

  user -->|"core: http://localhost:3000"| fe
  user -->|"full: http://localhost:8080"| gw
  fe -->|"/api (core)"| api
  gw -->|"/"| fe
  gw -->|"/api/*, /hubs/*"| api
  gw -->|"/api/prices/*"| pr
  gw -->|"/api/analytics/*"| an
  gw -->|"/api/loyalty/*"| ly
  api -->|"quote, direct (timeout + fallback)"| pr
  nw -->|"/internal contact lookup"| api
  api --> db
  pr --> db
  nw --> db
  an --> db
  ly --> db
  mig --> db
  api -. "L2 cache" .-> rd
  api -. "outbox -> publish" .-> mq
  mq -. "BookingCreated / DatesChanged / Cancelled" .-> nw
  mq -. "booking events" .-> an
  mq -. "booking events" .-> ly
  mq -. "booking events" .-> pr
  ly -. "LoyaltyTierChanged" .-> mq
  nw -->|SMTP| mp
  api & gw & pr & nw & an & ly -. OTLP .-> col
  col -->|"file exporter"| files
  col -. "datadog fragment" .-> dd
```

Solid edges exist in the mandatory stack or are synchronous; dotted edges are optional or asynchronous.

### 2.2 Services

All .NET services listen on container port **8080** as a non-root user (the .NET 8+ default `APP_UID`). Images are built from `src/**/Dockerfile` (multi-stage, `sdk:10.0` -> `aspnet:10.0-alpine`) and tagged `ghcr.io/${GHCR_OWNER:-local}/<service>:${TAG:-dev}`, so CI pushes exactly what compose builds.

| Service | Image (runtime) | Container port | Host port | Networks | Profile(s) | Milestone / feature |
|---------|-----------------|----------------|-----------|----------|-----------|---------------------|
| `db` | `postgres:18-alpine` | 5432 | `127.0.0.1:5432` | internal | *(core)* | M0 F-03 |
| `migrate` | `booking-migrate` (EF Core `efbundle`) | - | - | internal | *(core)* | M1 F-10, F-34 |
| `booking-api` | `booking-api` (`aspnet:10.0-alpine`) | 8080 | `127.0.0.1:5080` (Swagger) | edge, internal, observability | *(core)* | M0-M1 |
| `frontend` | `frontend` (`nginxinc/nginx-unprivileged:1-alpine`) | 8080 | `3000` | edge | *(core)* | M2, F-40 |
| `gateway` | `gateway` (YARP, `aspnet:10.0-alpine`) | 8080 | `8080` | edge, internal, observability | `gateway`, `full` | M5 F-50 |
| `redis` | `redis:8-alpine` (`maxmemory 96mb`, `allkeys-lru`) | 6379 | - | internal | `cache`, `full` | M5 F-51 |
| `rabbitmq` | `rabbitmq:4-management-alpine` | 5672, 15672, 15692 | `127.0.0.1:15672` | internal, observability | `messaging`, `full` | M5 F-52 |
| `notification-worker` | `notification-worker` (`aspnet:10.0-alpine`) | 8080 (health only) | - | internal, observability | `messaging`, `full` | M5 F-52 |
| `mailpit` | `axllent/mailpit` | 1025, 8025 | `127.0.0.1:8025` | internal | `messaging`, `full` | M5 F-52 |
| `pricing-api` | `pricing-api` (`aspnet:10.0-alpine`) | 8080 | - | internal, observability | `pricing`, `full` | M5 F-53 |
| `analytics-api` | `analytics-api` (`aspnet:10.0-alpine`) | 8080 | - | internal, observability | `analytics`, `full` (needs `messaging`) | M6 F-68 |
| `loyalty-api` | `loyalty-api` (`aspnet:10.0-alpine`) | 8080 | - | internal, observability | `loyalty`, `full` (needs `messaging`) | M7 F-71 |
| `otel-collector` | `otel/opentelemetry-collector-contrib` (one pinned release, digest in CI) | 4317, 4318, 13133 | - | observability | `observability`, `full` | M6 F-64 - writes `./observability/data/*.jsonl`; Datadog pipeline only with the `compose.datadog.yaml` overlay ([ADR 0012](adr/0012-observability-opentelemetry.md)) |
| `k6` | `grafana/k6` | - | - | edge, observability | `loadtest` | M6 F-63 |

No telemetry UI container ships (human decision D-07, 2026-12-06): the first exporter is text files; Datadog is supported but not configured (section 7).

Notes:
- **Placement (Architecture Lead ruling, aligned with [`services.md`](services.md)):** the **SignalR hub** (F-66), the **event store** (F-54) and Booking's own **CQRS read models** (F-55: `read.RoomNightOccupancy`, `read.GuestBookingHistory`) live inside `booking-api` and the `booking` database, so they add no container. The **Analytics read side** (F-68) is a separate event-fed `analytics-api` with its own `analytics` database (long-range aggregations must not compete with the booking write path; Staff/Admin only), and **Loyalty** (F-71) is `loyalty-api` - both follow the same container pattern and profiles.
- **Migrations** run only in the one-shot `migrate` container with the DDL owner role (`booking_migrator`); `booking-api` connects as `booking_app` (DML only) and never migrates on startup. Pricing, analytics and loyalty ship their own bundles in the same `migrate` step when they land. `dba-tech-leader` is the consulted party for this pattern (F-10, F-34).
- Pin every third-party image to a minor version (and digest in CI) when F-40 lands; the majors above are the design baseline.

### 2.3 Networks

| Network | Members | Purpose |
|---------|---------|---------|
| `edge` | frontend, gateway, booking-api, k6 | The only network with a published, non-loopback port (3000 core / 8080 full). Models the public subnet. |
| `internal` | everything except the collector | East-west traffic and data stores. Dev ports are bound to `127.0.0.1` only. It is not `internal: true` because Docker then refuses host port publishing, which developers need for `psql` and Swagger. |
| `observability` | services emitting OTLP, rabbitmq (metrics scrape), otel-collector | Keeps telemetry traffic separate from business traffic. The collector's ports are not published to the host. |

In the cloud the same split is enforced by subnets and security groups (section 9).

### 2.4 Volumes

| Volume | Service | Content | Lifecycle |
|--------|---------|---------|-----------|
| `pgdata` | db | PostgreSQL data | Persistent; `docker compose down -v` resets the demo |
| `rabbitmq-data` | rabbitmq | Durable queues | Persistent |
| bind `./observability/data` (rw) | otel-collector | `traces.jsonl`, `metrics.jsonl`, `logs.jsonl` (OTLP JSON lines) and their rotated backups | Git-ignored; rotated by the file exporter (20 MB, 14 files, **14 days** per signal); deleted with `rm -rf observability/data/*`. Directory mode 0700; on Linux the collector runs as the host user (`OTELCOL_USER=$(id -u):$(id -g)` in `.env`) so the bind mount is writable |
| bind `./db/init` (ro) | db | `01-create-databases.sh`: per-service databases + least-privilege users from env | Read-only |
| bind `./deploy/observability` (ro) | otel-collector | Collector config fragments (`otelcol/base.yaml`, `file.yaml`, `datadog.yaml`); Datadog dashboards/monitors as code (`datadog/`, used only by `scripts/datadog-apply.ps1`) | Read-only, versioned |

Redis has no volume on purpose. It is a cache, and starting cold is a valid state.

### 2.5 Health checks and startup order

| Service | Health check (compose) | Endpoint semantics |
|---------|------------------------|--------------------|
| db | `pg_isready -U $POSTGRES_USER -d booking` | - |
| migrate | exit code 0 | Applies the EF Core bundle idempotently, then exits |
| booking-api | `wget -qO- http://localhost:8080/health/ready` | `/health/live` = process up; `/health/ready` = DB reachable and no pending migrations. Redis, RabbitMQ and Pricing are reported as **Degraded**, never Unhealthy, so an optional dependency cannot take the API out of rotation. |
| pricing-api | same pattern | ready = own DB |
| notification-worker | same pattern (minimal Kestrel host for health) | ready = broker connection; SMTP failure = Degraded |
| gateway | `wget -qO- http://localhost:8080/health/live` | Gateway health does not include downstreams, to avoid cascading restarts. YARP active health checks probe each upstream's `/health/ready` instead. |
| frontend | `wget -qO- http://localhost:8080/healthz` | Static 200 from nginx |
| redis | `redis-cli ping` | - |
| rabbitmq | `rabbitmq-diagnostics -q ping` | - |
| mailpit | image built-in `HEALTHCHECK` | - |
| otel-collector | none (distroless); `health_check` extension on :13133 for cloud | - |

Alpine runtime images are used because they ship `wget` for compose health checks. Chiseled images are smaller but have no shell, so they would need a self-probe mode in the app. That is a possible later hardening step. Interval 10 s, timeout 3 s, retries 5, `start_period` 20 s for .NET services.

```mermaid
flowchart LR
  db["db (healthy)"] --> migrate["migrate (completed_successfully)"] --> api["booking-api (healthy)"]
  db --> pricing["pricing-api (healthy)"]
  rabbit["rabbitmq (healthy)"] --> worker["notification-worker"]
  mailpit["mailpit (healthy)"] --> worker
  api --> fe["frontend"]
  api --> gw["gateway"]
  pricing -.->|"required: false"| gw
  fe --> gw
```

`depends_on` uses `condition: service_healthy` / `service_completed_successfully`. Dependencies on optional services (redis, rabbitmq, pricing-api, otel-collector) are declared with `required: false` (Compose v2.20+), so the core stack starts when those profiles are off. `docker compose up --wait` is what CI uses to block until all health checks pass.

### 2.6 Resource limits (local)

`deploy.resources.limits` is applied by Compose v2 without Swarm. .NET respects cgroup limits for GC heap sizing.

| Service | CPU | Memory | | Service | CPU | Memory |
|---------|-----|--------|-|---------|-----|--------|
| db | 1.0 | 1 GiB | | rabbitmq | 0.5 | 512 MiB |
| migrate | 0.5 | 256 MiB | | notification-worker | 0.25 | 256 MiB |
| booking-api | 1.0 | 512 MiB | | mailpit | 0.1 | 64 MiB |
| frontend | 0.25 | 64 MiB | | otel-collector | 0.25 | 256 MiB |
| gateway | 0.5 | 256 MiB | | k6 | 1.0 | 512 MiB |
| pricing-api | 0.5 | 256 MiB | | analytics-api | 0.5 | 256 MiB |
| redis | 0.25 | 128 MiB | | loyalty-api | 0.5 | 256 MiB |

Budget: the **core** stack needs < 2 GiB RAM, and the **full** stack about 4 GiB (down from ~5.5 GiB now that no Grafana stack runs - D-07). Both fit a 16 GB laptop and a standard GitHub-hosted runner (4 vCPU / 16 GB).

### 2.7 Profiles and run modes

| Mode | Command | Services | Use |
|------|---------|----------|-----|
| **Core** (M0-M4) | `docker compose up` | db, migrate, booking-api, frontend | Mandatory submission; the reviewer's default |
| **Full** (M5+) | `docker compose --env-file deploy/full.env up` | core + gateway, redis, rabbitmq, notification-worker, mailpit, pricing-api, analytics-api (M6), loyalty-api (M7), otel-collector (writes files) | Full microservices demo |
| Core + telemetry files | `docker compose --env-file deploy/observability.env up` | core + otel-collector | Telemetry files for the mandatory stack without the other bonuses |
| Datadog (optional) | `DD_API_KEY=... DD_SITE=... docker compose -f compose.yaml -f deploy/observability/compose.datadog.yaml --env-file deploy/full.env up` | full; the collector also loads `datadog.yaml` | Supported but not configured (section 7.5); files keep being written |
| Single bonus | `docker compose --profile cache up` (+ set the matching env var) | core + that profile | Developing one bonus in isolation |
| Load test | `docker compose --env-file deploy/full.env --profile loadtest run k6 run /scripts/search_load.js` | full + k6 | F-63 |

`deploy/full.env` is committed and contains **no secrets**, only `COMPOSE_PROFILES=full` and the internal service URLs that switch on adapters (P3), e.g. `REDIS_CONNECTION=redis:6379,abortConnect=false`, `RABBITMQ_HOST=rabbitmq`, `PRICING_BASE_URL=http://pricing-api:8080`, `OTLP_ENDPOINT=http://otel-collector:4317`, `API_UPSTREAM=http://gateway:8080`. `deploy/observability.env` (also committed, no secrets) holds only `COMPOSE_PROFILES=observability` and `OTLP_ENDPOINT=http://otel-collector:4317`. Dev credentials keep their interpolation defaults from `compose.yaml`. The profile `full` is attached to every bonus service alongside its own profile. Datadog secrets are never in these files.

Minimal excerpt (illustrative, final file owned by DevOps):

```yaml
services:
  booking-api:
    build: { context: ., dockerfile: src/Booking.Api/Dockerfile }
    image: ghcr.io/${GHCR_OWNER:-local}/booking-api:${TAG:-dev}
    environment:
      ConnectionStrings__BookingDb: Host=db;Database=booking;Username=booking_app;Password=${BOOKING_DB_PASSWORD:-dev-only-booking}
      ConnectionStrings__Redis: ${REDIS_CONNECTION:-}          # empty = L1 in-memory only
      RabbitMq__Host: ${RABBITMQ_HOST:-}                       # empty = no broker, no outbox dispatch
      Pricing__BaseUrl: ${PRICING_BASE_URL:-}                  # empty = static $100/night (A-02)
      OTEL_EXPORTER_OTLP_ENDPOINT: ${OTLP_ENDPOINT:-}          # empty = stdout JSON logs only, no OTLP export
      OTEL_SERVICE_NAME: booking-api
      OTEL_RESOURCE_ATTRIBUTES: service.namespace=hotel,service.version=${TAG:-dev},deployment.environment.name=${DEPLOY_ENV:-local}
      Jwt__SigningKey: ${JWT_SIGNING_KEY:-dev-only-not-a-secret-change-me-32bytes!}
    depends_on:
      migrate: { condition: service_completed_successfully }
      redis: { condition: service_healthy, required: false }
    healthcheck:
      test: ["CMD", "wget", "-qO-", "http://localhost:8080/health/ready"]
      interval: 10s
      timeout: 3s
      retries: 5
      start_period: 20s
    ports: ["127.0.0.1:5080:8080"]
    networks: [edge, internal, observability]
    deploy: { resources: { limits: { cpus: "1.0", memory: 512M } } }

  otel-collector:
    image: otel/opentelemetry-collector-contrib:${OTELCOL_VERSION:-<pinned at F-64>}
    profiles: [observability, full]
    user: "${OTELCOL_USER:-10001:10001}"                     # Linux: host uid:gid so the bind mount is writable
    command: ["--config=/etc/otelcol/base.yaml", "--config=/etc/otelcol/file.yaml"]
    volumes:
      - ./deploy/observability/otelcol:/etc/otelcol:ro
      - ./observability/data:/data
    networks: [observability]
    deploy: { resources: { limits: { cpus: "0.25", memory: 256M } } }
```

Datadog overlay `deploy/observability/compose.datadog.yaml` (the whole file, illustrative):

```yaml
services:
  otel-collector:
    command: ["--config=/etc/otelcol/base.yaml", "--config=/etc/otelcol/file.yaml", "--config=/etc/otelcol/datadog.yaml"]
    environment:
      DD_API_KEY: ${DD_API_KEY:?DD_API_KEY is required for the Datadog overlay}
      DD_SITE: ${DD_SITE:-datadoghq.com}
```

### 2.8 Edge routing (same origin, no CORS in normal use)

| Mode | Browser origin | `/` | `/api/*` | `/hubs/*` (SignalR) |
|------|----------------|-----|----------|---------------------|
| Core | `http://localhost:3000` | frontend nginx | nginx `proxy_pass ${API_UPSTREAM}` -> booking-api | nginx -> booking-api (WebSocket upgrade) |
| Full | `http://localhost:8080` | gateway -> frontend | gateway -> booking-api / pricing-api | gateway -> booking-api |
| Vite dev | `http://localhost:5173` | Vite | Vite proxy, or gateway with CORS allow-list `Cors__AllowedOrigins` | same |
| Cloud | `https://<domain>` | CloudFront -> S3 | CloudFront -> ALB -> gateway | same (WebSocket over ALB) |

The SPA always calls a **relative** `/api` base URL. That is why the same SPA bundle works in every environment without a rebuild.

## 3. Environments

| Aspect | Local | CI (GitHub Actions) | Reference cloud (AWS, documentation only) |
|--------|-------|---------------------|-------------------------------------------|
| Orchestrator | Docker Compose v2 | Compose on `ubuntu-latest` runner | ECS Fargate |
| Database | `postgres:18-alpine` container | Testcontainers (integration tests) + compose (smoke/E2E) | RDS for PostgreSQL 18 |
| Config source | Interpolation defaults, optional `.env`, `deploy/full.env` | Workflow env + GitHub encrypted secrets | Task definition env + Secrets Manager |
| Images | Built locally | Built per PR (not pushed); pushed to GHCR on `main` (`sha-*`) and `v*` tags (semver) | Pulled by digest via ECR pull-through cache for `ghcr.io` |
| Telemetry backend | otel-collector -> OTLP JSON files in `./observability/data`; Datadog only via the overlay (off by default) | Collector -> files, uploaded as a workflow artifact (`retention-days: 14`); config fragments validated (`base+file`, `base+file+datadog` with a dummy key); k6 summary artifact | Same contrib collector (ECS service) -> Datadog when enabled, or a CloudWatch fragment (`awsemf` + `awsxray`); stdout JSON -> CloudWatch Logs always |
| Email | Mailpit | Mailpit | SES (SMTP interface) |
| `ASPNETCORE_ENVIRONMENT` | `Development` | `Ci` | `Production` |

CI jobs related to deployment (F-02, F-43): `build-test` -> `compose-smoke` (`docker compose up --wait` core, then full; Playwright E2E and a k6 smoke against it) -> `publish` (multi-arch `linux/amd64,linux/arm64` images, SBOM + provenance, Trivy scan) on `main` / `v*`.

## 4. Configuration and secrets

### 4.1 Rules
- **Precedence:** `appsettings.json` (non-secret defaults) < `appsettings.{Environment}.json` < environment variables (`Section__Key`). There is no per-environment config inside images beyond these.
- **Secrets only via env vars** injected by the platform. Locally they are dev-only defaults that are clearly labelled as such. `.env` is git-ignored and `.env.example` documents every variable. gitleaks runs in CI (F-43).
- **Validated at startup:** options classes use `ValidateDataAnnotations().ValidateOnStart()`, so a misconfigured container fails fast and does not degrade silently. The exception is the optional adapters, where an empty value is valid (P3).
- **Per-service least privilege:** each service has its own PostgreSQL runtime user (DML only) and database, a separate DDL owner used only by `migrate`, and its own RabbitMQ user with least-privilege permissions on the per-environment vhost (`/hotel`).

### 4.2 Variables per service

| Service | Non-secret configuration | Secrets |
|---------|--------------------------|---------|
| booking-api | `ASPNETCORE_ENVIRONMENT`, `ConnectionStrings__Redis` (host part), `RabbitMq__Host`, `RabbitMq__VirtualHost`, `Pricing__BaseUrl`, `Jwt__Issuer`, `Jwt__Audience`, `RateLimiting__Availability__PermitLimit`, `ForwardedHeaders__KnownNetworks`, `OTEL_EXPORTER_OTLP_ENDPOINT`, `OTEL_SERVICE_NAME`, `OTEL_RESOURCE_ATTRIBUTES` | `ConnectionStrings__BookingDb`, `Redis__Password`, `RabbitMq__Password`, `Jwt__SigningKey` (issuer key), `ServiceAuth__Clients__*__SecretHash` (M5) |
| migrate | - | `ConnectionStrings__BookingMigrator` (DDL owner) |
| pricing-api | `Pricing__Rules__*`, `Jwt__JwksUrl`, OTEL vars | `ConnectionStrings__PricingDb` |
| notification-worker | `RabbitMq__Host`, `Smtp__Host`, `Smtp__Port`, `Smtp__UseTls`, `Smtp__From`, `Booking__InternalUrl`, OTEL vars | `ConnectionStrings__NotificationDb`, `RabbitMq__Password`, `Smtp__Username`, `Smtp__Password`, `ServiceAuth__ClientSecret` |
| analytics-api, loyalty-api | `RabbitMq__Host`, `Jwt__JwksUrl`, OTEL vars | `ConnectionStrings__AnalyticsDb` / `__LoyaltyDb`, `RabbitMq__Password`, `ServiceAuth__ClientSecret` (catch-up feed) |
| gateway | `ReverseProxy__Clusters__*__Destinations__*__Address`, `Cors__AllowedOrigins`, `RateLimiting__*`, `Jwt__JwksUrl`, OTEL vars | - |
| frontend (nginx) | `API_UPSTREAM` (envsubst template), `BROWSER_TELEMETRY` (`off` default; optional M6 stretch, ADR 0012 section 7) | - |
| otel-collector | `--config` fragment list (`base.yaml` + `file.yaml` by default), `DD_SITE` (only with the Datadog overlay), `OTELCOL_USER` (Linux bind-mount ownership) | `DD_API_KEY` (only with the Datadog overlay; only this container receives it) |
| operator / CI job (not a container) | - | `DD_APP_KEY` - only for `scripts/datadog-apply.ps1` (dashboards and monitors as code); never given to a running service |

**OpenTelemetry variables (all .NET services, standard SDK names):**

| Variable | Local default | Meaning |
|----------|---------------|---------|
| `OTEL_EXPORTER_OTLP_ENDPOINT` | empty (core); `http://otel-collector:4317` (`full.env`, `observability.env`) | Empty = no OTLP exporter registered, stdout JSON logs only (P3) |
| `OTEL_EXPORTER_OTLP_PROTOCOL` | `grpc` | `http/protobuf` if a target needs it |
| `OTEL_SERVICE_NAME` | service name (`booking-api`, ...) | `service.name` |
| `OTEL_RESOURCE_ATTRIBUTES` | `service.namespace=hotel,service.version=${TAG},deployment.environment.name=local` | Cloud adds `host.name` / task id for Datadog |
| `OTEL_TRACES_SAMPLER` / `_ARG` | `parentbased_always_on` | Cloud: `parentbased_traceidratio` / `0.1` |
| `OTEL_METRIC_EXPORT_INTERVAL` | `15000` | ms |
| `Logging__Console__FormatterName` | `json` | Built-in JSON console formatter to stdout, scopes on |

`.env.example` lists `DD_API_KEY=` and `DD_APP_KEY=` as **empty placeholders** with a comment that they are only needed for the optional Datadog overlay; `DD_SITE=` defaults to `datadoghq.com` in the overlay.
| db (local only) | `POSTGRES_USER`, `POSTGRES_DB` | `POSTGRES_PASSWORD`, `BOOKING_DB_PASSWORD`, `BOOKING_MIGRATOR_PASSWORD`, `PRICING_DB_PASSWORD`, `NOTIFICATION_DB_PASSWORD`, `ANALYTICS_DB_PASSWORD`, `LOYALTY_DB_PASSWORD` |

**Token signing (aligned with [ADR 0014](adr/0014-identity-and-access.md), RR-02):**
- **M1-M4:** booking-api is the only issuer **and** the only validator, so an
  HS256 key (`Jwt__SigningKey`, >= 256 bit) is used. Startup fails outside
  `Development` if the documented dev key is configured.
- **From M5** (when the gateway and other services start validating tokens): the
  issuer signs with **ES256**; the private key (`Jwt__SigningKey`, PEM) exists
  only in booking-api. Validators fetch the public key from booking-api's internal
  `GET /.well-known/jwks.json` (`Jwt__JwksUrl=http://booking-api:8080/.well-known/jwks.json`)
  and hold **no secret**. In `Development`, when no key is configured, booking-api
  generates an ephemeral ES256 key at startup (tokens die on restart, which matches
  the in-memory token UX), so no key is ever committed.
- **Service tokens (M5):** notification-worker, analytics-api and loyalty-api obtain
  client-credentials tokens from the same issuer for `/internal/*`
  (`aud=booking-internal`). Booking -> pricing uses the internal network locally and
  a service token (`aud=pricing-api`) in the cloud (ADR 0014 section 6).

### 4.3 Cloud secret store
AWS Secrets Manager holds one secret per credential (`/hotel/<env>/booking-db`, `/hotel/<env>/jwt-signing-key`, ...). ECS task definitions map them with `secrets: [{name: "Jwt__SigningKey", valueFrom: "<arn>"}]`, so the **same variable names** reach the container and the app is unaware of the store. The RDS master password is RDS-managed with rotation. App users rotate through a Secrets Manager rotation Lambda, and Npgsql picks up the new password on the next pool connection after a task restart. The task **execution** role can read only its own service's secrets. If Datadog is enabled for an environment, `/hotel/<env>/datadog-api-key` is mapped to `DD_API_KEY` in the **collector** task only. The Azure equivalent is Key Vault references in Container Apps secrets.

## 5. Resilience

Implemented with `Microsoft.Extensions.Http.Resilience` (Polly v8) for HTTP, Npgsql/EF Core execution strategy for the database, and the in-house messaging layer (`BuildingBlocks.Messaging` on `RabbitMQ.Client`: outbox publisher with confirms, in-process retry, TTL delay queues, dead-letter queue - [ADR 0006](adr/0006-async-messaging-with-outbox.md); no MassTransit per Anton's decision of 2026-12-06) for messaging. All values are configuration (`Resilience__*`), so they can be tuned per environment.

### 5.1 Timeout budget (outer > inner)

| Hop | Timeout | Retries | Notes |
|-----|---------|---------|-------|
| Browser -> edge | 15 s (TanStack Query abort) | 1 for GET only | UI shows retry affordance |
| Gateway -> service (YARP `ActivityTimeout`) | 10 s | **none** at the gateway | Retrying at the edge would multiply load and is unsafe for `POST` |
| booking-api -> PostgreSQL | command 5 s, connect 3 s | EF `EnableRetryOnFailure(3)` for **transient** errors only (connection loss, 40001/40P01) | `23P01` exclusion violation is **not** transient and maps to 409 |
| booking-api -> pricing-api | attempt 300 ms, total 1 s | 2 (GET, idempotent), exponential backoff 50 ms base + full jitter | Fallback to static rate (5.3) |
| booking-api -> Redis | connect 500 ms, sync/async op 250 ms | 0 | Any error is treated as a cache miss |
| booking-api -> RabbitMQ | async via outbox | Outbox dispatcher retries forever with backoff, capped at 30 s | Never on the request path |
| notification-worker -> SMTP | 10 s | Immediate 3 x (1 s, 2 s, 4 s + jitter), then TTL delay queues 10 s, 1 min, 5 min, then `notification.dead-letter` | Consumer is idempotent (inbox `ProcessedMessage` keyed by `eventId` = AMQP `message-id`) |

### 5.2 Circuit breakers

| Client | Breaks when | Break duration | While open |
|--------|-------------|----------------|------------|
| Pricing HTTP client | failure ratio >= 50 % over 30 s, min 10 calls | 15 s | Immediate fallback, metric `pricing_fallback_total` |
| Redis (via cache wrapper) | 5 consecutive failures | 30 s | Bypass L2, L1 + DB only |
| YARP passive health | 5xx/connect failures on a destination | 30 s reactivation | Destination removed from the pool. With one replica, the client gets 503 + ProblemDetails. |

### 5.3 Graceful degradation per dependency

| Dependency down | Availability search | Create / update / cancel booking | Notifications | Health | Signal |
|-----------------|--------------------|----------------------------------|---------------|--------|--------|
| **PostgreSQL** | 503 ProblemDetails + `Retry-After` | 503, nothing written | Paused (no new events) | `ready` = Unhealthy -> removed from LB | Alert: critical |
| **Redis** | Served from L1 + DB (slower, still correct) | Unaffected (cache not on write path) | Unaffected | Degraded | `cache_errors_total`, breaker state |
| **RabbitMQ** | Unaffected | Unaffected; events persist in the **transactional outbox** (same DB transaction as the booking) and flush on recovery | Delayed, not lost | Degraded | `outbox_pending` gauge, outbox age |
| **pricing-api** | Prices from static rate $100/night (A-02), result flagged `priceSource: "Fallback"` | Booking uses the static rate and records `PriceSource = Fallback`; no booking fails because of pricing | Unaffected | Degraded | `pricing_fallback_total` |
| **analytics-api / loyalty-api** | Unaffected | Unaffected (events wait in their queues) | Unaffected | Their own readiness only | Queue depth |
| **SMTP (Mailpit / SES)** | Unaffected | Unaffected | Retried then dead-lettered (`notification_dead_letter_total`); replayable from `notification.dead-letter` | Worker Degraded | Alert: warning |
| **otel-collector** | Unaffected | Unaffected | Unaffected | - | OTLP exporter drops after its bounded queue; telemetry files have a gap; stdout JSON logs remain |
| **Datadog** (when enabled) | Unaffected | Unaffected | Unaffected | - | Datadog exporter retries then drops; the file pipeline is independent and keeps writing |
| **gateway** (full mode) | Core path `:3000` still works locally; in cloud ALB health checks replace the task | same | - | - | ALB 5xx alarm |

The pricing fallback is a **product decision** to confirm (section 12). The alternative is to fail the booking with 503 when the price cannot be quoted.

## 6. Caching architecture (F-51, B-03)

Full rationale in [ADR-0013](adr/0013-availability-caching-redis.md). Summary:

| Aspect | Design |
|--------|--------|
| What | Only the **anonymous availability search result** (`GET /api/rooms/availability`), i.e. rooms + quoted prices for a date range and filters. No guest data, tokens or bookings are cached. |
| Pattern | Cache-aside through **`HybridCache`**: L1 in-process memory + L2 Redis (`IDistributedCache`), with built-in per-key stampede protection |
| Key | `avail:v1:h{hotelId}:{checkin:yyyyMMdd}:{checkout:yyyyMMdd}:{filterHash}`. `filterHash` = first 16 hex chars of SHA-256 over the normalised, sorted filter set (room type, price range, amenities, F-61). `v1` is bumped when the DTO shape changes. |
| Tags | `avail:h{hotelId}` and one `avail:h{hotelId}:m{yyyy-MM}` per month the stay touches |
| TTL | L2 60 s, L1 10 s, +/- 10 % jitter. TTL is the safety net; invalidation is the primary mechanism. |
| Invalidation | After a booking create/update/cancel **commits**, booking-api calls `RemoveByTagAsync` for every month tag the old **and** new date ranges touch. This is in-process and does not depend on the broker. Pricing rules are static configuration in scope, so a rule change is bounded by the 60 s TTL; a `PriceRulesChanged` event that invalidates `avail:h{hotelId}` is a documented later addition (not in the v1 event catalogue). |
| Multi-instance | Tag invalidation is recorded in L2, so other instances honour it on the next L2 read. Their L1 can be stale for at most 10 s. |
| Correctness | The **write path never reads the cache**. Create/update check availability in the DB transaction, and the exclusion constraint is the final arbiter. A stale "available" result costs at most one 409 "room just taken", which the UI handles (F-21). |
| Redis config | `maxmemory 96mb` (local) and `allkeys-lru`, no persistence, TLS + AUTH in cloud |
| Metrics | `cache_requests_total{result=hit_l1|hit_l2|miss}`, `cache_errors_total`; hit ratio in the telemetry report (and the Datadog Dependencies dashboard when enabled); target >= 70 % hit ratio under the k6 search scenario |

## 7. Observability architecture (F-42, F-64, B-05, B-25)

Full rationale in [ADR-0012](adr/0012-observability-opentelemetry.md). **Human decision (Anton, 2026-12-06, D-07):** "Full OpenTelemetry support. As a first exporter - text files. Optional - DataDog exporter (supported but not configured)."

### 7.1 Signals

| Signal | Producer (every .NET service, OpenTelemetry .NET SDK) | Local pipeline | Cloud pipeline |
|--------|----------|----------------|----------------|
| **Logs** | `ILogger` -> OTel logging provider (OTLP, when the endpoint is set) + built-in JSON console formatter to stdout (always). Scope property `correlation.id`, trace/span ids, resource attributes, user subject id only (no PII); redaction per ADR 0012 section 3 | `docker compose logs`; collector -> `logs.jsonl` | stdout -> CloudWatch Logs (awslogs driver, 14 days); OTLP -> collector -> Datadog (when enabled) |
| **Traces** | ASP.NET Core, HttpClient (covers YARP and service-to-service), Npgsql, StackExchange.Redis (pinned beta), RabbitMQ.Client 7 (`RabbitMQ.Client.*` activity sources) + our `outbox.publish` / `message.handle` spans, SignalR | collector -> `traces.jsonl` | collector -> Datadog APM (via `datadog/connector` + exporter), or X-Ray with the CloudWatch fragment |
| **Metrics** | ASP.NET Core / Kestrel / runtime / HttpClient / rate-limiting meters + custom meter `Hotel.Booking` (`bookings_created_total`, `booking_conflicts_total`, `cache_requests_total`, `pricing_fallback_total`, `outbox_pending`, `outbox_oldest_age_seconds`, `notifications_sent_total`, `notification_dead_letter_total`); trace-based exemplars; RabbitMQ Prometheus endpoint (:15692) scraped by the collector | collector -> `metrics.jsonl` | collector -> Datadog metrics, or CloudWatch (EMF) with the CloudWatch fragment |

Applications only know the standard `OTEL_*` variables (section 4.2). Exporters and backends are collector configuration fragments (P3); no service changes when Datadog is switched on.

### 7.2 Correlation ID propagation

W3C **`traceparent`** is the technical correlation backbone and is propagated automatically by OTel over HTTP; over AMQP our messaging layer captures it into the outbox row at enqueue time and writes it as `traceparent` / `tracestate` message headers, and the consumer host restores it ([ADR 0006](adr/0006-async-messaging-with-outbox.md)). **`X-Correlation-ID`** is the human-facing ID required by B-05. It is shown in error messages, stored on `AuditLog.CorrelationId` (F-18) and searchable in logs.

```mermaid
sequenceDiagram
  autonumber
  participant B as Browser (SPA)
  participant G as gateway (YARP)
  participant A as booking-api
  participant P as pricing-api
  participant DB as PostgreSQL
  participant Q as RabbitMQ
  participant N as notification-worker
  B->>G: POST /api/bookings (optional X-Correlation-ID)
  Note over G: Accept if it matches ^[A-Za-z0-9-]{1,64}$, else generate a UUID v7.<br/>Start a new root span, inbound traceparent from the internet is not trusted.<br/>Add the id to the span and to Baggage.
  G->>A: + X-Correlation-ID, traceparent, baggage
  Note over A: Middleware: ILogger.BeginScope with correlation.id, Activity tag correlation.id
  A->>P: GET /api/prices/quote (+ X-Correlation-ID via DelegatingHandler, traceparent)
  P-->>A: quote
  A->>DB: INSERT booking + AuditLog(CorrelationId) + outbox row (one transaction)
  A-->>G: 201 + X-Correlation-ID
  G-->>B: 201 + X-Correlation-ID (errors: ProblemDetails with traceId + correlationId)
  A--)Q: outbox publish: BookingCreated (headers X-Correlation-ID, correlation-id, traceparent from the outbox row)
  Q--)N: consume -> restore correlation.id into the log scope, continue the trace
  N->>N: send email (span: smtp.send)
```

In core mode (no gateway), booking-api's own middleware performs the accept-or-generate step, so the behaviour is identical. Inbound IDs are validated so that log injection is not possible. Every log record carries `correlation.id` through the logger scope; `AuditLog.CorrelationId` stores the same value (F-18).

### 7.3 Sampling, retention, privacy

| Environment | Sampling | Retention |
|-------------|----------|-----------|
| Local / CI | 100 % (parent-based always-on) | Telemetry files: rotated at 20 MB, max 14 backups, **max 14 days** per signal; CI artifact `retention-days: 14` |
| Cloud | Parent-based 10 % head sampling + collector **tail sampling** that keeps 100 % of errors and requests slower than 500 ms; the `datadog/connector` computes APM stats **before** sampling | CloudWatch Logs 14 days (stdout); Datadog per the account's plan (logs indexed 15 days at list price) - set to the shortest plan that covers the 14-day rule |

Redaction (ADR 0012 section 3): typed log methods with data classification and an erasing redactor for guest PII; no header capture; `url.query` dropped on `/api/auth/*` and `/hubs/*` (`access_token`); the collector's `transform/redact` processor deletes `http.request.header.authorization`, any `*.email` / `*.phone` attribute and masks e-mail and JWT-shaped substrings in log bodies for **every** exporter; the Datadog pipeline additionally drops `client.address` and `user_agent.original`. Npgsql spans record SQL text without parameter values. Guest PII never appears in telemetry (GDPR, F-62); telemetry files still hold pseudonymous ids and (locally) IP addresses, so they are treated as Confidential operational data ([threat model](../security/threat-model.md) T-53).

### 7.4 Reading telemetry locally, and dashboards

No telemetry UI ships by default (D-07). Each line of a `.jsonl` file is one OTLP/JSON export request (`resourceSpans` / `resourceMetrics` / `resourceLogs`; trace and span ids are hex strings; enums such as span status are integers).

| Question | Recipe (run from the repo root) |
|----------|---------------------------------|
| Everything logged for one correlation id, across services | `jq -c --arg id "$CID" '.resourceLogs[] \| (.resource.attributes[] \| select(.key=="service.name") \| .value.stringValue) as $svc \| .scopeLogs[].logRecords[] \| select(any(.attributes[]?; .key=="correlation.id" and .value.stringValue==$id)) \| {svc: $svc, t: .timeUnixNano, sev: .severityText, msg: .body.stringValue, trace: .traceId}' observability/data/logs.jsonl` |
| One trace end to end (gateway -> api -> broker -> worker) | `jq -r --arg t "$TRACE" '.resourceSpans[] \| (.resource.attributes[] \| select(.key=="service.name") \| .value.stringValue) as $svc \| .scopeSpans[].spans[] \| select(.traceId==$t) \| [.startTimeUnixNano, $svc, .name, (((.endTimeUnixNano\|tonumber)-(.startTimeUnixNano\|tonumber))/1e6)] \| @tsv' observability/data/traces.jsonl \| sort` |
| Top 10 slowest spans | same projection without the `select`, then `sort -t$'\t' -k4 -nr \| head` |
| Error spans | `select(.status.code == 2)` in the span projection |
| Latest value of a metric (e.g. `outbox_pending`) | `jq -c '.resourceMetrics[].scopeMetrics[].metrics[] \| select(.name=="outbox_pending") \| .gauge.dataPoints[-1]' observability/data/metrics.jsonl \| tail -1` |

The recipes are kept in `docs/quality/observability.md` (F-64) together with **`scripts/telemetry-report.ps1`**, which renders the files into a Markdown report - the "dashboard as a report" that needs no account:

| Report section (and Datadog dashboard of the same name, when enabled) | Content |
|-----------|--------|
| Service RED | Request rate, error rate (5xx and 4xx split, 409/429 separated), p50/p95/p99 latency per route and service (from server span durations) |
| Dependencies | Pricing fallback rate, cache hit ratio, outbox pending/age, RabbitMQ queue depth + DLQ size, DB pool usage |
| Business | Bookings created/cancelled per hour, conflicts (409) |
| Load test | Report generated for the k6 run window, attached next to the k6 summary in `docs/quality/performance.md` |

Alerts: none locally (no backend to page from). The same rules - availability p95 > 200 ms for 5 min, 5xx rate > 1 %, outbox age > 60 s, DLQ > 0, `ready` failing - are versioned as **Datadog monitors** in `deploy/observability/datadog/` and applied with the dashboards when Datadog is enabled; locally `outbox_oldest_age_seconds` and DLQ depth also surface as `Degraded` readiness (section 5.3).

**B-25 coverage note:** B-25 asks for "monitoring (application insights, dashboards)". Without a Datadog account a reviewer sees files and a generated report, not a live dashboard. Decision for Anton at G2: **D-19** in the [architecture overview](README.md#decisions-requiring-anton-at-g2).

### 7.5 Datadog - supported but not configured

| Step | How |
|------|-----|
| 1. Secrets | Put `DD_API_KEY` (and `DD_SITE`, e.g. `datadoghq.eu`; default `datadoghq.com`) in the shell environment or a git-ignored env file. Never in `deploy/*.env` |
| 2. Start | `docker compose -f compose.yaml -f deploy/observability/compose.datadog.yaml --env-file deploy/full.env up` - the overlay adds `datadog.yaml` to the collector's `--config` list and passes the two variables; compose refuses to start if `DD_API_KEY` is empty |
| 3. Dashboards and monitors (optional) | `pwsh scripts/datadog-apply.ps1` with `DD_API_KEY` + `DD_APP_KEY` set - creates or updates the versioned dashboards and monitors |
| 4. Turn off | Start without the overlay. Files were written all along |

What the fragment contains: `datadog/connector` (APM stats from all spans), `datadog` exporter (`api.key: ${env:DD_API_KEY}`, `api.site: ${env:DD_SITE}`), a `transform/datadog-egress` processor (drops IPs and user agents) and pipelines `traces/datadog`, `metrics/datadog`, `logs/datadog` that share the `otlp` receiver with the file pipelines. Stability: Datadog exporter and connector are **beta**, the file exporter **alpha** - the collector release is pinned and both fragment combinations are validated in CI. Alternative without our collector: a Datadog Agent with OTLP ingest enabled, by pointing `OTEL_EXPORTER_OTLP_ENDPOINT` at it (config only, but no local files).

## 8. Performance budget and k6 design (F-63, B-20, S-09)

### 8.1 Budget
Measured locally on the full stack via the gateway, on documented hardware (CPU, RAM, Docker version recorded in `docs/quality/performance.md`), dataset = seed + 2,000 generated bookings spread over the next 180 days.

| Operation | Load | p95 | p99 | Error budget |
|-----------|------|-----|-----|--------------|
| `GET /api/rooms/availability` (warm cache) | 50 VUs | **< 50 ms** | < 150 ms | < 0.1 % 5xx |
| `GET /api/rooms/availability` (cache disabled / cold) | 50 VUs | **< 200 ms** (vision target) | < 500 ms | < 0.1 % 5xx |
| `POST /api/bookings` | 10 req/s | **< 300 ms** (incl. pricing call) | < 800 ms | 409 expected and excluded; < 0.5 % 5xx |
| `GET /api/bookings/{id}`, `GET /api/guests/{id}/bookings` | 20 req/s | < 150 ms | < 300 ms | < 0.1 % 5xx |
| `PUT` / `DELETE /api/bookings/{id}` | 5 req/s | < 300 ms | < 800 ms | < 0.5 % 5xx |
| Gateway overhead (gateway span minus upstream span) | any | < 10 ms | < 25 ms | - |
| Booking -> email visible in Mailpit | 10 bookings/s | < 5 s end to end | - | 0 lost messages |

### 8.2 k6 scenarios (`tests/load/`, co-designed with `dev-qa-engineer`)

| Scenario | Executor | Shape | Checks / thresholds |
|----------|----------|-------|---------------------|
| `smoke` | `constant-vus` | 1 VU, 1 min, every endpoint once | 100 % checks pass. Runs in CI on every PR. |
| `search_load` | `ramping-vus` | 0 -> 50 VUs over 1 min, hold 3 min, ramp down 30 s; dates drawn from a pool of 200 realistic ranges (Zipf-skewed so a cache hit ratio emerges) | `http_req_duration{name:availability}` p(95) < 200 ms; `http_req_failed` < 0.1 %. Run twice: cache on vs `REDIS_CONNECTION=` empty, to show the cache's effect. |
| `booking_journey` | `constant-arrival-rate` | 10 iterations/s for 5 min: login (tokens pre-issued in `setup()`) -> search -> book -> get -> update -> cancel (cancelling keeps inventory stable) | create p(95) < 300 ms; 409 tagged `expected_conflict`, not a failure |
| `contention` | `shared-iterations` | 50 VUs fire `POST /api/bookings` for the **same room and dates** at once | Exactly **1 x 201** and **49 x 409**, asserted in `teardown()` against the API. This is load evidence for the double-booking guarantee. |
| `rate_limit` | `constant-vus` | 1 VU, 40 searches in 60 s from one IP | Requests 31+ get 429 with `Retry-After` (F-46) |
| `soak` (optional) | `constant-vus` | 20 VUs for 30 min | No memory growth > 20 %, no rise in p95, outbox drains |

Rate limiting would distort load scenarios that originate from one IP, so load runs set `RateLimiting__Availability__PermitLimit` high **by configuration**, while `rate_limit` runs with the default value. Results go to `--summary-export` JSON, which is summarised in `docs/quality/performance.md` with the hardware and commit SHA, next to the `telemetry-report` generated from the collector files for the same time window (server-side p95 per route, cache hit ratio, outbox age - section 7.4). k6's experimental OpenTelemetry output to the same collector is an option evaluated when F-63 starts, not a dependency.

## 9. Reference cloud target (AWS) - documentation only

> No paid resources are created unless Anton decides otherwise (project rule). This section shows that the compose design ports **by configuration only**.

### 9.1 Diagram

```mermaid
flowchart LR
  user(["Browser"]) --> cf["CloudFront<br/>(+ AWS WAF rate rule)"]
  cf -->|"/*"| s3[("S3<br/>SPA bundle")]
  cf -->|"/api/*, /hubs/*"| alb["ALB (HTTPS, WebSocket)"]

  subgraph vpc["VPC - 2 AZs"]
    subgraph pub["Public subnets"]
      alb
      nat["NAT gateway"]
    end
    subgraph app["Private app subnets - ECS Fargate (Service Connect namespace)"]
      gw["gateway<br/>2 tasks"]
      api["booking-api<br/>2-6 tasks"]
      pr["pricing-api<br/>1-3 tasks"]
      nw["notification-worker<br/>1-3 tasks"]
      an["analytics-api, loyalty-api<br/>1 task each"]
      col["otel-collector contrib<br/>1 task"]
      mig["migrate<br/>one-off task"]
    end
    subgraph data["Private data subnets"]
      rds[("RDS PostgreSQL 18")]
      ec[("ElastiCache (Valkey)")]
      mq[["Amazon MQ for RabbitMQ"]]
    end
  end

  alb --> gw --> api & pr & an
  api --> pr
  api & pr & nw & an & mig --> rds
  api -.-> ec
  api -.-> mq -.-> nw & an
  nw -->|"SMTP 587 TLS"| ses["Amazon SES"]
  gw & api & pr & nw & an -. OTLP .-> col
  col -. "datadog fragment, if enabled" .-> ddog["Datadog"]
  col -. "or CloudWatch fragment" .-> cw["CloudWatch Metrics<br/>X-Ray"]
  app -. "stdout JSON logs" .-> cwl["CloudWatch Logs"]
  sm["Secrets Manager"] -. "injected at task start" .-> app
  ghcr["GHCR"] -->|"ECR pull-through cache"| ecr["ECR"] --> app
```

### 9.2 Compose -> cloud mapping (1:1)

| Compose service | AWS reference | Azure equivalent | What changes (configuration only) |
|-----------------|---------------|------------------|-----------------------------------|
| `frontend` (nginx + SPA) | S3 + CloudFront (static bundle extracted from the same image in CI); strict 1:1 alternative is the same nginx image on Fargate | Static Web Apps, or Storage static site + Front Door | Nothing: SPA uses relative `/api` |
| `gateway` (YARP) | ECS Fargate service behind ALB | Container Apps (external ingress) | `ReverseProxy__Clusters__*__Address` = Service Connect names (kept identical to compose DNS names, e.g. `http://booking-api:8080`), `ForwardedHeaders__KnownNetworks` = VPC CIDR |
| `booking-api`, `pricing-api`, `analytics-api`, `loyalty-api` | ECS Fargate services (Service Connect) | Container Apps (internal ingress) | Connection strings (RDS endpoint, `SSL Mode=VerifyFull`), OTLP endpoint |
| `notification-worker` | ECS Fargate service, scaled on queue depth | Container Apps with KEDA RabbitMQ / Service Bus scaler | `Smtp__Host=email-smtp.<region>.amazonaws.com`, port 587, TLS, SES SMTP credentials |
| `migrate` | One-off ECS task run by the pipeline before the service update | Container Apps Job | Connection string |
| `db` | RDS for PostgreSQL 18, gp3, a database + user per service | Azure Database for PostgreSQL Flexible Server | Endpoint + secret. The image includes the public RDS CA bundle (a Dockerfile step, not code) for `VerifyFull`. |
| `redis` | ElastiCache for Valkey (Redis OSS-compatible), TLS + AUTH | Azure Managed Redis | `ConnectionStrings__Redis=<endpoint>:6379,ssl=true,password=...` |
| `rabbitmq` | Amazon MQ for RabbitMQ (`amqps://` 5671) | No managed RabbitMQ: RabbitMQ on Container Apps, or Azure Service Bus via a second `IMessageTransport` adapter selected by `Messaging__Transport` (seam built in from day one, adapter written only if needed - [ADR 0006](adr/0006-async-messaging-with-outbox.md)) | `RabbitMq__Host` (amqps URI), credentials |
| `mailpit` | Amazon SES (SMTP interface; sandbox mode for the demo) | Azure Communication Services Email (SMTP) | SMTP host/port/credentials |
| `otel-collector` (file exporter) | The **same pinned contrib collector image** as an ECS service (Service Connect name `otel-collector`), loaded with `base.yaml` + `datadog.yaml` when Datadog is the chosen backend, or `base.yaml` + a CloudWatch fragment (`awsemf`, `awsxray`) otherwise. The file fragment is not loaded in the cloud (task storage is ephemeral); stdout JSON logs go to CloudWatch Logs via the awslogs driver as the vendor-free baseline. ADOT is **not** used with Datadog because ADOT is deprecating its third-party exporters, including `datadog` | OTel collector -> Azure Monitor exporter, or the same Datadog fragment | Collector `--config` list and `DD_API_KEY` secret only; apps keep `OTEL_EXPORTER_OTLP_ENDPOINT=http://otel-collector:4317`. Variant: collector as a sidecar per task (localhost endpoint, per-task host tags in Datadog) - still config only |
| `.env` / interpolation defaults | Secrets Manager + task-definition `environment` | Key Vault + Container Apps secrets | Same variable names |
| compose networks | VPC: public subnets (ALB, NAT), private app subnets, private data subnets; security groups per service | VNet + Container Apps environment | - |
| `depends_on` / health checks | ECS container health check + ALB target group `/health/ready`; deployment circuit breaker with rollback | Container Apps probes | - |
| `k6` | k6 from a GitHub Actions job against staging | same | Target base URL |

Prerequisites in the application, so that the cloud really needs **no code change**: relative SPA API URL; adapters enabled by presence of config (P3); `UseForwardedHeaders` with configurable known networks; TLS options carried in connection strings; OTLP-only telemetry; health endpoints; no local file state (Data Protection keys go to Redis or the DB if cookies are ever used). The SignalR Redis backplane is enabled when `ConnectionStrings__Redis` is set and more than one booking-api task runs.

### 9.3 Rough monthly cost (small demo footprint)

**Assumptions:** region **us-east-1** (on-demand list prices as checked 2026-12; `il-central-1` Tel Aviv or `eu-central-1` Frankfurt are typically 10-20 % higher). 730 h/month, single environment, low traffic (< 1 M requests/month, < 10 GB transfer), no Savings Plans or free tier credited. Fargate on **ARM64 (Graviton)**, which the multi-arch images allow.

| Item | Sizing | ~ USD / month |
|------|--------|---------------|
| ECS Fargate (ARM) | gateway 0.25 vCPU/0.5 GB, booking-api 2 x 0.5 vCPU/1 GB, pricing-api 0.25/0.5, notification-worker 0.25/0.5, analytics-api 0.25/0.5, loyalty-api 0.25/0.5, otel-collector 0.25/0.5 = 2.5 vCPU + 5 GB at $0.03238 / vCPU-h and $0.00356 / GB-h | 72 |
| Application Load Balancer | 1 ALB + ~1 LCU | 22 |
| RDS PostgreSQL | db.t4g.micro Single-AZ + 20 GB gp3 | 14 |
| ElastiCache for Valkey | cache.t4g.micro, 1 node | 10 |
| Amazon MQ for RabbitMQ | mq.m7g.medium single-instance (~$0.117/h) + 20 GB | 87 |
| NAT gateway | 1 (single AZ) + a few GB | 34 |
| Public IPv4 addresses | ALB x2 + NAT x1 at $0.005/h | 11 |
| Secrets Manager | ~6 secrets | 2 |
| CloudWatch Logs + metrics + X-Ray | ~5 GB stdout logs (14-day retention), a few custom metrics, sampled traces (CloudWatch fragment; most of this line moves to Datadog if Datadog is chosen) | 10 |
| CloudFront + S3 + Route 53 + SES + ECR cache | Low volume | 3 |
| **Total (demo, single-AZ)** | | **~ $265** |

| Variant | Change | ~ USD / month |
|---------|--------|---------------|
| Cost-optimised demo | RabbitMQ as a Fargate task with EFS instead of Amazon MQ; VPC endpoints or public-IP tasks instead of NAT; Fargate Spot for the worker | ~ 145 |
| Production-like HA | Every service >= 2 tasks across 2 AZs, RDS db.t4g.small Multi-AZ, ElastiCache with replica, Amazon MQ 3-node cluster (mq.m7g.medium), NAT per AZ, WAF | ~ 580-680 |

The managed broker is the largest single item. Validate any real spend in the AWS Pricing Calculator before a decision.

**Datadog (optional backend, not included above).** Billed by Datadog, not AWS. List prices checked 2026-12 (US site, annual billing): Infrastructure Pro $15 per host/month, APM $31 per APM host/month (Fargate tasks are billed with per-task rates instead of hosts), log ingestion $0.10/GB, log indexing $1.70 per million events with 15-day retention. For this footprint (~5 GB logs, ~5 M indexed events, 8-10 Fargate tasks) logs are about $9/month; infrastructure and APM depend on the Fargate per-task billing unit and must be quoted before enabling. A Datadog trial covers a demo. Local use costs nothing beyond the account.

### 9.4 Scaling

| Component | Policy | Notes |
|-----------|--------|-------|
| gateway | Target tracking CPU 60 %, min 2 / max 4 | Stateless |
| booking-api | ALB `RequestCountPerTarget` + CPU 60 %, min 2 / max 6 | Npgsql `Max Pool Size=20` x max tasks must stay < RDS `max_connections` (about 80-110 on t4g.micro); add RDS Proxy beyond that |
| pricing-api | CPU 60 %, min 1 / max 3 | Quotes are cacheable (same HybridCache pattern) if needed |
| notification-worker | Step scaling on Amazon MQ queue depth, min 1 / max 3 | `prefetch` 16; idempotent consumer makes redelivery safe |
| RDS | Vertical (instance class); read replica for CQRS read models if read load dominates | Writes stay on the primary |
| ElastiCache | Vertical; cluster mode not needed at this size | - |

### 9.5 Failure modes

| Failure | Effect | Mitigation |
|---------|--------|------------|
| Task crash / OOM | ALB drains it, ECS replaces it | Min 2 tasks per HTTP service; health checks |
| AZ outage | Half the capacity is lost | Services spread across 2 AZs; RDS Multi-AZ failover 60-120 s, covered by EF retry for transient errors |
| Bad deployment | Health checks fail | ECS deployment circuit breaker auto-rollback; migrations are backward compatible (expand/contract, DBA convention in F-10/F-34) |
| RDS failover / maintenance | 503s for about 1-2 min | Retry on transient errors, `Retry-After`; maintenance window off-peak |
| ElastiCache node loss | Cache misses, higher DB load | Graceful bypass (section 5.3); replica in HA variant |
| Amazon MQ single-instance maintenance | Broker unavailable for minutes | Transactional outbox buffers events; cluster in HA variant |
| SES sandbox / throttling | Emails only to verified addresses; throttled sends retry | Production access request before go-live; DLQ + replay |
| Region outage | Full outage | Out of scope; RDS automated snapshots (7 days) give RPO <= 5 min with PITR, RTO measured in hours by redeploying from IaC |

### 9.6 CI/CD promotion (B-24)

```mermaid
flowchart LR
  pr["PR: build, test,<br/>compose smoke, scans"] --> main["merge to main"]
  main --> pub["publish to GHCR<br/>sha-&lt;short&gt;, multi-arch,<br/>SBOM + provenance"]
  pub --> dev["deploy dev<br/>(automatic)"]
  tag["tag v*"] --> rel["retag same digest<br/>vX.Y.Z + GitHub Release"]
  rel --> stg["deploy staging<br/>(environment: staging)"]
  stg -->|"required reviewer"| prod["deploy prod<br/>(environment: production)"]
```

- **Build once, promote by digest.** Environments differ only in configuration. Task definitions are rendered with `image@sha256:...`, never `:latest`.
- **Auth:** GitHub OIDC -> an IAM role per environment (`aws-actions/configure-aws-credentials`). There are no long-lived AWS keys.
- **Steps per environment:** run the `migrate` one-off task (fail = stop) -> `amazon-ecs-deploy-task-definition` per service with `wait-for-service-stability` -> k6 `smoke` against the environment -> automatic rollback on failure.
- **Registry:** ECS pulls via an ECR pull-through cache rule for `ghcr.io` (credentials in Secrets Manager), which removes the runtime dependency on GHCR availability.
- **IaC (if a deploy is approved):** Terraform or AWS CDK in `deploy/aws/`, applied by the same pipeline with plan output on PRs. It is not written now.

## 10. Why not Kubernetes now
See [ADR-0011](adr/0011-deployment-topology-and-cloud-target.md). In short: compose gives the reviewer a one-command run, ECS Fargate covers the cloud story with less operational surface, and the container contracts (env config, health endpoints, OTLP, stateless) transfer to Kubernetes unchanged if the platform grows.

## 11. Traceability

| Requirement / feature | Where satisfied in this design |
|-----------------------|--------------------------------|
| B-01 / F-40 Docker + compose | Sections 2.1-2.7 |
| B-02 / F-50 API gateway | Sections 2.8, 5, [ADR 0010](adr/0010-api-gateway-yarp.md) |
| B-03 / F-51 Redis cache | Section 6, [ADR 0013](adr/0013-availability-caching-redis.md) |
| B-04 / F-41 Health checks | Section 2.5 |
| B-05 / F-42 Correlation IDs | Section 7.2 |
| B-07, B-23 / F-52 Notification + queue | Sections 2.2, 5.3 |
| B-13 / F-66 Real-time | Sections 2.8, 9.2 (WebSocket via YARP/ALB, Redis backplane) |
| B-18 / F-46 Rate limiting | Sections 2.8, 8.2; policies in [ADR 0016](adr/0016-edge-protection-rate-limiting-and-headers.md), gateway enforcement in [ADR 0010](adr/0010-api-gateway-yarp.md) |
| B-20 / F-63, S-09 Load testing | Section 8 |
| B-24 / F-43 CI/CD + deployment | Sections 3, 9.6 |
| B-25 / F-64 Monitoring | Section 7 (OTel -> collector -> files; Datadog dashboards and monitors as code when enabled; file-based report - coverage risk D-19), [ADR 0012](adr/0012-observability-opentelemetry.md) |
| S-07 / F-32 Architecture diagram | Diagrams in sections 2.1, 7.2, 9.1; C4 views in [`README.md`](README.md) |

## 12. Open questions for the human (gate G2)

Status after Architecture Lead consolidation (2026-12-06); open items are in the
[decisions table for Anton](README.md#decisions-requiring-anton-at-g2).

| # | Question | Recommendation | Status |
|---|----------|----------------|--------|
| Q1 | Default observability backend (previously: Grafana LGTM or the Aspire dashboard) | - | **Decided by Anton 2026-12-06 (D-07):** full OpenTelemetry, text files as the first exporter, Datadog supported but not configured (section 7, [ADR 0012](adr/0012-observability-opentelemetry.md)). Follow-ups for Anton: D-18 (logging library), D-19 (B-25 dashboards) |
| Q2 | Should a real cloud deployment be done (paid resources), or is the reference design enough? | Documentation only; if wanted, the cost-optimised variant (~$145/month) torn down after the review | **Open - Anton** (D-06) |
| Q3 | Pricing outage: book at the static fallback rate, or reject with 503? | Fallback rate, flagged on the booking | **Open - Anton** (D-05) |
| Q4 | F-53 says booking calls pricing "via the gateway". East-west calls through the north-south edge add a hop and couple internal traffic to edge policies. | Call `pricing-api` **directly** over the internal network; the gateway exposes `/api/prices/*` to the SPA only | **Ruled** by Architecture Lead; F-53 wording is a product follow-up |
| Q5 | JWT signing: shared HS256 key in every validating service, or asymmetric keys + JWKS (security ADRs)? | Asymmetric if the security architect agrees; this removes a secret from gateway and pricing-api | **Resolved** by [ADR 0014](adr/0014-identity-and-access.md): HS256 while booking-api is the only validator (M1-M4), ES256 + JWKS from M5 (section 4.2) |
| Q6 | Migration execution: one-shot `migrate` container (proposed) vs. migrate on API startup | One-shot container (same pattern as the cloud one-off task); DBA to confirm | **Ruled:** one-shot `migrate` container with a separate DDL role; `dba-tech-leader` consulted, confirmation recorded at G2 |

## Sources (cost data, retrieved 2026-12)
- [AWS Fargate pricing](https://aws.amazon.com/fargate/pricing/) and [Vantage - Fargate pricing explained](https://www.vantage.sh/blog/fargate-pricing) (us-east-1 ARM $0.03238 / vCPU-h, $0.00356 / GB-h)
- [Amazon MQ pricing](https://aws.amazon.com/amazon-mq/pricing/) and [CloudBurn - Amazon MQ pricing](https://cloudburn.io/blog/amazon-mq-pricing) (RabbitMQ mq.m7g.medium ~$0.117/h, mq.m7g.large $0.2734/h, storage $0.10/GB-month)
- [Amazon RDS for PostgreSQL pricing](https://aws.amazon.com/rds/postgresql/pricing/) and [Bytebase - db.t4g.micro](https://www.bytebase.com/dbcost/rds/instance/db.t4g.micro/) (~$12/month compute)
- ALB, NAT gateway, public IPv4, ElastiCache, Secrets Manager and CloudWatch figures are AWS published list prices; re-verify in the AWS Pricing Calculator before any spend.
- [Datadog list prices](https://www.datadoghq.com/pricing/list/) (Infrastructure Pro $15, APM $31 per host/month annual; logs $0.10/GB ingest, $1.70 per million indexed events, 15 days).
- Observability component status (collector file / datadog exporters, ADOT exporter deprecation, OTel .NET and JS maturity): sources listed in [ADR 0012](adr/0012-observability-opentelemetry.md#links).

# Deployment view

> **Owner:** `arch-cloud-architect` - **Implemented by:** `devops-tech-leader`
> **Reviewed by:** `arch-architecture-lead`, `arch-security-architect`, `dba-tech-leader`, `dev-qa-engineer`
> **AI-DLC:** Construction 3.2/3.3 NFR Requirements & Design, 3.4 Infrastructure Design; Operation 4.2 Environment Provisioning, 4.4 Observability Setup (design)
> **Status:** Approved at gate **G2** by Anton, 2026-12-06 (D-05, D-06, D-18, D-19, D-21..D-24 applied) - **Date:** 2026-12-06
> **Traces:** R-02, R-32, S-07, S-08, S-09, B-01..B-05, B-07, B-13, B-18, B-20, B-23..B-25 - F-03, F-32, F-40..F-43, F-46, F-50..F-53, F-63, F-64, F-66
> **ADRs:** [0010 Gateway (YARP)](adr/0010-api-gateway-yarp.md), [0011 Topology & cloud target](adr/0011-deployment-topology-and-cloud-target.md), [0012 Observability](adr/0012-observability-opentelemetry.md), [0013 Availability caching](adr/0013-availability-caching-redis.md), [0020 Local Kubernetes with Terragrunt (option B)](adr/0020-local-kubernetes-with-terragrunt.md). Service boundaries and contracts (software architect): [0003](adr/0003-clean-architecture-in-services.md), [0004](adr/0004-service-decomposition-and-evolution.md), [0005](adr/0005-double-booking-prevention.md), [0006](adr/0006-async-messaging-with-outbox.md), [0007](adr/0007-event-sourced-audit-and-cqrs.md), [0008](adr/0008-pricing-integration.md), [0009](adr/0009-frontend-architecture.md); security (security architect): [0014](adr/0014-identity-and-access.md), [0015](adr/0015-gdpr-erasure-with-event-sourcing.md), [0016](adr/0016-edge-protection-rate-limiting-and-headers.md); ids: [0017](adr/0017-public-identifiers-uuidv7.md). Service catalogue: [`services.md`](services.md); overview: [`README.md`](README.md).

## 1. Principles

| # | Principle | Consequence |
|---|-----------|-------------|
| P1 | **One command from a clean clone** | `docker compose up` starts the mandatory stack with no `.env` (all values have dev-safe interpolation defaults). This is **deployment option A, the default**. Option B (local Kubernetes, section 10, human decision D-20, delivered after M5 - D-24) is also one command: `pwsh scripts/k8s.ps1 up`. |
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

    subgraph internal["network: internal (no public ports, loopback-only dev ports)"]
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
      asp["aspire-dashboard<br/>viewer, 127.0.0.1:18888<br/>profile: viewer"]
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
  col -. "viewer fragment" .-> asp
```

Solid edges exist in the mandatory stack or are synchronous; dotted edges are optional or asynchronous.

### 2.2 Services

All .NET services listen on container port **8080** as a non-root user (the .NET 8+ default `APP_UID`). Images are built from `src/**/Dockerfile` (multi-stage, `sdk:10.0` -> `aspnet:10.0-alpine`) and tagged `ghcr.io/${GHCR_OWNER:-local}/<service>:${TAG:-dev}`, so CI pushes exactly what compose builds.

| Service | Image (runtime) | Container port | Host port | Networks | Profile(s) | Milestone / feature |
|---------|-----------------|----------------|-----------|----------|-----------|---------------------|
| `db` | `postgres:18-alpine` | 5432 | `127.0.0.1:5432` | internal | *(core)* | M0 F-03 |
| `migrate` | `postgres:18.7-alpine` running `psql -f db/scripts/booking.sql` (F-40: the DBA-reviewed idempotent script of F-34 instead of an `efbundle`; no .NET build, same image on amd64 and arm64) | - | - | internal | *(core)* | M1 F-10, F-34, F-40 |
| `booking-api` | `booking-api` (`aspnet:10.0-alpine-extra`: the `-extra` variant carries tzdata for the hotel time zone) | 8080 | `127.0.0.1:5080` (Production settings; Swagger UI at `/swagger` only with `SWAGGER_UI=true`) | edge, internal, observability | *(core)* | M0-M1, F-40 |
| `frontend` | `frontend` (`nginxinc/nginx-unprivileged:1.31-alpine`) | 8080 | `127.0.0.1:3000` (F-40: loopback, because the demo signing key and credentials are public defaults) | edge | *(core)* | M2, F-40 |
| `gateway` | `gateway` (YARP, `aspnet:10.0-alpine-extra`, the booking-api base) | 8080 | `127.0.0.1:8080` | edge (fixed address `GATEWAY_EDGE_IP`; observability joins with F-64) | `gateway`, `full` | M5 F-50 |
| `redis` | `redis:8-alpine` (`maxmemory 96mb`, `allkeys-lru`) | 6379 | - | internal | `cache`, `full` | M5 F-51 |
| `rabbitmq` | `rabbitmq:4.4.1-management-alpine` (F-52) | 5672, 15672, 15692 | `127.0.0.1:15672` | internal, observability | `messaging`, `full` | M5 F-52 |
| `notification-worker` | `notification-worker` (`aspnet:10.0-alpine`) | 8080 (health only) | - | internal, observability | `messaging`, `full` | M5 F-52 |
| `mailpit` | `axllent/mailpit` | 1025, 8025 | `127.0.0.1:8025` | internal | `messaging`, `full` | M5 F-52 |
| `pricing-api` | `pricing-api` (`aspnet:10.0-alpine`) | 8080 | - | internal, observability | `pricing`, `full` | M5 F-53 |
| `analytics-api` | `analytics-api` (`aspnet:10.0-alpine`) | 8080 | - | internal, observability | `analytics`, `full` (needs `messaging`) | M6 F-68 |
| `loyalty-api` | `loyalty-api` (`aspnet:10.0-alpine`) | 8080 | - | internal, observability | `loyalty`, `full` (needs `messaging`) | M7 F-71 |
| `otel-collector` | `otel/opentelemetry-collector-contrib` (one pinned release, digest in CI) | 4317, 4318, 13133 | - | observability | `observability`, `full` | M6 F-64 - writes `./observability/data/*.jsonl`; Datadog pipeline only with the `compose.datadog.yaml` overlay ([ADR 0012](adr/0012-observability-opentelemetry.md)) |
| `aspire-dashboard` | `mcr.microsoft.com/dotnet/aspire-dashboard` (tag pinned at F-64) | 18888 (UI), 18889 (OTLP gRPC) | `127.0.0.1:18888` (UI only) | observability | `viewer` only (not in `full`) | M6 F-64 - opt-in live viewer (D-19), fed by the collector's `viewer.yaml` fragment via the `compose.viewer.yaml` overlay; in-memory |
| `k6` | `grafana/k6` | - | - | edge, observability | `loadtest` | M6 F-63 |

No telemetry UI container ships **by default** (human decision D-07, 2026-12-06): the first exporter is text files; Datadog is supported but not configured (section 7). The only UI is the opt-in `viewer` profile (D-19, G2 2026-12-06), loopback-bound.

Notes:
- **Placement (Architecture Lead ruling, aligned with [`services.md`](services.md)):** the **SignalR hub** (F-66), the **event store** (F-54) and Booking's own **CQRS read models** (F-55: `read.RoomNightOccupancy`, `read.GuestBookingHistory`) live inside `booking-api` and the `booking` database, so they add no container. The **Analytics read side** (F-68) is a separate event-fed `analytics-api` with its own `analytics` database (long-range aggregations must not compete with the booking write path; Staff/Admin only), and **Loyalty** (F-71) is `loyalty-api` - both follow the same container pattern and profiles.
- **Migrations** run only in the one-shot `migrate` container with the DDL owner role (`booking_migrator`); `booking-api` connects as `booking_app` (DML only) and never migrates on startup. Pricing, analytics and loyalty ship their own bundles in the same `migrate` step when they land. `dba-tech-leader` is the consulted party for this pattern (F-10, F-34).
- **Rolling back a migration that holds history:** the `Down` of `AddEventStore` (F-54) drops `BookingEvents` and with it the event history, which cannot be rebuilt. Outside a throw-away local stack, take `pg_dump --data-only --table='"BookingEvents"'` as `booking_migrator` before migrating down, and keep it with the audit records.
- **Read models (F-55):** `read.*` is derived data. with the owner connection string exported in the operator's shell as `ConnectionStrings__BookingMigrator` (never typed inline, so it stays out of shell history and process lists), `docker compose run --rm -e ConnectionStrings__BookingMigrator booking-api projections verify` reports drift from the event store (exit code 3), and `... projections rebuild` replaces both read models from `BookingEvents` in one locked transaction (searches keep working, writers wait a few seconds; it gives up after a 5 s lock wait). Run `rebuild` after any migration that changes `Rooms` data, since history rows copy room numbers and types.
- Third-party images are pinned to a minor version since F-40 (`postgres:18.7-alpine`, `nginx-unprivileged:1.31-alpine`, `node:24-alpine`, .NET `10.0-alpine`); digests are pinned in CI with F-43.
- **Known limitation (F-40):** booking-api sees the frontend's nginx as the client, so the per-IP limiter of `POST /api/auth/token` is shared by every browser behind it (the per-username limiter is unaffected). nginx forwards only the real `$remote_addr` in `X-Forwarded-For`; trusting it in the API (`UseForwardedHeaders` limited to the proxy's network) lands with the gateway (F-50). *Resolved in F-46:* booking-api trusts `X-Forwarded-For` from the frontend's fixed `edge` address only; F-50 adds the gateway's.

### 2.3 Networks

| Network | Members | Purpose |
|---------|---------|---------|
| `edge` | frontend, gateway, booking-api, k6 | The only network with a published, non-loopback port (3000 core / 8080 full). Models the public subnet. |
| `internal` | everything except the collector | East-west traffic and data stores. Dev ports are bound to `127.0.0.1` only. It is not `internal: true` because Docker then refuses host port publishing, which developers need for `psql` and Swagger. |
| `observability` | services emitting OTLP, rabbitmq (metrics scrape), otel-collector, aspire-dashboard (profile `viewer`) | Keeps telemetry traffic separate from business traffic. The collector's ports are not published to the host; the viewer publishes only its UI on `127.0.0.1:18888`. |

In the cloud the same split is enforced by subnets and security groups (section 9); in deployment option B by pod zone labels and NetworkPolicies (section 10.4).

### 2.4 Volumes

| Volume | Service | Content | Lifecycle |
|--------|---------|---------|-----------|
| `pgdata` | db | PostgreSQL data | Persistent; `docker compose --profile "*" down -v` resets the demo |
| `rabbitmq-data` | rabbitmq | Durable queues | Persistent |
| bind `./observability/data` (rw) | otel-collector | `traces.jsonl`, `metrics.jsonl`, `logs.jsonl` (OTLP JSON lines) and their rotated backups | Git-ignored; rotated by the file exporter (20 MB, 14 files, **14 days** per signal); deleted with `rm -rf observability/data/*`. Directory mode 0700; on Linux the collector runs as the host user (`OTELCOL_USER=$(id -u):$(id -g)` in `.env`) so the bind mount is writable |
| bind `./db/init` (ro) | db | `01-create-databases.sh`: per-service databases + least-privilege users from env | Read-only |
| bind `./deploy/observability` (ro) | otel-collector | Collector config fragments (`otelcol/base.yaml`, `file.yaml`, `datadog.yaml`, `viewer.yaml`); Datadog dashboards/monitors as code (`datadog/`, used only by `scripts/datadog-apply.ps1`) | Read-only, versioned |

Redis has no volume on purpose. It is a cache, and starting cold is a valid state.

### 2.5 Health checks and startup order

| Service | Health check (compose) | Endpoint semantics |
|---------|------------------------|--------------------|
| db | `pg_isready -U $POSTGRES_USER -d booking` | - |
| migrate | exit code 0 | Applies `db/scripts/booking.sql` idempotently as `booking_migrator`, then exits (runs again on every `up`; applied migrations are skipped) |
| booking-api | `wget -qO- http://localhost:8080/health/ready` | `/health/live` = process up; `/health/ready` = the migrated schema is readable as `booking_app` (F-34: one call of `available_rooms`, so a database that is up but not migrated is not ready; one probe at a time, result reused for 2 s, so the anonymous endpoint cannot flood the pool). Pending migrations are not compared there, because `booking_app` may not read `__EFMigrationsHistory` (ADR 0018); in compose (F-40) booking-api starts only after `migrate` completed. Redis, RabbitMQ and Pricing are reported as **Degraded**, never Unhealthy, so an optional dependency cannot take the API out of rotation. |
| pricing-api | same pattern | ready = own DB |
| notification-worker | same pattern (minimal Kestrel host for health) | ready = broker connection; SMTP failure = Degraded |
| gateway | `wget -qO- http://localhost:8080/health/live` | Gateway health does not include downstreams, to avoid cascading restarts. YARP active health checks probe each upstream's `/health/ready` instead. |
| frontend | `wget -qO- http://localhost:8080/healthz` | Static 200 from nginx |
| redis | `redis-cli ping` | - |
| rabbitmq | `rabbitmq-diagnostics -q check_port_connectivity` (F-52: AMQP and management listeners accept connections) | - |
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
| aspire-dashboard (`viewer`) | 0.25 | 256 MiB | | | | |

Budget: the **core** stack needs < 2 GiB RAM, and the **full** stack about 4 GiB (down from ~5.5 GiB now that no Grafana stack runs - D-07). Both fit a 16 GB laptop and a standard GitHub-hosted runner (4 vCPU / 16 GB).

### 2.7 Profiles and run modes

| Mode | Command | Services | Use |
|------|---------|----------|-----|
| **Core** (M0-M4) | `docker compose up` | db, migrate, booking-api, frontend | Mandatory submission; the reviewer's default |
| **Full** (M5+) | `docker compose --env-file deploy/full.env up` | core + gateway, redis, rabbitmq, notification-worker, mailpit, pricing-api, analytics-api (M6), loyalty-api (M7), otel-collector (writes files) | Full microservices demo |
| Core + telemetry files | `docker compose --env-file deploy/observability.env up` | core + otel-collector | Telemetry files for the mandatory stack without the other bonuses |
| Datadog (optional) | `DD_API_KEY=... DD_SITE=... docker compose -f compose.yaml -f deploy/observability/compose.datadog.yaml --env-file deploy/full.env up` | full; the collector also loads `datadog.yaml` | Supported but not configured (section 7.5); files keep being written |
| Live viewer (optional, D-19) | `docker compose -f compose.yaml -f deploy/observability/compose.viewer.yaml --env-file deploy/full.env --profile full --profile viewer up` (or `--env-file deploy/observability.env --profile observability --profile viewer` for core + collector; a `--profile` flag replaces `COMPOSE_PROFILES` from the env file) | full (or core + collector) + aspire-dashboard; the collector also loads `viewer.yaml` | Open `http://127.0.0.1:18888`; files keep being written (section 7.4) |
| Single bonus | `docker compose --profile cache up` (+ set the matching env var) | core + that profile | Developing one bonus in isolation |
| Load test | `bash scripts/load-test.sh` (all scenarios, report in `tests/load/results/`), or one: `docker compose --env-file deploy/full.env --profile loadtest run --rm k6 run search_load.js` | full + k6 | F-63 |

`deploy/full.env` is committed and contains **no secrets**, only `COMPOSE_PROFILES=full` and the internal service URLs that switch on adapters (P3), e.g. `REDIS_HOST=redis` (F-51: compose builds the connection string with the ACL user and `REDIS_PASSWORD`), `RABBITMQ_HOST=rabbitmq`, `PRICING_BASE_URL=http://pricing-api:8080`, `OTLP_ENDPOINT=http://otel-collector:4317`, `API_UPSTREAM=http://gateway:8080`. `deploy/observability.env` (also committed, no secrets) holds only `COMPOSE_PROFILES=observability` and `OTLP_ENDPOINT=http://otel-collector:4317`. Dev credentials keep their interpolation defaults from `compose.yaml`. The profile `full` is attached to every bonus service alongside its own profile. Datadog secrets are never in these files.

Minimal excerpt (illustrative, final file owned by DevOps):

```yaml
services:
  booking-api:
    build: { context: ., dockerfile: src/Booking.Api/Dockerfile }
    image: ghcr.io/${GHCR_OWNER:-local}/booking-api:${TAG:-dev}
    environment:
      ConnectionStrings__BookingDb: Host=db;Database=booking;Username=booking_app;Password=${BOOKING_DB_PASSWORD:-dev-only-booking}
      ConnectionStrings__Redis: ${REDIS_HOST:+${REDIS_HOST}:6379,user=booking,password=${REDIS_PASSWORD:-dev-only-redis}}  # empty = in-memory only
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

Viewer overlay `deploy/observability/compose.viewer.yaml` (D-19, the whole file, illustrative; combining it with the Datadog overlay needs a command listing all four fragments):

```yaml
services:
  otel-collector:
    command: ["--config=/etc/otelcol/base.yaml", "--config=/etc/otelcol/file.yaml", "--config=/etc/otelcol/viewer.yaml"]
    environment:
      VIEWER_OTLP_KEY: ${VIEWER_OTLP_KEY:-dev-only-viewer-key}
  aspire-dashboard:
    image: mcr.microsoft.com/dotnet/aspire-dashboard:${ASPIRE_DASHBOARD_VERSION:-<pinned at F-64>}
    profiles: [viewer]
    environment:
      Dashboard__Frontend__AuthMode: Unsecured        # acceptable only because of the loopback binding below (RR-13)
      Dashboard__Otlp__AuthMode: ApiKey
      Dashboard__Otlp__PrimaryApiKey: ${VIEWER_OTLP_KEY:-dev-only-viewer-key}
    ports: ["127.0.0.1:18888:18888"]                  # UI only; OTLP 18889 stays on the observability network
    networks: [observability]
    deploy: { resources: { limits: { cpus: "0.25", memory: 256M } } }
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

| Aspect | Local - option A (default) | Local - option B (section 10, after M5 - D-24) | CI (GitHub Actions) | Reference cloud (AWS, documentation only) |
|--------|-------|-------|---------------------|-------------------------------------------|
| Orchestrator | Docker Compose v2 | kind cluster (1 node) provisioned by Terragrunt + OpenTofu | Compose on `ubuntu-latest` runner; optional `k8s-smoke` job runs option B (D-23) | ECS Fargate (EKS as a documented variant, D-21) |
| Database | `postgres:18-alpine` container | Same image as a StatefulSet + PVC | Testcontainers (integration tests) + compose (smoke/E2E) | RDS for PostgreSQL 18 |
| Config source | Interpolation defaults, optional `.env`, `deploy/full.env` | Helm values with the **same** env names and values; Kubernetes Secrets generated by IaC | Workflow env + GitHub encrypted secrets | Task definition env + Secrets Manager |
| Images | Built locally | Built by `docker compose build`, side-loaded with `kind load`; or pulled from GHCR by digest | Built and scanned per PR (not pushed); pushed to GHCR on `v*` tags (semver + `sha-*`, F-43) | Pulled by digest via ECR pull-through cache for `ghcr.io` |
| Telemetry backend | otel-collector -> OTLP JSON files in `./observability/data`; Datadog only via the overlay (off by default); optional live viewer via the `viewer` overlay (D-19) | Same collector image and fragments -> the same host folder through a kind mount; Datadog by `-Datadog`, viewer by `-Viewer` switch | Collector -> files, uploaded as a workflow artifact (`retention-days: 14`); config fragments validated (`base+file`, `base+file+datadog` with a dummy key, `base+file+viewer`); k6 summary artifact | Same contrib collector (ECS service) -> Datadog when enabled, or a CloudWatch fragment (`awsemf` + `awsxray`); stdout JSON -> CloudWatch Logs always |
| Email | Mailpit | Mailpit | Mailpit | SES (SMTP interface) |
| `ASPNETCORE_ENVIRONMENT` | `Development` | `Development` | `Ci` | `Production` |

CI jobs related to deployment (F-02, F-43): `build-test` -> `compose-smoke` (`docker compose up --wait` core, then full; Playwright E2E and a k6 smoke against it) -> `publish` (multi-arch `linux/amd64,linux/arm64` images, SBOM + provenance, Trivy scan) on `main` / `v*`. **As built in F-43:** `release.yml` publishes on `vX.Y.Z` tags only, after calling the whole `ci.yml`; a push to `main` publishes nothing, because no environment deploys from `main` while the cloud target is documentation only (D-06). Images are built for both platforms with the SDK and Node stages on `$BUILDPLATFORM` (only the runtime stage's `apk upgrade` runs under QEMU for arm64), gated by Trivy before the push, and carry an SBOM, BuildKit provenance (`mode=max`) and a signed GitHub build attestation. `ci.yml` also runs `security-scan` (gitleaks, Trivy config and lock-file scans), `codeql` and `dependency-review`. Option B (after M5, D-24) adds `iac-lint` (every PR touching `deploy/k8s/**`) and the `k8s-smoke` job on deploy-path PRs + nightly + manual (D-23, section 10.9).

## 4. Configuration and secrets

### 4.1 Rules
- **Precedence:** `appsettings.json` (non-secret defaults) < `appsettings.{Environment}.json` < environment variables (`Section__Key`). There is no per-environment config inside images beyond these.
- **Secrets only via env vars** injected by the platform. Locally they are dev-only defaults that are clearly labelled as such. `.env` is git-ignored and `.env.example` documents every variable. gitleaks runs in CI (F-43).
- **Validated at startup:** options classes use `ValidateDataAnnotations().ValidateOnStart()`, so a misconfigured container fails fast and does not degrade silently. The exception is the optional adapters, where an empty value is valid (P3).
- **Per-service least privilege:** each service has its own PostgreSQL runtime user (DML only) and database, a separate DDL owner used only by `migrate`, and its own RabbitMQ user with least-privilege permissions on the per-environment vhost (`/hotel`).

### 4.2 Variables per service

| Service | Non-secret configuration | Secrets |
|---------|--------------------------|---------|
| booking-api | `ASPNETCORE_ENVIRONMENT`, `Hotel__TimeZone` (IANA id of Hotel 1 for the hotel-zone "today", D-09; same compose value as the frontend's `HOTEL_TIME_ZONE`), `ConnectionStrings__Redis` (host part), `RabbitMq__Host`, `RabbitMq__VirtualHost`, `Pricing__BaseUrl`, `Jwt__Issuer`, `Jwt__Audience`, `RateLimiting__Availability__PermitLimit`, `ForwardedHeaders__KnownNetworks`, `OTEL_EXPORTER_OTLP_ENDPOINT`, `OTEL_SERVICE_NAME`, `OTEL_RESOURCE_ATTRIBUTES` | `ConnectionStrings__BookingDb`, `Redis__Password`, `RabbitMq__Password`, `Jwt__SigningKey` (issuer key), `ServiceAuth__Clients__*__SecretHash` (M5) |
| migrate | - | `ConnectionStrings__BookingMigrator` (DDL owner) |
| pricing-api | `Pricing__Rules__*`, `Jwt__JwksUrl`, OTEL vars | `ConnectionStrings__PricingDb` |
| notification-worker | `RabbitMq__Host`, `Smtp__Host`, `Smtp__Port`, `Smtp__UseTls`, `Smtp__From`, `Booking__InternalUrl`, OTEL vars | `ConnectionStrings__NotificationDb`, `RabbitMq__Password`, `Smtp__Username`, `Smtp__Password`, `ServiceAuth__ClientSecret` |
| analytics-api, loyalty-api | `RabbitMq__Host`, `Jwt__JwksUrl`, OTEL vars | `ConnectionStrings__AnalyticsDb` / `__LoyaltyDb`, `RabbitMq__Password`, `ServiceAuth__ClientSecret` (catch-up feed) |
| gateway | `ReverseProxy__Clusters__*__Destinations__*__Address`, `Cors__AllowedOrigins`, `RateLimiting__*`, `Jwt__JwksUrl`, OTEL vars | - |
| frontend (nginx) | `API_UPSTREAM` (envsubst template), `HOTEL_TIME_ZONE` (rendered into a `<meta>` flag; D-09, until M7), `BROWSER_TELEMETRY` (`off` default; optional M6 stretch, ADR 0012 section 7) | - |
| otel-collector | `--config` fragment list (`base.yaml` + `file.yaml` by default), `DD_SITE` (only with the Datadog overlay), `OTELCOL_USER` (Linux bind-mount ownership) | `DD_API_KEY` (only with the Datadog overlay; only this container receives it); `VIEWER_OTLP_KEY` (only with the viewer overlay; dev-only default) |
| aspire-dashboard (profile `viewer`) | `Dashboard__Frontend__AuthMode=Unsecured` (loopback only), `Dashboard__Otlp__AuthMode=ApiKey` | `Dashboard__Otlp__PrimaryApiKey` = `VIEWER_OTLP_KEY` |
| db (local only) | `POSTGRES_USER`, `POSTGRES_DB` | `POSTGRES_PASSWORD`, `BOOKING_DB_PASSWORD`, `BOOKING_MIGRATOR_PASSWORD`, `PRICING_DB_PASSWORD`, `NOTIFICATION_DB_PASSWORD`, `ANALYTICS_DB_PASSWORD`, `LOYALTY_DB_PASSWORD` |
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
| `Serilog__MinimumLevel__Default` | `Information` (`Warning` for `Microsoft.AspNetCore`) | Serilog configuration (D-18); stdout uses the compact JSON formatter; the OTLP sink reads `OTEL_EXPORTER_OTLP_ENDPOINT`, `OTEL_SERVICE_NAME` and `OTEL_RESOURCE_ATTRIBUTES` above, so logs and spans share one resource |

`.env.example` lists `DD_API_KEY=` and `DD_APP_KEY=` as **empty placeholders** with a comment that they are only needed for the optional Datadog overlay; `DD_SITE=` defaults to `datadoghq.com` in the overlay. `VIEWER_OTLP_KEY=` is listed the same way for the optional viewer overlay.

**Token signing (aligned with [ADR 0014](adr/0014-identity-and-access.md), RR-02):**
- **M1-M4:** booking-api is the only issuer **and** the only validator, so an
  HS256 key (`Jwt__SigningKey`, >= 256 bit) is used. Startup fails outside
  `Development` if the documented dev key is configured.
- **From M5** (implemented in F-50 for booking-api and the gateway): the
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
| Redis (via cache wrapper) | 5 consecutive failures | 30 s | Bypass the cache: search reads the database (F-51: without the current generation tokens no entry is trusted) |
| YARP passive health | 5xx/connect failures on a destination | 30 s reactivation | Destination removed from the pool. With one replica, the client gets 503 + ProblemDetails. |

### 5.3 Graceful degradation per dependency

| Dependency down | Availability search | Create / update / cancel booking | Notifications | Health | Signal |
|-----------------|--------------------|----------------------------------|---------------|--------|--------|
| **PostgreSQL** | 503 ProblemDetails + `Retry-After` | 503, nothing written | Paused (no new events) | `ready` = Unhealthy -> removed from LB | Alert: critical |
| **Redis** | Served from the DB (slower, still correct; F-51) | Unaffected (cache not on write path) | Unaffected | Degraded | `cache_errors_total`, breaker state |
| **RabbitMQ** | Unaffected | Unaffected; events persist in the **transactional outbox** (same DB transaction as the booking) and flush on recovery | Delayed, not lost | Degraded | `outbox_pending` gauge, outbox age |
| **pricing-api** | Prices from static rate $100/night (A-02), result flagged `priceSource: "Fallback"` | Booking uses the static rate and records `PriceSource = Fallback`; no booking fails because of pricing | Unaffected | Degraded | `pricing_fallback_total` |
| **analytics-api / loyalty-api** | Unaffected | Unaffected (events wait in their queues) | Unaffected | Their own readiness only | Queue depth |
| **SMTP (Mailpit / SES)** | Unaffected | Unaffected | Retried then dead-lettered (`notification_dead_letter_total`); replayable from `notification.dead-letter` | Worker Degraded | Alert: warning |
| **otel-collector** | Unaffected | Unaffected | Unaffected | - | OTLP exporter drops after its bounded queue; telemetry files have a gap; stdout JSON logs remain |
| **Datadog** (when enabled) | Unaffected | Unaffected | Unaffected | - | Datadog exporter retries then drops; the file pipeline is independent and keeps writing |
| **gateway** (full mode) | Core path `:3000` still works locally; in cloud ALB health checks replace the task | same | - | - | ALB 5xx alarm |

The pricing fallback was **decided by Anton at G2, 2026-12-06 (D-05)**: book at the static $100/night rate, flagged `PriceSource = Fallback` and metered (`pricing_fallback_total`); a booking is never rejected with 503 because pricing is down.

## 6. Caching architecture (F-51, B-03)

Full rationale in [ADR-0013](adr/0013-availability-caching-redis.md). Summary:

| Aspect | Design |
|--------|--------|
| What | Only the **anonymous availability search result** (`GET /api/rooms/availability`), i.e. rooms + quoted prices for a date range and filters. No guest data, tokens or bookings are cached. |
| Pattern | Cache-aside through **`HybridCache`**: L1 in-process memory + L2 Redis (`IDistributedCache`), with built-in per-key stampede protection |
| Key | `avail:v1:h{hotelId}:{checkin:yyyyMMdd}:{checkout:yyyyMMdd}:{filterHash}:g{generationHash}` (F-51). `filterHash` = first 16 hex chars of SHA-256 over the normalised, sorted filter set; as built it is always the empty set: the F-61 filters (room type, nightly price range) narrow the cached unfiltered result of the stay in memory, so filter combinations share one entry, one invalidation and the hit rate (a hotel has tens of rooms). `v1` is bumped when the DTO shape changes. |
| Generations (F-51) | One random token per hotel-month in Redis (`avail:v1:h{hotelId}:gen:m{yyyy-MM}`); the entry key ends with `:g{hash of the tokens of every month the stay touches}`. Replaces the tags: a probe showed HybridCache tag invalidation is not seen by other instances (ADR 0013 fallback) |
| TTL | L2 60 s, L1 10 s, +/- 10 % jitter. TTL is the safety net; invalidation is the primary mechanism. |
| Invalidation | After a booking create/update/cancel **commits**, booking-api renews the generation token of every month the old **and** new date ranges touch (F-51; was `RemoveByTagAsync` in the design). This is in-process and does not depend on the broker. Pricing rules are static configuration in scope, so a rule change is bounded by the 60 s TTL; a `PriceRulesChanged` event that invalidates `avail:h{hotelId}` is a documented later addition (not in the v1 event catalogue). |
| Multi-instance | Every search reads the month tokens from Redis (one `MGET`), so a renewal is seen by every instance on its next search, L1 included. |
| Correctness | The **write path never reads the cache**. Create/update check availability in the DB transaction, and the exclusion constraint is the final arbiter. A stale "available" result costs at most one 409 "room just taken", which the UI handles (F-21). |
| Redis config | `maxmemory 96mb` (local) and `allkeys-lru`, no persistence; ACL user `booking` limited to `avail:*` keys and data commands, default user off (T-36); TLS + AUTH in cloud |
| Metrics | `cache_requests_total{result=hit|miss|bypass}` (meter `Booking.Cache`), `cache_invalidations_total{outcome}`, `cache_errors_total`; hit ratio in the telemetry report (and the Datadog Dependencies dashboard when enabled); target >= 70 % hit ratio under the k6 search scenario |

## 7. Observability architecture (F-42, F-64, B-05, B-25)

Full rationale in [ADR-0012](adr/0012-observability-opentelemetry.md). **Human decision (Anton, 2026-12-06, D-07):** "Full OpenTelemetry support. As a first exporter - text files. Optional - DataDog exporter (supported but not configured)." **G2 decisions (2026-12-06):** D-18 - logs keep **Serilog** (JSON console + `Serilog.Sinks.OpenTelemetry`); D-19 - an opt-in local **viewer** profile (Aspire dashboard) fed by the same collector.

### 7.1 Signals

| Signal | Producer (every .NET service; OpenTelemetry .NET SDK for traces and metrics, Serilog for logs) | Local pipeline | Cloud pipeline |
|--------|----------|----------------|----------------|
| **Logs** | `ILogger<T>` / `[LoggerMessage]` in code -> **Serilog** (D-18): compact JSON to stdout (always) + `Serilog.Sinks.OpenTelemetry` (OTLP, when the endpoint is set). `correlation.id` from `LogContext`, trace/span ids, the same resource attributes as the SDK, user subject id only (no PII); redaction by destructuring policies per ADR 0012 section 3 | `docker compose logs`; collector -> `logs.jsonl` | stdout -> CloudWatch Logs (awslogs driver, 14 days); OTLP -> collector -> Datadog (when enabled) |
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
  Note over G: Accept the id if it is 1 to 64 letters, digits or hyphens, else generate a UUIDv7.<br/>Start a new root span - an inbound traceparent from the internet is not trusted.<br/>Add the id to the span and to Baggage.
  G->>A: forward with X-Correlation-ID, traceparent, baggage
  Note over A: Middleware: Serilog LogContext property correlation.id, Activity tag correlation.id
  A->>P: GET /api/prices/quote (+ X-Correlation-ID via DelegatingHandler, traceparent)
  P-->>A: quote
  A->>DB: INSERT booking + AuditLog(CorrelationId) + outbox row (one transaction)
  A-->>G: 201 + X-Correlation-ID
  G-->>B: 201 + X-Correlation-ID (errors: ProblemDetails with traceId + correlationId)
  A--)Q: outbox publish: BookingCreated (headers X-Correlation-ID, correlation-id, traceparent from the outbox row)
  Q--)N: consume -> restore correlation.id into the Serilog LogContext, continue the trace
  N->>N: send email (span: smtp.send)
```

In core mode (no gateway), booking-api's own middleware performs the accept-or-generate step, so the behaviour is identical. Inbound IDs are validated so that log injection is not possible. Every log record carries `correlation.id` through Serilog's `LogContext` (`Enrich.FromLogContext`); `AuditLog.CorrelationId` stores the same value (F-18).

**Implemented in F-42 (core mode):** `Booking.Api/Observability/CorrelationId.cs` is the first middleware: it accepts or generates the id, echoes it on every response (errors included), tags `Activity.Current` and pushes `correlation.id` into the `LogContext`. `ICorrelationContext` (Application) hands the id to the `AuditInterceptor`, which falls back to the trace id outside a request. `LoggingSetup.cs` configures Serilog: compact JSON to stdout, `service.name=booking-api`, levels from the `Serilog` configuration section, and one request line (`HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed} ms`, path without query string; `Verbose` for `/health/*`, `Error` for 5xx). The compose connection string sets `GSS Encryption Mode=Disable` so Npgsql does not attempt GSS encryption, whose failed probe printed a non-JSON `libgssapi_krb5` line on stderr. The OTLP log sink, trace/metric exporters and the collector follow in F-64; the problem body keeps `traceId` and the correlation id travels in the response header, as `openapi.yaml` specifies.

### 7.3 Sampling, retention, privacy

| Environment | Sampling | Retention |
|-------------|----------|-----------|
| Local / CI | 100 % (parent-based always-on) | Telemetry files: rotated at 20 MB, max 14 backups, **max 14 days** per signal; CI artifact `retention-days: 14` |
| Cloud | Parent-based 10 % head sampling + collector **tail sampling** that keeps 100 % of errors and requests slower than 500 ms; the `datadog/connector` computes APM stats **before** sampling | CloudWatch Logs 14 days (stdout); Datadog per the account's plan (logs indexed 15 days at list price) - set to the shortest plan that covers the 14-day rule |

Redaction (ADR 0012 section 3): typed log methods plus Serilog destructuring policies and a masking enricher for guest PII; no header capture; `url.query` dropped on `/api/auth/*` and `/hubs/*` (`access_token`); the collector's `transform/redact` processor deletes `http.request.header.authorization`, any `*.email` / `*.phone` attribute and masks e-mail and JWT-shaped substrings in log bodies for **every** exporter; the Datadog pipeline additionally drops `client.address` and `user_agent.original`. Npgsql spans record SQL text without parameter values. Guest PII never appears in telemetry (GDPR, F-62); telemetry files still hold pseudonymous ids and (locally) IP addresses, so they are treated as Confidential operational data ([threat model](../security/threat-model.md) T-53).

### 7.4 Reading telemetry locally, and dashboards

No telemetry UI ships by default (D-07); the opt-in **viewer** profile below adds one (D-19). Each line of a `.jsonl` file is one OTLP/JSON export request (`resourceSpans` / `resourceMetrics` / `resourceLogs`; trace and span ids are hex strings; enums such as span status are integers).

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

**Opt-in live viewer (D-19, decided by Anton at G2 2026-12-06).** Compose profile **`viewer`** runs the standalone **Aspire dashboard**, fed by the same collector through the `viewer.yaml` fragment (an extra `otlp/viewer` exporter behind the same `transform/redact` processor); the file exporter stays the default and keeps writing. Start it with the command in 2.7 and open `http://127.0.0.1:18888` (structured logs filterable by `correlation.id`, trace waterfalls, metrics per service).

| Choice | Why |
|--------|-----|
| **Aspire dashboard (chosen)** | OTLP-native (no translation), one container, ~100-200 MB RAM, starts in seconds, logs + traces + metrics in one UI, MIT; nothing persisted, so the files stay the record |
| Grafana LGTM (not chosen) | ~1-1.5 GB RAM, minutes to start, and a second set of dashboards to maintain next to Datadog's |

Security: the UI runs unauthenticated (`Dashboard__Frontend__AuthMode=Unsecured`), which is acceptable only because the port is published on `127.0.0.1` and the profile is never part of `full` or the cloud design; OTLP ingest is not published and requires the `VIEWER_OTLP_KEY` API key (threat model RR-13). Effort: ~+0.5 h on F-64 (config only, no code).

**B-25 coverage (D-19):** Datadog dashboards and monitors as code, the file-based `telemetry-report`, and the opt-in `viewer` profile for a live local view.

### 7.5 Datadog - supported but not configured

| Step | How |
|------|-----|
| 1. Secrets | Put `DD_API_KEY` (and `DD_SITE`, e.g. `datadoghq.eu`; default `datadoghq.com`) in the shell environment or a git-ignored env file. Never in `deploy/*.env` |
| 2. Start | `docker compose -f compose.yaml -f deploy/observability/compose.datadog.yaml --env-file deploy/full.env up` - the overlay adds `datadog.yaml` to the collector's `--config` list and passes the two variables; compose refuses to start if `DD_API_KEY` is empty |
| 3. Dashboards and monitors (optional) | `pwsh scripts/datadog-apply.ps1` with `DD_API_KEY` + `DD_APP_KEY` set - creates or updates the versioned dashboards and monitors |
| 4. Turn off | Start without the overlay. Files were written all along |

What the fragment contains: `datadog/connector` (APM stats from all spans), `datadog` exporter (`api.key: ${env:DD_API_KEY}`, `api.site: ${env:DD_SITE}`), a `transform/datadog-egress` processor (drops IPs and user agents) and pipelines `traces/datadog`, `metrics/datadog`, `logs/datadog` that share the `otlp` receiver with the file pipelines. Stability: Datadog exporter and connector are **beta**, the file exporter **alpha** - the collector release is pinned and every fragment combination (`base+file`, `+datadog`, `+viewer`) is validated in CI. Alternative without our collector: a Datadog Agent with OTLP ingest enabled, by pointing `OTEL_EXPORTER_OTLP_ENDPOINT` at it (config only, but no local files).

### 7.6 As built (F-64, 2026-12-08)

Implemented as designed in sections 7.1-7.5 and ADR 0012, with these differences (reading guide:
[docs/quality/observability.md](../quality/observability.md)):

| Design | As built | Why |
|--------|----------|-----|
| `AddPlatformObservability()` in `BuildingBlocks.Observability` | As designed: `src/BuildingBlocks.Observability/PlatformObservability.cs`, used by all four .NET services; OTLP (gRPC) for traces, metrics and logs only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set; Serilog's OTLP sink reads the same `OTEL_*` configuration | - |
| Gateway does not trust inbound `traceparent` | Hosting's `DistributedContextPropagator` extracts nothing in the gateway, **and** the SDK's default propagator is plain W3C trace context | The SDK's ASP.NET Core instrumentation re-extracts the parent with its composite (trace context + baggage) propagator; with it on, a forged `traceparent` became the parent of the gateway span (found by the telemetry smoke test, covered by an integration test with the SDK on) |
| `outbox.publish` span | The relay's publish starts `outbox.publish` (Producer) from the `traceparent` stored in the outbox row; RabbitMQ.Client's own publish span is its child | Without it RabbitMQ.Client injected the relay's own root trace and the request -> worker trace broke at the outbox |
| StackExchange.Redis instrumentation (beta) | Not added; cache behaviour is visible through `cache_*` metrics and the availability span latency | `HybridCache` owns the multiplexer, so the instrumentation has nothing to hook without a second connection; beta dependency avoided |
| Custom meter `Hotel.Booking` (`bookings_created_total`, `booking_conflicts_total`, `outbox_pending`, `outbox_oldest_age_seconds`, `notifications_sent_total`, `notification_dead_letter_total`) | Not added; business counts come from server spans (report) and HTTP metrics (Datadog dashboard); queue depth and dead letters from RabbitMQ's per-queue metrics (`/metrics/detailed?family=queue_coarse_metrics`, second scrape job) | Same answers without touching booking code that F-62 and F-66 change in parallel; the meters can follow without config changes (`Hotel.*` is already exported) |
| Serilog destructuring policies / masking enricher (T-43) | As designed: `PiiRedaction` (destructuring policy + enricher) in `BuildingBlocks.Observability`, ahead of both sinks; `RedactionTests` | - |
| One `observability` compose network | Split per peer group: `otlp` (booking-api, pricing-api, notification-worker), `otlp-edge` (gateway), `metrics-rabbitmq` (broker metrics port), `viewer` (collector and dashboard only) | Security review: the frontend and data stores must not reach the collector, and only the collector may reach the unauthenticated dashboard |
| Monitor "outbox age > 60 s" | `rabbitmq-backlog` monitor (ready messages per queue) plus `rabbitmq-dlq`; `http-5xx-rate`, `availability-p95` as designed | `outbox_oldest_age_seconds` meter not built (row above); a growing broker backlog is the observable symptom |
| `host.name` for Datadog via `OTEL_RESOURCE_ATTRIBUTES` | `resourcedetection/datadog` (env, system) in `datadog.yaml` | Configuration in one place, only when Datadog is on |
| Collector health check in compose | None (the contrib image has no shell); services wait for `service_started` (`required: false`) | Exporters queue and retry; the telemetry smoke test is the end-to-end check |
| Browser telemetry stretch (7) | Not built | Optional, off by default in the design |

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

### 8.3 As built (F-63)

Scenarios in [`tests/load/`](../../tests/load), runner [`scripts/load-test.sh`](../../scripts/load-test.sh), workflow
[`load-test.yml`](../../.github/workflows/load-test.yml), results in
[`docs/quality/performance.md`](../quality/performance.md).

| Design | As built | Why |
|--------|----------|-----|
| Dataset: seed + 2,000 bookings over 180 days | `seed.js`: ~615 stays of 1-4 nights over 180 days (~70 % occupancy) | 12 rooms x 180 days hold 2,160 room-nights; 2,000 bookings do not fit |
| `smoke`: 1 VU for 1 min | 1 VU, one pass over every operation (guest and staff) | A one-minute loop would spend the default search and sign-in budgets of the CI runner |
| Rate limits raised by configuration for load runs | `deploy/loadtest/compose.loadtest.yaml`: gateway search and global limits, booking-api search limits, pricing-api quote limit | The quote limit is per caller address and booking-api is one caller (finding P-1, RR-32) |
| `search_load` cache off: `REDIS_CONNECTION=` empty | booking-api without Redis (`REDIS_HOST=`) **and** 4,000 uniform ranges over 18 months | booking-api's HybridCache keeps a 10 s in-memory layer that has no switch; with the Zipf pool it still served ~80 % of searches |
| `rate_limit`: 40 searches in 60 s | exactly 40 searches, 1.25 s apart (one VU) | Keeps all 40 inside one sliding window; an arrival-rate executor started a 41st in CI |
| - | `capacity.js`: stepped arrival rate 50 -> 800 searches/s | Shows the knee, not only that the budget holds at 50 VUs |
| k6 experimental OpenTelemetry output | Not used: per scenario the runner renders `telemetry-report.ps1` for the k6 window and samples `docker stats` | Client metrics stay in the k6 summary; the service telemetry stays as F-64 designed it |
| Booking -> e-mail in Mailpit < 5 s | Not measured by k6 | Correctness is `messaging-smoke.sh`; the telemetry report shows the RabbitMQ backlog per window |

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
  main --> pub["publish to GHCR<br/>sha-SHORTSHA, multi-arch,<br/>SBOM + provenance"]
  pub --> dev["deploy dev<br/>(automatic)"]
  tag["tag v*"] --> rel["retag same digest<br/>vX.Y.Z + GitHub Release"]
  rel --> stg["deploy staging<br/>(environment: staging)"]
  stg -->|"required reviewer"| prod["deploy prod<br/>(environment: production)"]
```

- **Build once, promote by digest.** Environments differ only in configuration. Task definitions are rendered with `image@sha256:...`, never `:latest`.
- **Auth:** GitHub OIDC -> an IAM role per environment (`aws-actions/configure-aws-credentials`). There are no long-lived AWS keys.
- **Steps per environment:** run the `migrate` one-off task (fail = stop) -> `amazon-ecs-deploy-task-definition` per service with `wait-for-service-stability` -> k6 `smoke` against the environment -> automatic rollback on failure.
- **Registry:** ECS pulls via an ECR pull-through cache rule for `ghcr.io` (credentials in Secrets Manager), which removes the runtime dependency on GHCR availability.
- **IaC (if a deploy is approved):** Terragrunt + OpenTofu, the same toolchain as option B ([ADR 0020](adr/0020-local-kubernetes-with-terragrunt.md)): a `deploy/aws/live/<env>/` tree with ECS, RDS, ElastiCache and Amazon MQ modules, applied by the same pipeline with plan output on PRs. It is not written now (D-06).

### 9.7 EKS variant (continuation of option B) - documentation only

Option B's `platform`, `observability` and `apps` Terragrunt modules and both Helm charts run unchanged on EKS; a `live/aws-eks/` environment would swap only the `cluster` unit (EKS + managed node group) and the `data` unit (managed RDS / ElastiCache / Amazon MQ / SES endpoints, secrets from Secrets Manager through External Secrets; the `hotel-data` chart disabled). The env values change exactly as in the 9.2 mapping.

| Item vs the ECS demo (9.3) | Change | ~ USD / month |
|------|--------|---------------|
| EKS control plane | + $0.10/h | + 73 |
| Compute | 2 x `t4g.medium` on-demand nodes instead of Fargate tasks (- 72 + ~ 49) | - 23 |
| **Total (demo, single-AZ)** | | **~ $315** (vs ~ $265 on ECS) |

Rough list prices for us-east-1; validate in the AWS Pricing Calculator. **Decided by Anton at G2, 2026-12-06 (D-21):** ECS Fargate stays the reference; EKS remains this documented variant ([architecture overview](README.md#decisions-requiring-anton-at-g2)). Both are documentation only (D-06).

## 10. Deployment option B: local Kubernetes (Terragrunt/Terraform)

**Human decision (Anton, 2026-12-06, D-20):** "Deployment: Let's add another deployment option with a locally running K8S cluster and Terragrunt/Terraform IaaC. It will live alongside with Docker Compose option and will let the reviewer decide which one to take." Rationale, options and verified facts: [ADR 0020](adr/0020-local-kubernetes-with-terragrunt.md). Delivered by feature **F-47** **after M5** (Anton's G2 decision D-24, 2026-12-06 - deviation from the M4 recommendation): F-47 starts once the M5 services exist, so the chart is built once for the core and M5 services instead of being re-worked per M5 feature; until then Compose is the only deployment path. Services added after F-47 (M6/M7) bring their chart values and NetworkPolicy rules in their own Definition of Done.

**Ground rules:** Compose (option A) stays the default and the source of truth for the mandatory stack. Option B uses the **same images**, the **same env var names and values** and the **same service DNS names**; nothing in application code knows which orchestrator runs it.

### 10.1 Topology

```mermaid
flowchart LR
  user(["Browser"])
  subgraph host["Developer laptop - Docker Desktop or Docker Engine"]
    subgraph kind["kind cluster hotel - 1 node, kindnet CNI with NetworkPolicy"]
      subgraph nsEdgeOpt["ns envoy-gateway-system - optional edge unit"]
        eg["Envoy Gateway<br/>Gateway API, off by default"]
      end
      subgraph nsHotel["ns hotel - Pod Security restricted"]
        subgraph zEdge["zone edge"]
          fe["frontend<br/>Deployment, NodePort 30300"]
          gw["gateway YARP<br/>Deployment, NodePort 30800"]
        end
        subgraph zInt["zone internal"]
          api["booking-api<br/>Deployment"]
          pr["pricing-api"]
          nw["notification-worker"]
          an["analytics-api, loyalty-api"]
          mig["migrate<br/>Job, Helm pre-install hook"]
        end
        ext["ExternalName Services<br/>db, redis, rabbitmq,<br/>mailpit, otel-collector"]
      end
      subgraph nsData["ns hotel-data - Pod Security baseline"]
        db[("postgres 18<br/>StatefulSet + PVC")]
        rd[("redis 8<br/>Deployment")]
        mq[["rabbitmq 4<br/>StatefulSet + PVC"]]
        mp["mailpit<br/>Deployment"]
      end
      subgraph nsObs["ns hotel-observability"]
        col["otel-collector contrib<br/>Deployment, official chart"]
        pvc[("PVC telemetry<br/>hostPath PV")]
      end
    end
    files[("repo folder<br/>observability/data<br/>traces, metrics, logs jsonl")]
  end
  dd["Datadog<br/>optional, off by default"]

  user -->|"core: 127.0.0.1:3000"| fe
  user -->|"full: 127.0.0.1:8080"| gw
  user -.->|"optional edge unit"| eg
  eg -.-> gw
  gw --> fe
  gw --> api
  gw --> pr
  gw --> an
  fe -->|"core mode /api"| api
  api --> pr
  nw --> api
  mig --> db
  api --> db
  api -.-> rd
  api -.-> mq
  mq -.-> nw
  mq -.-> an
  nw --> mp
  api -.->|"OTLP"| col
  gw -.->|"OTLP"| col
  col --> pvc
  pvc -->|"kind extraMount"| files
  col -.->|"datadog fragment"| dd
```

Edges from `hotel` to `hotel-data` / `hotel-observability` resolve through the `ExternalName` Services, so `Host=db`, `redis:6379`, `http://otel-collector:4317` are the same strings as in compose. The optional Envoy Gateway unit takes the role the ALB has in the cloud; by default YARP is the only L7 proxy ([ADR 0010](adr/0010-api-gateway-yarp.md)).

### 10.2 Compose service -> Kubernetes workload

| Compose service | Kubernetes object (namespace) | Chart / unit | Probes (from the compose health contract, 2.5) | Storage |
|-----------------|-------------------------------|--------------|-----------------------------------------------|---------|
| `db` | StatefulSet `postgres` (1 replica) + headless Service; `ExternalName` `db` in `hotel` (`hotel-data`) | `hotel-data` / `data` | readiness and liveness `exec pg_isready -U $POSTGRES_USER -d booking` | PVC 2 GiB (kind `standard` StorageClass); init script ConfigMap from `db/init/01-create-databases.sh` |
| `migrate` | Job, Helm `pre-install,pre-upgrade` hook, `backoffLimit: 6`, `ttlSecondsAfterFinished: 600` (`hotel`) | `hotel` / `apps` | exit code 0 (Job completion) | - |
| `booking-api` | Deployment (1 replica) + ClusterIP Service `booking-api:8080` (`hotel`) | `hotel` / `apps` | startup `GET /health/live` (failureThreshold 30 x 2 s, replaces `start_period`); liveness `/health/live` every 10 s; readiness `/health/ready` every 10 s, timeout 3 s | `emptyDir` `/tmp` |
| `pricing-api`, `analytics-api`, `loyalty-api` | Deployment + ClusterIP Service (`hotel`) | `hotel` / `apps` | same pattern | `emptyDir` `/tmp` |
| `notification-worker` | Deployment (health-only Kestrel port, no Service needed except for probes) (`hotel`) | `hotel` / `apps` | same pattern (ready = broker connection) | `emptyDir` `/tmp` |
| `gateway` | Deployment + NodePort Service 30800 -> host `127.0.0.1:8080` via `extraPortMappings` (`hotel`) | `hotel` / `apps` | liveness **and** readiness `/health/live` (no downstreams) | `emptyDir` `/tmp` |
| `frontend` | Deployment + NodePort Service 30300 -> host `127.0.0.1:3000` (`hotel`) | `hotel` / `apps` | `GET /healthz` | `emptyDir` for nginx temp paths |
| `redis` | Deployment + Service; `ExternalName` `redis` (`hotel-data`) | `hotel-data` / `data` | `exec redis-cli ping` (with `REDISCLI_AUTH` from the Secret) | none (cache) |
| `rabbitmq` | StatefulSet + Service (5672, 15672, 15692); `ExternalName` `rabbitmq` (`hotel-data`) | `hotel-data` / `data` | `exec rabbitmq-diagnostics -q ping` (liveness), `check_port_connectivity` (readiness) | PVC 1 GiB; definitions (users, vhost `/hotel`, permissions) from a Secret |
| `mailpit` | Deployment + Service (1025, 8025); `ExternalName` `mailpit` (`hotel-data`) | `hotel-data` / `data` | HTTP `/livez` on 8025 | none |
| `otel-collector` | Deployment via the official `open-telemetry/opentelemetry-collector` chart, `mode: deployment`, our pinned contrib image; `ExternalName` `otel-collector` (`hotel-observability`) | `observability` | HTTP `:13133` (`health_check` extension) | PVC bound to a static hostPath PV `/telemetry` on the node = kind `extraMount` of `<repo>/observability/data` |
| `k6` | not deployed; k6 runs on the host / CI against `localhost:8080` | - | - | - |
| networks `edge` / `internal` / `observability` | Pod label `hotel.io/zone` + NetworkPolicies (10.4) | `platform`, `hotel-lib` | - | - |
| `.env` / interpolation defaults | Kubernetes Secrets (generated) + Helm values | `data` | - | - |

Replicas are 1 locally (like compose); the charts expose `replicas` and a PodDisruptionBudget template for a cloud environment.

### 10.3 Terragrunt units and startup ordering

```mermaid
flowchart LR
  cl["cluster<br/>kind node, port mappings,<br/>telemetry mount"] --> pf["platform<br/>namespaces, PSA labels,<br/>default-deny policies,<br/>optional Envoy Gateway"]
  pf --> da["data<br/>generated Secrets,<br/>postgres, redis,<br/>rabbitmq, mailpit"]
  pf --> ob["observability<br/>collector, telemetry PV<br/>profile observability or full"]
  da --> ap["apps<br/>image side-load,<br/>migrate hook Job,<br/>services"]
  ob -.->|"optional dependency"| ap
```

| Stage | Ordering mechanism | Replaces in compose |
|-------|--------------------|---------------------|
| Unit order | Terragrunt `dependency` blocks; `terragrunt run --all apply` walks the graph | `depends_on` between groups |
| Data ready before apps | `data` unit's `helm_release` with `wait = true` (all StatefulSets ready) | `condition: service_healthy` on `db` |
| Schema before APIs | `migrate` hook Job must complete or the `hotel` release fails (`atomic = true` rolls back) | `condition: service_completed_successfully` |
| API before gateway / frontend traffic | Readiness probes keep pods out of Service endpoints; YARP active health checks on `/health/ready` | `condition: service_healthy` on `booking-api` |
| Optional services (redis, rabbitmq, pricing, collector) | Not ordered at all - apps start Degraded and recover (P5), exactly like `required: false` | `required: false` |

### 10.4 Networking and NetworkPolicies

kind's default CNI (kindnet) enforces NetworkPolicy since kind v0.24 ([ADR 0020](adr/0020-local-kubernetes-with-terragrunt.md)). Every namespace gets **default-deny ingress and egress** plus egress to kube-dns (UDP/TCP 53). Allow rules mirror the compose networks (2.3):

| From | To | Port | Mirrors compose |
|------|----|------|-----------------|
| node / outside (NodePort) | `frontend`, `gateway` | 8080 | published ports on `edge` |
| optional Envoy Gateway namespace | `gateway` | 8080 | ALB -> gateway in the cloud |
| `gateway` | `frontend`, `booking-api`, `pricing-api`, `analytics-api`, `loyalty-api` | 8080 | `edge` + `internal` |
| `frontend` | `booking-api` | 8080 | core-mode `/api` proxy |
| `booking-api` | `pricing-api` | 8080 | direct east-west quote |
| `notification-worker`, `analytics-api`, `loyalty-api` | `booking-api` | 8080 | `/internal/*` (path-level protection stays the service token, [ADR 0014](adr/0014-identity-and-access.md)) |
| `hotel` services + `migrate` (zone internal) | `postgres` in `hotel-data` | 5432 | `internal` |
| `booking-api` | `redis` | 6379 | `internal` |
| `booking-api`, `notification-worker`, `pricing-api`, `analytics-api`, `loyalty-api` | `rabbitmq` | 5672 | `internal` |
| `notification-worker` | `mailpit` | 1025 | `internal` |
| all .NET services | `otel-collector` | 4317, 4318 | `observability` |
| `otel-collector` | `rabbitmq` | 15692 | metrics scrape on `observability` |
| `otel-collector` (only with `-Datadog`) | internet, `0.0.0.0/0` except cluster and node CIDRs, private ranges (10/8, 172.16/12, 192.168/16) and link-local 169.254/16 | 443 | Datadog egress (TB6, T-56) |
| kubelet (node) | all pods | probe ports | health checks |

No other egress to the internet is allowed from any pod. Developer access to management surfaces is `kubectl port-forward` (binds `127.0.0.1` only): `pwsh scripts/k8s.ps1 forward db|rabbitmq|mailpit|swagger` gives `127.0.0.1:5432`, `:15672`, `:8025`, `:5080` - the same loopback ports as compose, but only while the forward runs. A CI test proves enforcement: from a `frontend` pod a TCP connect to `db:5432` must **fail**, and from `booking-api` it must succeed. If kindnet ever does not enforce, the fallback is a kind config with `disableDefaultCNI: true` + Calico (config only).

Forwarded headers: by default the gateway receives connections from the node (NodePort SNAT), so `ForwardedHeaders__KnownNetworks` stays empty and the gateway overwrites `X-Forwarded-For` as in compose. With the optional Envoy Gateway unit, the Envoy pod CIDR is added to `KnownNetworks` by values - configuration only ([ADR 0016](adr/0016-edge-protection-rate-limiting-and-headers.md)).

### 10.5 Configuration and secrets

| Item | Option B mechanism | Same as compose? |
|------|--------------------|------------------|
| Non-secret env (`Pricing__BaseUrl`, `RabbitMq__Host`, `OTEL_*`, `API_UPSTREAM`, ...) | Helm values per service, rendered as `env:`; `values-full.yaml` holds the strings from `deploy/full.env` | **Identical names and values** |
| Secrets (`ConnectionStrings__*`, `RabbitMq__Password`, `Redis__Password`, `Jwt__SigningKey` for HS256 M1-M4, `ServiceAuth__*`, DB init passwords) | `data` unit: `random_password` (32+ chars) -> one Kubernetes Secret per workload, mounted with `envFrom.secretRef` | Same variable names; values generated instead of dev defaults |
| Datadog `DD_API_KEY` | `scripts/k8s.ps1 up -Datadog` runs `kubectl create secret generic otel-datadog --from-literal=DD_API_KEY=$env:DD_API_KEY` in `hotel-observability`; **never** an IaC variable, never in state | Same rule: only the collector receives it |
| ES256 signing key (M5+) | Not configured in `Development`: booking-api generates an ephemeral key at startup (4.2) | Identical |
| IaC state | Local backend `deploy/k8s/live/local/.state/*.tfstate`, **encrypted by OpenTofu** (PBKDF2 passphrase in git-ignored `deploy/k8s/.local/state.key`, generated on first run); kubeconfig in `deploy/k8s/.local/kubeconfig` | New artifact - threat model T-58 |
| Committed config | `env.hcl`, `values*.yaml`, `versions.hcl`, `.terraform.lock.hcl`, `Chart.lock` - **no secrets, no `*.tfvars` with secrets** (gitleaks covers them) | Same rule as `deploy/full.env` |

### 10.6 Observability

- **Collector:** the official OpenTelemetry Collector Helm chart in `mode: deployment` (1 replica) with the **same pinned contrib image** as compose. A ConfigMap is generated by the `observability` unit from the **same files** `deploy/observability/otelcol/base.yaml`, `file.yaml`, `datadog.yaml`; the container args are the same `--config=...` list (`base` + `file` by default). No OpenTelemetry Operator and no DaemonSet: services push OTLP, nothing is scraped from nodes and no auto-instrumentation is injected ([ADR 0012](adr/0012-observability-opentelemetry.md)).
- **Files on the host:** the kind cluster config mounts `<repo>/observability/data` (absolute path computed by OpenTofu, also for `D:\Git\...` on Windows) into the node at `/telemetry`; a static `hostPath` PersistentVolume for `/telemetry` is bound by the collector's PVC, so the pod spec contains only a PVC (Pod Security `restricted` holds). The file exporter writes `/data/{traces,metrics,logs}.jsonl` with the same rotation (20 MB x 14, 14 days). Result: `jq` recipes (7.4), `scripts/telemetry-report.ps1` and the CI telemetry checks work unchanged. On Linux the collector runs as the host UID/GID (`otelcol_user` input, same idea as `OTELCOL_USER`). Fallback if a Windows path cannot be mounted: `pwsh scripts/k8s.ps1 telemetry-pull` copies the files out with `kubectl cp`.
- **Datadog:** `-Datadog` switches the same fragment on (adds `--config=.../datadog.yaml`, `DD_API_KEY` from the `otel-datadog` Secret, `DD_SITE` from the shell, default `datadoghq.com`); egress NetworkPolicy opened for the collector only. Files keep being written.
- **Viewer (D-19):** `-Viewer` applies `values-viewer.yaml` in the `observability` unit: an `aspire-dashboard` Deployment + ClusterIP Service (18888, 18889) in `hotel-observability` (same pinned image and env as compose, `VIEWER_OTLP_KEY` in a generated Secret) and `viewer.yaml` appended to the collector's `--config` list. No NodePort: the UI is reached with `pwsh scripts/k8s.ps1 forward viewer` (`kubectl port-forward` on `127.0.0.1:18888`). NetworkPolicy: only `otel-collector` -> `aspire-dashboard:18889`; nothing else reaches it.
- **Resource attributes:** `deployment.environment.name=local-k8s` lets a reviewer tell the two paths apart in the files or in Datadog; `k8s.pod.name` / `k8s.namespace.name` are added via the Downward API into `OTEL_RESOURCE_ATTRIBUTES` (configuration only).
- **Stdout logs:** `kubectl logs` is the option-B equivalent of `docker compose logs`.

### 10.7 Resource budget

Requests are about half of the compose limits; limits equal the compose limits (2.6), so .NET GC sizing behaves the same.

| Set | Pod requests (sum) | Pod limits (sum) | Cluster overhead (kind node: API server, etcd, controllers, CoreDNS, kindnet) | Docker memory to assign |
|-----|--------------------|------------------|-------------------------------------------|-------------------------|
| Core (db, migrate, booking-api, frontend) | ~0.9 GiB | ~1.8 GiB | ~0.7-0.9 GiB | **4 GB** minimum |
| Full (all bonus services + collector) | ~2 GiB | ~4 GiB | ~0.7-0.9 GiB (+ ~0.25 GiB with the optional Envoy Gateway unit) | **8 GB** (also kind's WSL2 guidance) |

Laptop: 16 GB RAM recommended for the full path (Docker Desktop at 8 GB plus IDE and browser); the core path fits 8-12 GB laptops. Disk: ~6 GB for the node image and side-loaded images. Cold start: ~4-7 min (cluster ~1 min, image side-load ~1-2 min, data + apps ~2-3 min); warm re-apply < 1 min.

### 10.8 Developer prerequisites (pinned in `deploy/k8s/versions.hcl`, checked by `pwsh scripts/k8s.ps1 tools`)

| Tool | Version baseline (2026-12) | Notes |
|------|---------------------------|-------|
| Docker Desktop (Windows/macOS) or Docker Engine (Linux) | current | Windows: WSL2 backend, memory per 10.7 |
| PowerShell | 7.x | already a repo prerequisite |
| kind | v0.33.x, node image `kindest/node:v1.37.x` by digest | |
| kubectl | 1.37.x (within one minor of the node) | |
| OpenTofu | 1.13.x (default) - Terraform 1.17.x works via `TG_TF_PATH=terraform` (plaintext state) | D-22 |
| Terragrunt | 1.1.x | `terragrunt run --all ...` syntax |
| Helm CLI | 4.x | only for chart development (`helm lint/template`); apply uses the Terraform `helm` provider |

**Windows notes (Anton's setup):** clone to a short path without spaces (e.g. `D:\Git\priority-hospitality-assessment`); shell scripts mounted into containers (`db/init/*.sh`) must keep LF endings (`.gitattributes` rule `*.sh text eol=lf`, otherwise PostgreSQL init fails); Docker Desktop must have file sharing for the drive (default with WSL2); run `pwsh`, not Windows PowerShell 5.1.

### 10.9 CI (from F-47, after M5)

| Job | Trigger | Steps | Duration (est.) |
|-----|---------|-------|-----------------|
| `iac-lint` | PRs touching `deploy/k8s/**` | `tofu fmt -check`, `terragrunt hcl fmt --check`, `tofu validate` per unit, `helm lint`, `helm template \| kubeconform -strict`, Trivy config scan (misconfig) on charts and HCL, provider lock files present | ~2 min |
| `k8s-smoke` | PRs touching `deploy/k8s/**`, Dockerfiles or `compose.yaml`; nightly; `workflow_dispatch` (cadence decided by Anton at G2, D-23) | `ubuntu-latest`; install pinned kind / OpenTofu (`opentofu/setup-opentofu`) / Terragrunt (checksum-verified download); `pwsh scripts/k8s.ps1 up -Profile full`; same smoke as `compose-smoke` against `localhost:8080` (k6 `smoke`, Playwright subset), NetworkPolicy negative test, telemetry file checks; upload telemetry artifact (14 days); `down` | ~10-15 min |

GitHub-hosted standard runners are free for public repositories, so the cost is wall-clock time, not money. The quality-attribute fitness function "both paths smoke-tested" is recorded in the [architecture overview](README.md#fitness-functions-checked-per-milestone-reported-in-each-retro).

### 10.10 Choosing between option A and option B (for reviewers)

| If you want to... | Use |
|-------------------|-----|
| Check the mandatory scope quickly, with only Docker installed | **A - Compose** (`docker compose up`) - the default |
| Run the full bonus stack with the fewest moving parts | **A** (`docker compose --env-file deploy/full.env up`) |
| See production-style deployment: IaC, probes, Pod Security, NetworkPolicies, Secrets, Helm | **B - local Kubernetes** (`pwsh scripts/k8s.ps1 up -Profile full`) |
| Evaluate how the system would move to a managed cluster | **B**, then section 9.7 |
| Limited RAM (< 8 GB for Docker) | **A** |

Both paths expose the same URLs (`http://localhost:3000` core, `http://localhost:8080` full), the same demo users and produce the same telemetry files. Run one at a time.

### 10.11 As built (F-47, 2026-12-08)

The design above is implemented in `deploy/k8s/`, `scripts/k8s.ps1` and `.github/workflows/k8s.yml`. Where the build
differs from the design, the difference and its reason:

| Design | As built | Why |
|--------|----------|-----|
| NetworkPolicies rendered by `hotel-lib` inside the `hotel` release | A separate `hotel-network` chart installed by the `platform` unit renders default-deny, DNS egress and one egress + one ingress policy per allowed flow (`charts/hotel-network/values.yaml` lists the flows) | The migrate Jobs are pre-install hooks: they run before any regular resource of the `hotel` release exists, so their allow rules must already be in place |
| `ExternalName` Services `db`, `redis`, `rabbitmq`, `mailpit` in `hotel` | The data Services carry the compose names in `hotel-data` (`db` is the PostgreSQL Service), and every `hotel` pod has `hotel-data.svc.cluster.local` as an extra DNS search domain (`dnsConfig`) | Same strings (`Host=db`, `redis:6379`) with one object type less; Trivy rejects `ExternalName` (KSV-0108, CVE-2020-8554) and no exception is needed |
| Library chart `hotel-lib` | Each chart has a small `_helpers.tpl`; one template renders every application Deployment, Service and ServiceAccount from `services.*` values | Three charts with ~30 lines of shared helpers do not justify a chart dependency and a `Chart.lock` |
| `notification-db-init`, `pricing-db-init` one-shots | Not deployed. All three `db/init` scripts run on the new PostgreSQL volume, with every password from the generated `postgres-env` Secret | The one-shots exist in compose for volumes created before F-52/F-53 and for passwords changed in `.env`; neither happens here (generated passwords are stable in the state), and the superuser password stays in `hotel-data` |
| State under `live/local/.state/` | `deploy/k8s/.local/state/<unit>.tfstate`, next to `state.key` and `kubeconfig` | One git-ignored folder holds everything local; `down` removes state and kubeconfig, keeps the key |
| Profiles core, full, observability, `-Enable <profile>` | `core` and `full` (`HOTEL_PROFILE`, `-Profile`) | Compose's partial profiles are development aids; option B shows the two reviewer modes |
| `observability` unit, `-Datadog`, `-Viewer`, optional Envoy Gateway edge unit | **F-64:** the `observability` unit installs the small `hotel-observability` chart (collector Deployment, Service, ConfigMap from the compose fragment files, static hostPath PV + PVC; the Aspire dashboard with `-Viewer`) in namespace `hotel-observability` (`restricted`), profile **full** only; `-Datadog` and `-Viewer` on `scripts/k8s.ps1`. Envoy Gateway stays optional and unbuilt | The official collector Helm chart would add a chart dependency, `Chart.lock` and an image/values surface for one Deployment; the in-repo chart follows the F-47 pattern. There is no `observability`-only profile in option B (same reason as the profiles row) |
| `k8s.pod.name` / `k8s.namespace.name` via the Downward API in `OTEL_RESOURCE_ATTRIBUTES` | Not set; `deployment.environment.name=local-k8s` tells the paths apart | The shared workload template renders literal env only; one replica per service makes the pod name redundant (F-64) |
| `ForwardedHeaders__KnownProxies__0/1` (compose fixed IPs) | Not set | Pods have no fixed address, and NodePort traffic is SNATed to the node, so there is no browser address to forward. Each entry port is limited as one client, as compose port 5080 is. No code change |
| `ServiceAuth__AllowDemoClientSecret` / `BookingApi__AllowDemoClientSecret` = `true` (RR-19) | `false` | The client secrets are generated (`random_password`), booking-api gets only their SHA-256; the published dev-only secrets are never used |
| Images side-loaded by the `apps` unit | `terraform_data` runs `kind load docker-image` when an image ID changes (`HOTEL_IMAGE_IDS` from `k8s.ps1`); the ID is also a pod annotation, so a rebuilt `:dev` rolls the pods | - |

Review outcomes recorded here (DBA and security review of PR 106):

- **Migrations and rollback.** The migrate hook Jobs run before every upgrade (`backoffLimit: 2`, `activeDeadlineSeconds: 300`, so a failing script surfaces as "Job failed" inside the 600 s Helm timeout). `atomic` rolls back the pods, never the schema: an upgrade whose rollout fails leaves the previous pods on the newer schema, which is safe only because migrations are additive (expand/contract). Nothing runs `Down()`.
- **`db/init` runs once per volume.** A new init script (F-68/F-71 bring `04-*`) or a changed password needs `pwsh scripts/k8s.ps1 down` then `up` locally; a long-lived cluster would need a post-install superuser Job running the idempotent scripts. PostgreSQL stops with a fast shutdown (`preStop: pg_ctl -m fast`, grace 60 s), the equivalent of compose's `STOPSIGNAL SIGINT`; readiness uses TCP so it stays false while the temporary initdb server runs.
- **Secrets in state.** The passwords stay in the (encrypted) state: booking-api needs the SHA-256 of each client secret computed from the generated value, and ephemeral `random_password` values cannot feed a derived Secret value that must persist, so write-only attributes were evaluated and not adopted. Terraform as the binary fails closed (it cannot parse the generated `encryption` block); an empty or short key fails too (PBKDF2 needs 16+ characters). On Windows `k8s.ps1` restricts `state.key` to the current user (`icacls`), elsewhere `chmod 600`.
- **Images.** Third-party images are pinned by digest in `versions.hcl` (compose keeps the tags); the side-loaded application images use `imagePullPolicy: Never`, and a re-created cluster (new API endpoint) loads them again. `versions.hcl`, the tool checksums in `scripts/ci/install-k8s-tools.sh` and the lock files are bumped by hand (no Dependabot ecosystem covers them); the Helm CLI in CI comes from the runner image and is used only for `lint`/`template`.
- **NodePort ingress.** `ingress-frontend-nodeport` / `ingress-gateway-nodeport` accept any source on 8080: the node's address range differs between Docker Desktop and Linux, and pods in namespaces without default-deny (kube-system, local-path-storage) reaching the SPA is the same exposure the loopback port already gives.
- **ServiceAccounts.** Each workload has its own ServiceAccount without a token; the namespaces' `default` ServiceAccounts mount none either. iac-lint checks every rendered pod template (hook Jobs included); k8s-smoke checks the running pods and that no ServiceAccount can read Secrets, ConfigMaps or Pods.

Data-store pods meet `restricted` too (non-root UIDs of the images, read-only root file system with `emptyDir` for
the sockets and temp files, no capabilities, no token) although `hotel-data` only enforces `baseline`.

**Windows spike (Anton's machine, 2026-12-08): passed.** `up -Profile full` in 2 min 31 s from the build cache; the
idempotent re-apply (`HOTEL_SKIP_BUILD=true`) in 11.5 s with no changes in all four units. compose-smoke 15/15 on
:3000 and on :8080, gateway-smoke 7/7, k8s-smoke (11 NetworkPolicy flows, 9/9 pods hardened) and Playwright 3/3
passed; `down` removed the cluster. Clone on `D:\`, `core.autocrlf=true` (`.gitattributes` keeps `*.sh` LF),
`state.key` restricted to the user. Findings: Norton 360 HTTPS Scanning breaks OpenTofu's plugin handshake (pause it
or exclude `tofu.exe` and the clone; README), and Windows `jq.exe` writes CRLF, so the smoke scripts call `jq -b`
when it is available.

## 11. Traceability

| Requirement / feature | Where satisfied in this design |
|-----------------------|--------------------------------|
| B-01 / F-40 Docker + compose | Sections 2.1-2.7 |
| B-01, B-24 / F-47 (after M5, D-24) Local Kubernetes option with Terragrunt/OpenTofu (D-20, D-22) | Section 10, 9.7, [ADR 0020](adr/0020-local-kubernetes-with-terragrunt.md) |
| B-02 / F-50 API gateway | Sections 2.8, 5, [ADR 0010](adr/0010-api-gateway-yarp.md) |
| B-03 / F-51 Redis cache | Section 6, [ADR 0013](adr/0013-availability-caching-redis.md) |
| B-04 / F-41 Health checks | Section 2.5 |
| B-05 / F-42 Correlation IDs | Section 7.2 |
| B-07, B-23 / F-52 Notification + queue | Sections 2.2, 5.3 |
| B-13 / F-66 Real-time | Sections 2.8, 9.2 (WebSocket via YARP/ALB, Redis backplane) |
| B-18 / F-46 Rate limiting | Sections 2.8, 8.2; policies in [ADR 0016](adr/0016-edge-protection-rate-limiting-and-headers.md), gateway enforcement in [ADR 0010](adr/0010-api-gateway-yarp.md) |
| B-20 / F-63, S-09 Load testing | Section 8 |
| B-24 / F-43 CI/CD + deployment | Sections 3, 9.6 |
| B-25 / F-64 Monitoring | Section 7 (OTel -> collector -> files; Datadog dashboards and monitors as code when enabled; file-based report; opt-in Aspire `viewer` profile - D-19), [ADR 0012](adr/0012-observability-opentelemetry.md) |
| S-07 / F-32 Architecture diagram | Diagrams in sections 2.1, 7.2, 9.1, 10.1, 10.3; C4 views in [`README.md`](README.md) |

## 12. Open questions for the human (gate G2)

All questions closed: G2 approved by Anton on 2026-12-06; outcomes are in the
[decisions table](README.md#decisions-requiring-anton-at-g2).

| # | Question | Recommendation | Status |
|---|----------|----------------|--------|
| Q1 | Default observability backend (previously: Grafana LGTM or the Aspire dashboard) | - | **Decided by Anton 2026-12-06 (D-07):** full OpenTelemetry, text files as the first exporter, Datadog supported but not configured (section 7, [ADR 0012](adr/0012-observability-opentelemetry.md)). G2 (2026-12-06): D-18 **Serilog kept** (JSON console + OTel sink), D-19 **opt-in Aspire `viewer` profile** (section 7.4) |
| Q2 | Should a real cloud deployment be done (paid resources), or is the reference design enough? | Documentation only; if wanted, the cost-optimised variant (~$145/month) torn down after the review | **Decided by Anton at G2 2026-12-06 (D-06):** documentation only |
| Q3 | Pricing outage: book at the static fallback rate, or reject with 503? | Fallback rate, flagged on the booking | **Decided by Anton at G2 2026-12-06 (D-05):** $100 fallback, `PriceSource = Fallback`, metered |
| Q4 | F-53 says booking calls pricing "via the gateway". East-west calls through the north-south edge add a hop and couple internal traffic to edge policies. | Call `pricing-api` **directly** over the internal network; the gateway exposes `/api/prices/*` to the SPA only | **Ruled** by Architecture Lead; F-53 wording is a product follow-up |
| Q5 | JWT signing: shared HS256 key in every validating service, or asymmetric keys + JWKS (security ADRs)? | Asymmetric if the security architect agrees; this removes a secret from gateway and pricing-api | **Resolved** by [ADR 0014](adr/0014-identity-and-access.md): HS256 while booking-api is the only validator (M1-M4), ES256 + JWKS from M5 (section 4.2) |
| Q6 | Migration execution: one-shot `migrate` container (proposed) vs. migrate on API startup | One-shot container (same pattern as the cloud one-off task); DBA to confirm | **Ruled:** one-shot `migrate` container with a separate DDL role; `dba-tech-leader` consulted, confirmation recorded at G2. Option B runs the same image as a Helm pre-install/pre-upgrade hook Job (section 10.2) |
| Q7 | Add a local Kubernetes deployment option with Terragrunt/Terraform IaC next to Compose | - | **Decided by Anton 2026-12-06 (D-20)**; design in section 10 and [ADR 0020](adr/0020-local-kubernetes-with-terragrunt.md). G2 (2026-12-06): D-21 ECS Fargate reference + EKS variant; D-22 OpenTofu; D-23 `k8s-smoke` on deploy-path PRs + nightly + manual; D-24 F-47 **after M5** |

## Sources (cost data, retrieved 2026-12)
- [AWS Fargate pricing](https://aws.amazon.com/fargate/pricing/) and [Vantage - Fargate pricing explained](https://www.vantage.sh/blog/fargate-pricing) (us-east-1 ARM $0.03238 / vCPU-h, $0.00356 / GB-h)
- [Amazon MQ pricing](https://aws.amazon.com/amazon-mq/pricing/) and [CloudBurn - Amazon MQ pricing](https://cloudburn.io/blog/amazon-mq-pricing) (RabbitMQ mq.m7g.medium ~$0.117/h, mq.m7g.large $0.2734/h, storage $0.10/GB-month)
- [Amazon RDS for PostgreSQL pricing](https://aws.amazon.com/rds/postgresql/pricing/) and [Bytebase - db.t4g.micro](https://www.bytebase.com/dbcost/rds/instance/db.t4g.micro/) (~$12/month compute)
- ALB, NAT gateway, public IPv4, ElastiCache, Secrets Manager and CloudWatch figures are AWS published list prices; re-verify in the AWS Pricing Calculator before any spend.
- [Datadog list prices](https://www.datadoghq.com/pricing/list/) (Infrastructure Pro $15, APM $31 per host/month annual; logs $0.10/GB ingest, $1.70 per million indexed events, 15 days).
- Observability component status (collector file / datadog exporters, ADOT exporter deprecation, OTel .NET and JS maturity): sources listed in [ADR 0012](adr/0012-observability-opentelemetry.md#links).
- Option B component facts (kind, kindnet NetworkPolicy, ingress-nginx retirement, Envoy Gateway, Terragrunt, OpenTofu vs Terraform licensing, Helm 4, Bitnami catalog changes, CloudNativePG, RabbitMQ operator, OTel collector chart): sources in [ADR 0020](adr/0020-local-kubernetes-with-terragrunt.md#verified-facts-this-adr-relies-on-checked-2026-12-06). EKS control plane $0.10/h and `t4g.medium` on-demand rates are AWS list prices; re-verify before any spend.

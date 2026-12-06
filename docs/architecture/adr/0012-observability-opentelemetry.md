# ADR-0012: Observability with OpenTelemetry - file exporter first, Datadog supported but not configured

- **Status:** Proposed - awaiting gate G2 (backend choice decided by Anton, 2026-12-06, D-07)
- **Date:** 2026-12-06 (rewritten the same day after the human decision below)
- **Deciders:** Anton (human, decision driver below), arch-architecture-lead (approver), arch-cloud-architect (author), devops-tech-leader (implements), arch-security-architect (redaction, retention, third-party transfer)
- **Traces:** B-05, B-25, B-20, R-14 - F-18, F-42, F-63, F-64 - [deployment view](../deployment.md) section 7
- **Decision driver:** human decision 2026-12-06 - **"Observability: Full OpenTelemetry support. As a first exporter - text files. Optional - DataDog exporter (supported but not configured)."** This closes D-07 (Grafana LGTM vs Aspire dashboard) in the [architecture overview](../README.md#decisions-requiring-anton-at-g2); both are no longer part of the design.

## Context and problem statement

B-05 requires structured logging with correlation IDs; B-25 requires monitoring
("application insights, dashboards"). From M5 a request crosses the gateway,
several services and RabbitMQ, so one ID must connect logs, traces, metrics and
the `AuditLog` row (F-18). The mandatory stack (M0-M3: `db + migrate +
booking-api + frontend`) must not depend on any telemetry component.

The first version of this ADR proposed Serilog + OpenTelemetry with a Grafana
LGTM container (or the Aspire dashboard) as the local backend. Anton decided
instead: OpenTelemetry for all signals, **plain text files as the first
exporter**, and **Datadog as an optional exporter that is supported but not
configured**. This revision designs that.

## Decision drivers

1. **Human decision (2026-12-06):** full OpenTelemetry; files first; Datadog optional and off by default.
2. Vendor-neutral code: switching the exporter or backend is configuration only (no code change, no rebuild).
3. Logs, traces and metrics correlated by one ID across HTTP and AMQP.
4. The mandatory stack runs with no telemetry container; nothing in M0-M3 waits on observability.
5. No PII or secrets in telemetry; retention matches the threat model (application logs 14 days).
6. Light enough for a laptop; reproducible from a clean clone.

## Verified facts this ADR relies on (checked 2026-12-06)

| Fact | Consequence | Source |
|------|-------------|--------|
| OpenTelemetry .NET: **traces, metrics and logs are all Stable**; OTLP exporter 1.21.0 (Nov 2026) targets .NET 10 | One SDK for all three signals in every service | [OTel .NET](https://opentelemetry.io/docs/languages/dotnet/), [NuGet OTLP exporter](https://www.nuget.org/packages/OpenTelemetry.Exporter.OpenTelemetryProtocol) |
| `OpenTelemetry.Instrumentation.EntityFrameworkCore` and `.StackExchangeRedis` are still **beta** (e.g. EF Core 1.21.0-beta.2) | DB spans come from Npgsql's own tracing; EF Core instrumentation not added; Redis instrumentation pinned beta, removable without code impact | [NuGet EF Core instrumentation](https://www.nuget.org/packages/OpenTelemetry.Instrumentation.EntityFrameworkCore), [NuGet Redis instrumentation](https://www.nuget.org/packages/OpenTelemetry.Instrumentation.StackExchangeRedis/1.11.0-beta.2) |
| `Serilog.Sinks.OpenTelemetry` 4.3.0 exports Serilog events as OTLP logs **without using the OTel SDK** (own exporter, own resource attributes) | Keeping Serilog means a second, parallel export path | [NuGet Serilog.Sinks.OpenTelemetry](https://www.nuget.org/packages/Serilog.Sinks.OpenTelemetry) |
| Collector contrib **`file` exporter: stability alpha** (traces, metrics, logs); `format: json` (default, one OTLP JSON message per line) or `proto`; rotation via `max_megabytes` (100), `max_days`, `max_backups` (100), `localtime`; optional `zstd` compression; `flush_interval` 1 s; `group_by` per resource attribute; `append` cannot be combined with rotation | Files are OTLP JSON lines, rotated and pruned by the exporter; alpha means config keys may change - pin the image and validate config in CI | [fileexporter](https://pkg.go.dev/github.com/open-telemetry/opentelemetry-collector-contrib/exporter/fileexporter) |
| Collector contrib **`datadog` exporter: beta** (traces, metrics, logs); requires an API key (`api.key`, example `${env:DD_API_KEY}`), site via `api.site`; skips APM stats by default and recommends the **`datadog/connector`** (beta, traces-to-metrics) to compute APM stats before any sampling | Datadog pipeline = connector + exporter; it cannot sit in the base config without a key (config validation), so it lives in a separate fragment | [datadog exporter](https://github.com/open-telemetry/opentelemetry-collector-contrib/blob/main/exporter/datadogexporter/README.md), [datadog connector](https://github.com/open-telemetry/opentelemetry-collector-contrib/blob/main/connector/datadogconnector), [Datadog: collector setup](https://docs.datadoghq.com/opentelemetry/collector_exporter/) |
| Datadog maps `service.name`, `service.version`, `deployment.environment.name` to Unified Service Tagging; containers need `host.name` via `OTEL_RESOURCE_ATTRIBUTES` | Same resource attributes serve files and Datadog | [Datadog: collector setup](https://docs.datadoghq.com/opentelemetry/collector_exporter/) |
| **Datadog Agent OTLP ingest**: off by default; gRPC 4317 / HTTP 4318; logs need `DD_LOGS_ENABLED` + `DD_OTLP_CONFIG_LOGS_ENABLED`; Agent must be on the same host | Valid alternative backend path: point `OTEL_EXPORTER_OTLP_ENDPOINT` at an Agent instead of our collector - still config only | [OTLP ingest in the Agent](https://docs.datadoghq.com/opentelemetry/setup/otlp_ingest_in_the_agent/) |
| Datadog agentless OTLP intake: `http/protobuf` and `http/json` only (no gRPC); trace metrics need `compute_stats=true` or a collector | Not chosen; we keep the collector in between | [Datadog OTLP traces intake](https://docs.datadoghq.com/opentelemetry/setup/otlp_ingest/traces/) |
| ADOT collector is **deprecating third-party exporters including `datadog`** (feature gate from v0.39) | In the cloud we run the upstream contrib image, not ADOT, when Datadog is the backend | [ADOT issue #2734](https://github.com/aws-observability/aws-otel-collector/issues/2734) |
| OTel JavaScript: traces and metrics Stable, logs Development; **"Client instrumentation for the browser is experimental and mostly unspecified"**; `@opentelemetry/browser-instrumentation` (0.x) ships web vitals, navigation/resource timing and errors as **logs/events** under `./experimental/*` | Browser telemetry is not in the baseline; an optional, off-by-default M6 stretch only | [OTel JS](https://opentelemetry.io/docs/languages/js/), [browser-instrumentation README](https://cdn.jsdelivr.net/npm/@opentelemetry/browser-instrumentation@0.6.0/README.md) |

## Considered options

### Backend / exporter

| Option | Pros | Cons |
|--------|------|------|
| **OTel SDKs -> OTel Collector (contrib) -> file exporter; optional Datadog fragment (chosen)** | Matches the human decision; zero UI containers (~100 MB RAM instead of ~1.5 GB); files are reviewable, diffable and uploadable as CI artifacts; Datadog switch is a collector config fragment + secret, no code change; files can be replayed into any OTLP backend later (contrib `otlpjsonfile` receiver) | No live UI or alerting locally; file exporter is alpha; B-25 "dashboards" needs Datadog or a generated report (see Consequences) |
| Grafana LGTM (`grafana/otel-lgtm`) behind the collector (previous recommendation) | Dashboards and alerts as code, k6 next to service metrics | ~1-1.5 GB RAM; demo-grade single image; **superseded by Anton's decision** |
| .NET Aspire dashboard | Tiny, excellent trace/log UI | In-memory only, no dashboards or alerts; **superseded by Anton's decision** |
| Vendor SDK directly (`dd-trace-dotnet` auto-instrumentation, Datadog RUM) | Richest Datadog features (profiler, ASM) | Vendor lock-in in the images; Datadog mandatory to see anything; contradicts "Datadog optional"; RUM widens CSP `connect-src` to a third-party origin |

### Logging API

| Option | Pros | Cons |
|--------|------|------|
| **`ILogger` (Microsoft.Extensions.Logging) -> OpenTelemetry logging provider (OTLP) + built-in JSON console formatter for stdout (chosen)** | One SDK and one set of `OTEL_*` variables for all signals; trace/span ids attached automatically; scopes exported as attributes (`IncludeScopes`); source-generated `[LoggerMessage]` + `Microsoft.Extensions.Compliance.Redaction` give typed, classified redaction; no extra dependency | Loses Serilog enrichers and its request-logging middleware (replaced by a small correlation middleware + log scope); deviates from the technical environment's "Serilog" line (updated, confirmed at G2 - D-18) |
| Serilog (JSON console) + `Serilog.Sinks.OpenTelemetry` | Familiar; good enrichers | Two pipelines: Serilog's sink bypasses the OTel SDK (separate batching, resource attributes, endpoint config); less "full OpenTelemetry" |
| Serilog as provider forwarding into the OTel provider (`writeToProviders`) | Keeps Serilog sinks | Two logging frameworks stacked; double formatting cost; harder to reason about |

### Where files are written in the mandatory stack

| Option | Pros | Cons |
|--------|------|------|
| **Collector only in profile `observability` (part of `full`); core stack logs JSON to stdout (chosen)** | Keeps P2 "mandatory = db + migrate + booking-api + frontend"; one writer of telemetry files; one-flag opt-in (`--env-file deploy/observability.env`) gives files for the core stack too | Default `docker compose up` produces no telemetry files, only stdout logs |
| Collector in the default profile | Files always present | Breaks the 3-container mandatory promise and its < 2 GiB budget for a bonus (B-25); one more thing that can fail at review time |
| SDK writes files directly | No collector | The .NET SDK has no supported OTLP-JSON file exporter (only the console exporter, meant for debugging); file rotation, retention and redaction would be re-implemented per service |

## Decision outcome

**Chosen: OpenTelemetry SDKs in every .NET service export OTLP to one pinned
OpenTelemetry Collector (contrib distribution), whose first and default
exporter is the `file` exporter writing OTLP JSON lines per signal. A Datadog
pipeline (exporter + connector) ships as a separate collector config fragment
that is inactive until a Datadog API key is provided. No dashboard UI ships by
default.**

### 1. Instrumentation (every .NET service)

Applies to booking-api, pricing-api, notification-worker, analytics-api,
loyalty-api and the YARP gateway, through one shared extension
`AddPlatformObservability()` in `BuildingBlocks.Observability` (Infrastructure
level; Domain and Application stay free of OTel types - ADR 0003).

| Signal | Sources |
|--------|---------|
| Traces | ASP.NET Core and HttpClient instrumentation (Stable; covers the YARP proxy hop and service-to-service calls); **Npgsql** `AddNpgsql()` tracing for database spans (SQL text without parameter values; EF Core instrumentation not added - beta and duplicates DB spans); StackExchange.Redis instrumentation (pinned beta); `RabbitMQ.Client` 7 activity sources plus our `outbox.publish` / `message.handle` spans ([ADR 0006](0006-async-messaging-with-outbox.md)); SignalR hub activities; custom `ActivitySource` `Hotel.Booking` for use-case spans |
| Metrics | Built-in .NET meters (`Microsoft.AspNetCore.Hosting`, `Microsoft.AspNetCore.Server.Kestrel`, `System.Net.Http`, `System.Runtime`), `Microsoft.AspNetCore.RateLimiting` rejections, plus custom meter `Hotel.Booking`: `bookings_created_total`, `booking_conflicts_total`, `cache_requests_total{result}`, `cache_errors_total`, `pricing_fallback_total`, `outbox_pending`, `outbox_oldest_age_seconds`, `notifications_sent_total`, `notification_dead_letter_total`. **Exemplars** on with `ExemplarFilterType.TraceBased`, so latency histograms point at a trace id. RabbitMQ's own Prometheus endpoint (:15692) is scraped by the collector's `prometheus` receiver |
| Logs | `ILogger` -> OpenTelemetry logging provider (`IncludeScopes`, `IncludeFormattedMessage`, `ParseStateValues`); source-generated `[LoggerMessage]` methods; built-in JSON console formatter to **stdout always** (`AddJsonConsole`, `IncludeScopes`, `ActivityTrackingOptions = TraceId, SpanId, ParentId`) |
| Resource | `service.name` (`OTEL_SERVICE_NAME`), `service.version` (image tag / git SHA via `OTEL_RESOURCE_ATTRIBUTES`), `service.namespace=hotel`, `deployment.environment.name` (`local`, `ci`, `prod` - the current semantic-convention name; Datadog maps it to `env`), `service.instance.id`, `host.name` (needed by Datadog in containers) |
| Semantic conventions | HTTP conventions as emitted by the Stable instrumentation; DB spans as emitted by Npgsql; messaging conventions are still evolving, so our outbox/consumer spans set `messaging.system=rabbitmq`, `messaging.destination.name`, `messaging.message.id` in one helper so a rename is a one-file change |
| Export switch | The OTLP exporter for all three signals is registered **only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set** (P3). Empty = stdout JSON logs only, no traces or metrics exported (the SDK otherwise defaults to `localhost:4317` and would log export errors) |
| Sampling | `OTEL_TRACES_SAMPLER=parentbased_always_on` locally and in CI; cloud `parentbased_traceidratio` 0.1 with tail sampling in the collector (errors and > 500 ms kept) |

### 2. Correlation (unchanged intent, new mechanics)

- W3C `traceparent` is the technical link and is propagated automatically over HTTP. Over AMQP the outbox row captures `traceparent` / `tracestate` / `X-Correlation-ID` at enqueue time; the consumer host restores the `Activity` and opens a log scope ([ADR 0006](0006-async-messaging-with-outbox.md)).
- `X-Correlation-ID` is the human-facing ID: accepted if it matches `^[A-Za-z0-9-]{1,64}$`, else generated (UUIDv7) at the edge - gateway, or booking-api in core mode. It is echoed in responses and ProblemDetails, set as span attribute `correlation.id`, added to W3C Baggage for downstream services, pushed as log scope property `correlation.id` (so **every log record** carries it, in stdout and OTLP), sent as AMQP headers, and stored on `AuditLog.CorrelationId` (F-18).
- The **gateway does not trust inbound `traceparent` from the internet**: it starts a new root trace (the browser is linked by `X-Correlation-ID`). This stops clients from forcing `sampled=1` in the cloud (cost) or forging trace links. Internal hops trust W3C context.
- Correlation ids, booking ids and user ids are span/log attributes only, **never metric labels** (cardinality).

### 3. Redaction (rules from the [threat model](../../security/threat-model.md) T-24, T-43, T-44)

| Layer | Rule |
|-------|------|
| Code | Log through `[LoggerMessage]` methods; DTOs logged with `[LogProperties]` carry `Microsoft.Extensions.Compliance` data classifications - `Guests` name, e-mail, phone classified as personal data and **erased** by the redactor; dietary data never logged. No request/response body logging on auth or guest routes; `EnableSensitiveDataLogging` only in `Development`; Npgsql parameter values never recorded |
| Instrumentation | HTTP header capture off (no `Authorization`); `url.query` dropped for `/api/auth/*` and `/hubs/*` (SignalR `access_token`) by an enrich/filter hook |
| Collector (second line, all exporters) | `transform` processor deletes `http.request.header.authorization`, `url.query` on auth/hub routes and any `*.email` / `*.phone` attribute, and replaces e-mail and JWT-shaped substrings in log bodies with `***`; the `memory_limiter` and `batch` processors come first/last as usual |
| Collector, Datadog egress only | additionally drops `client.address` and `user_agent.original` before data leaves for the third party (IP addresses stay in local files only, 14 days, per the PII inventory) |
| Verification | CI full-stack smoke greps the produced `*.jsonl` files for e-mail, phone and JWT patterns and for the seeded demo names (fitness function) |

### 4. Export path and files

```mermaid
flowchart LR
  svc["gateway, booking-api, pricing-api,<br/>notification-worker, analytics-api, loyalty-api<br/>OTel SDK"] -->|"OTLP gRPC 4317"| col["otel-collector<br/>contrib, pinned"]
  mq["rabbitmq :15692"] -.->|"prometheus scrape"| col
  col -->|"file exporter, default"| files[("./observability/data<br/>traces.jsonl, metrics.jsonl, logs.jsonl")]
  col -.->|"datadog fragment, off by default"| dd["Datadog<br/>DD_SITE"]
  svc -->|"stdout JSON logs, always"| out["docker compose logs"]
```

- **Collector:** `otel/opentelemetry-collector-contrib` pinned to one release (and digest in CI) chosen at F-64; config in `deploy/observability/otelcol/`, split into fragments merged by repeated `--config` flags:
  - `base.yaml` - receivers `otlp` (gRPC 4317, HTTP 4318) and `prometheus` (RabbitMQ), processors `memory_limiter`, `resource`, `transform/redact`, `batch`, extension `health_check` (:13133). No pipelines.
  - `file.yaml` - exporters `file/traces`, `file/metrics`, `file/logs` and pipelines `traces/file`, `metrics/file`, `logs/file`. **Loaded by default.**
  - `datadog.yaml` - connector `datadog/connector`, exporter `datadog` (`api.key: ${env:DD_API_KEY}`, `api.site: ${env:DD_SITE}`), processor `transform/datadog-egress`, pipelines `traces/datadog` (-> connector + exporter), `metrics/datadog` (receivers `otlp`, `prometheus`, `datadog/connector`), `logs/datadog`. **Not loaded by default.**
  - Pipelines in different fragments have different names, so merging only adds pipelines (a shared `otlp` receiver fans out to all of them); no list-merge feature gate is needed.
- **Files:** `file` exporter with `format: json` (one OTLP/JSON export request per line, ids hex-encoded), one file per signal at `/data/{traces,metrics,logs}.jsonl`, bind-mounted from `./observability/data/` (git-ignored). Rotation: `max_megabytes: 20`, `max_days: 14`, `max_backups: 14` per signal (worst case ~0.9 GB, retention <= 14 days - the threat model's log retention), `localtime: false` (UTC), no compression locally so `jq` works directly (zstd is an option for long-running hosts). `flush_interval: 1s`.
- **Stdout** stays on in every mode: it is the core-mode signal, the fallback when the collector is down (OTLP exporter drops after its bounded queue), and the cloud baseline (CloudWatch Logs).
- **Deployment option B (local Kubernetes, [ADR 0020](0020-local-kubernetes-with-terragrunt.md), added 2026-12-06):** the same pinned contrib image and the **same fragment files** run through the official OpenTelemetry Collector Helm chart (`mode: deployment`, no Operator, no DaemonSet - services push OTLP). The fragments become a ConfigMap; the `--config` list is identical. The file exporter writes to a PVC bound to a static hostPath PV that kind mounts from `<repo>/observability/data`, so files, rotation, `jq` recipes, the report script and CI checks are unchanged. Datadog is switched by the same fragment plus a `DD_API_KEY` Secret created from the shell (never in IaC state); a NetworkPolicy opens internet egress for the collector only in that mode. Deployment view section 10.6.
- **CI:** the `compose-smoke` job runs the full profile, uploads `observability/data/*.jsonl` as an artifact with `retention-days: 14`, and runs the telemetry fitness checks (section 7). It also runs `otelcol-contrib validate` on `base+file` and on `base+file+datadog` with a dummy key, so the dormant Datadog fragment cannot rot.

### 5. Datadog - supported but not configured

| Aspect | Design |
|--------|--------|
| Default | Off. No Datadog key, agent, SDK or image in the default or `full` stack. Services never know whether Datadog is on |
| Switch on (local) | Provide the secrets in the shell or a git-ignored env file, then add the overlay: `DD_API_KEY=... DD_SITE=datadoghq.eu docker compose -f compose.yaml -f deploy/observability/compose.datadog.yaml --env-file deploy/full.env up`. The overlay only changes the collector's `command` to `--config=base.yaml --config=file.yaml --config=datadog.yaml` and passes `DD_API_KEY: ${DD_API_KEY:?DD_API_KEY is required}` and `DD_SITE: ${DD_SITE:-datadoghq.com}` to the collector. Files keep being written in parallel |
| Switch on (cloud) | Same image and fragments; `DD_API_KEY` from Secrets Manager into the collector task only; `DD_SITE` as plain config |
| Secrets | `DD_API_KEY` (collector ingestion) and, only for provisioning dashboards/monitors as code, `DD_APP_KEY` - never committed; `.env.example` lists both as empty placeholders; gitleaks covers them; only the collector container receives them |
| Traces and APM stats | `datadog/connector` computes APM stats from all spans **before** any sampling (cloud tail sampling sits after it) |
| Dashboards and monitors | Versioned JSON in `deploy/observability/datadog/` (Service RED, Dependencies, Business; monitors for 5xx > 1 %, availability p95 > 200 ms, outbox age > 60 s, DLQ > 0), applied by `scripts/datadog-apply.ps1` against the Datadog API when `DD_API_KEY` + `DD_APP_KEY` are present; idempotent by title |
| Alternatives kept (config only) | Datadog Agent with OTLP ingest in place of our collector (point `OTEL_EXPORTER_OTLP_ENDPOINT` at the Agent; loses the local files); Datadog's DDOT collector distribution |

### 6. Reading the data locally (no UI by default)

- `docker compose logs -f booking-api` - human-readable JSON log lines (all modes).
- `jq` recipes over `observability/data/*.jsonl` are documented in the [deployment view](../deployment.md#74-reading-telemetry-locally-and-dashboards) (find a correlation id across services, rebuild one trace, top slow spans, error spans, metric last values).
- `scripts/telemetry-report.ps1` (pwsh, already a repo prerequisite) turns the files into a Markdown report: RED per route and service (rate, error %, p50/p95/p99 from span durations), slowest traces, error spans, outbox age, cache hit ratio, pricing fallbacks. F-63 attaches it next to the k6 summary in `docs/quality/performance.md`.
- Optional, not shipped: the files can be replayed into any OTLP backend with the contrib `otlpjsonfile` receiver, which keeps a later viewer a configuration choice.

### 7. Frontend telemetry

- **Baseline (M2+):** no browser SDK. The SPA sends `X-Correlation-ID` on every request and shows it in error banners (frontend.md section 3). CSP unchanged.
- **Optional stretch (M6, off by default):** `@opentelemetry/browser-instrumentation` (experimental) for Core Web Vitals and uncaught errors **as OTLP logs**, lazy-loaded after `load` (outside the `/search` 150 kB initial-JS budget), posted as OTLP/HTTP JSON to same-origin `/otlp/v1/logs`. The gateway routes only that path to `otel-collector:4318` with a dedicated `browser-telemetry` rate-limit policy (e.g. 30/min per IP) and an 8 KB body limit; it is anonymous input, so the collector treats it as untrusted (attribute allow-list). Switched on by the frontend container's `BROWSER_TELEMETRY=on` (nginx renders a `<meta>` flag), so no rebuild. Because it is same-origin, **CSP `connect-src 'self'` does not change**; Datadog RUM (third-party origin + client token) is rejected for the same reason. No browser traces: the browser OTel tracing story is still experimental, and the edge does not trust browser `traceparent` (section 2).

### 8. Rules this implies

1. Applications know only `OTEL_*` variables; exporters and backends are collector configuration.
2. The collector image and config fragments are versioned together; CI validates every supported fragment combination.
3. Telemetry files are operational data with personal-data residue (pseudonymous ids, IPs): git-ignored, 14-day rotation, never attached to issues or PRs unredacted.
4. Datadog is enabled only with a decision recorded per environment (third-party processor - threat model).

## Consequences

- **Positive:** full OpenTelemetry for all signals with one SDK; zero vendor code in images; the full stack drops the ~1.5 GB LGTM container (collector ~256 MiB); telemetry is a reviewable artifact in CI; Datadog, a CloudWatch fragment or any OTLP backend is a config change; one ID ties a browser error banner, log lines, a trace across gateway -> service -> broker -> worker, and an audit row.
- **Negative:** no live dashboards or alerting without Datadog; reading traces from JSON is slower than a UI; the file exporter is **alpha** (config keys may change between collector releases - mitigated by pinning and `validate` in CI); dropping Serilog changes the technical environment and loses its enrichers (D-18).
- **B-25 coverage risk (honest):** B-25 says "Monitoring (application insights, dashboards)". With no account, a reviewer sees files and a generated report, not a dashboard. Minimal answer: (a) dashboards and monitors **as code** for Datadog in the repo, demonstrable with a Datadog trial in the demo video (F-65); (b) the file-based `telemetry-report` as the always-available "dashboard as a report"; (c) if Anton wants a local live view, an opt-in viewer profile fed from the same collector is a config-only addition - not designed now. Recorded as **D-19**.
- **Neutral:** k6 keeps `--summary-export` JSON as the primary result; its experimental OpenTelemetry output may push k6 metrics to the same collector when F-63 starts.
- **Follow-ups:** F-42 (ILogger JSON console, correlation middleware, log scopes, redaction - M4); F-64 (collector, fragments, files, report script, Datadog fragment + overlay + dashboards as code, CI checks - M6); F-63 (report next to k6 results); security architect re-confirms T-43/T-45/T-53/T-54 and RR-13/RR-15.

## Links

- [Deployment view](../deployment.md) sections 2, 3, 4.2, 7, 9
- [ADR 0006](0006-async-messaging-with-outbox.md) (AMQP trace propagation), [ADR 0010](0010-api-gateway-yarp.md) (correlation at the edge, OTLP browser route), [ADR 0011](0011-deployment-topology-and-cloud-target.md) (topology, profiles), [ADR 0014](0014-identity-and-access.md) (`access_token` redaction), [ADR 0015](0015-gdpr-erasure-with-event-sourcing.md) (PII, retention), [ADR 0016](0016-edge-protection-rate-limiting-and-headers.md) (CSP, rejection metrics)
- [Threat model](../../security/threat-model.md) T-24, T-43..T-45, T-53, T-54; RR-13, RR-15
- Sources (checked 2026-12-06): [OpenTelemetry .NET](https://opentelemetry.io/docs/languages/dotnet/), [OTLP exporter on NuGet](https://www.nuget.org/packages/OpenTelemetry.Exporter.OpenTelemetryProtocol), [Serilog.Sinks.OpenTelemetry](https://www.nuget.org/packages/Serilog.Sinks.OpenTelemetry), [collector contrib file exporter](https://pkg.go.dev/github.com/open-telemetry/opentelemetry-collector-contrib/exporter/fileexporter), [collector contrib datadog exporter](https://github.com/open-telemetry/opentelemetry-collector-contrib/blob/main/exporter/datadogexporter/README.md), [datadog connector](https://github.com/open-telemetry/opentelemetry-collector-contrib/blob/main/connector/datadogconnector), [Datadog OTel collector setup](https://docs.datadoghq.com/opentelemetry/collector_exporter/), [Datadog Agent OTLP ingest](https://docs.datadoghq.com/opentelemetry/setup/otlp_ingest_in_the_agent/), [Datadog OTLP intake](https://docs.datadoghq.com/opentelemetry/setup/otlp_ingest/traces/), [ADOT third-party exporter deprecation](https://github.com/aws-observability/aws-otel-collector/issues/2734), [OpenTelemetry JS](https://opentelemetry.io/docs/languages/js/), [`@opentelemetry/browser-instrumentation`](https://cdn.jsdelivr.net/npm/@opentelemetry/browser-instrumentation@0.6.0/README.md), [Datadog list prices](https://www.datadoghq.com/pricing/list/)

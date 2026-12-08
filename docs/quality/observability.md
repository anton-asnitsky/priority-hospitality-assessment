# Observability: reading the telemetry (F-64)

OpenTelemetry for every .NET service (gateway, booking-api, pricing-api, notification-worker), one pinned collector,
and **plain files as the first exporter** (Anton, D-07). Datadog is supported but not configured; a live local viewer
is opt-in (D-19). Design: [ADR 0012](../architecture/adr/0012-observability-opentelemetry.md),
[deployment view section 7](../architecture/deployment.md#7-observability-architecture-f-42-f-64-b-05-b-25).

## Turn it on

| Mode | Command | Files |
|------|---------|-------|
| Full stack (A) | `docker compose --env-file deploy/full.env up -d --build --wait` | `observability/data/*.jsonl` |
| Core stack + telemetry (A) | `docker compose --env-file deploy/observability.env up -d --build --wait` | same |
| Full stack (B, local Kubernetes) | `pwsh scripts/k8s.ps1 up -Profile full` | same folder: kind mounts it into the collector |
| Core stack (A or B) | `docker compose up` / `pwsh scripts/k8s.ps1 up` | none: stdout JSON logs only, nothing exported |

On Linux the collector writes the bind mount as you: `export OTELCOL_USER="$(id -u):$(id -g)"` before `up`, or put
the line in `.env` (`scripts/k8s.ps1` does this itself). Docker Desktop (Windows, macOS) needs nothing.

Services only know `OTEL_EXPORTER_OTLP_ENDPOINT` (empty = no export), `OTEL_SERVICE_NAME` and
`OTEL_RESOURCE_ATTRIBUTES` (`service.namespace=hotel`, `service.version`, `deployment.environment.name` = `local`,
`local-k8s` in option B). Exporters and backends are collector configuration only
([deploy/observability/otelcol/](../../deploy/observability/otelcol)).

## What is collected

| Signal | Sources |
|--------|---------|
| Traces | ASP.NET Core server spans (not `/health/*`), HttpClient (YARP hop, service calls), Npgsql (SQL text, never parameter values), RabbitMQ.Client 7 publish/deliver, `outbox.publish` (booking-api relay, continues the request's trace from the outbox row) and `message.handle` (consumers) |
| Metrics | `http.server.request.duration` (exemplars point at traces), Kestrel, rate limiting, `System.Net.Http`, `System.Runtime`, Npgsql, `cache_requests_total` / `cache_errors_total` / `cache_invalidations_total`, `pricing_fallback_total`; RabbitMQ scraped from `:15692` (`rabbitmq_*`, per queue `rabbitmq_detailed_queue_*`) |
| Logs | Serilog (D-18): compact JSON on stdout always, OTLP when the endpoint is set; every request log carries `correlation.id`, `trace_id` and `span_id` |

**One trace, end to end:** browser -> gateway -> booking-api -> PostgreSQL (+ pricing-api) -> outbox row ->
`outbox.publish` -> RabbitMQ -> notification-worker / pricing-api `message.handle`. The gateway never continues a
trace from the internet: an inbound `traceparent` or `baggage` is ignored and a new root trace starts (ADR 0012
section 2); the browser is linked by `X-Correlation-ID` instead.

**Redaction:** no header capture; no `url.query` / `url.full` on `/api/auth/*` and `/hubs/*`; in code, a Serilog
destructuring policy and masking enricher (`PiiRedaction`) mask e-mail, phone, name, password, secret and token
properties and any e-mail- or JWT-shaped value before both sinks (stdout and OTLP); the collector's `transform/redact`
processor drops `Authorization`/cookie headers and any `*.email` / `*.phone` / `*name` attribute and masks e-mail and
JWT-shaped values in span attributes, status messages, span events and logs for every exporter; the Datadog pipeline also drops client IPs and user agents. CI fails if a seeded
e-mail, phone number, guest name or a JWT appears in the files or in any service's stdout
([scripts/telemetry-smoke.sh](../../scripts/telemetry-smoke.sh)).

## The files

Each line of `traces.jsonl`, `metrics.jsonl` and `logs.jsonl` is one OTLP/JSON export request (`resourceSpans` /
`resourceMetrics` / `resourceLogs`; trace and span ids are hex). Rotation: 20 MB per file, at most 14 backups and
14 days per signal (`traces-<time>.jsonl`), so the folder stays under ~1 GB and nothing is older than the threat
model's 14 days. The folder is git-ignored: the files hold pseudonymous ids and (locally) client IPs (RR-20).

### Recipes (run from the repository root, need `jq`)

| Question | Command |
|----------|---------|
| Everything logged for one correlation id, across services | `jq -c --arg id "$CID" '.resourceLogs[] \| (.resource.attributes[] \| select(.key=="service.name") \| .value.stringValue) as $svc \| .scopeLogs[].logRecords[] \| select(any(.attributes[]?; .key=="correlation.id" and .value.stringValue==$id)) \| {svc: $svc, t: .timeUnixNano, sev: .severityText, msg: .body.stringValue, trace: .traceId}' observability/data/logs.jsonl` |
| One trace end to end, in time order | `jq -r --arg t "$TRACE" '.resourceSpans[] \| (.resource.attributes[] \| select(.key=="service.name") \| .value.stringValue) as $svc \| .scopeSpans[].spans[] \| select(.traceId==$t) \| [.startTimeUnixNano, $svc, .name, (((.endTimeUnixNano\|tonumber)-(.startTimeUnixNano\|tonumber))/1e6)] \| @tsv' observability/data/traces.jsonl \| sort` |
| Trace id of a request you made | the `trace_id` of its log line: `docker compose logs booking-api \| grep "$CID"` |
| Top 10 slowest spans | the projection above without `select(.traceId==$t)`, then `sort -t$'\t' -k4 -nr \| head` |
| Error spans | `jq -c '.resourceSpans[].scopeSpans[].spans[] \| select(.status.code == 2) \| {name, traceId}' observability/data/traces.jsonl` |
| Latest value of a metric | `jq -c '.resourceMetrics[].scopeMetrics[].metrics[] \| select(.name=="cache_requests_total") \| .sum.dataPoints' observability/data/metrics.jsonl \| tail -1` |
| Dead-lettered messages per queue | `jq -c '.resourceMetrics[].scopeMetrics[].metrics[] \| select(.name=="rabbitmq_detailed_queue_messages_ready") \| .gauge.dataPoints[] \| {q: (.attributes[] \| select(.key=="queue") \| .value.stringValue), n: .asDouble}' observability/data/metrics.jsonl \| tail -6` |

On Windows (Git Bash) add `-b` to `jq` so it does not write CRLF.

## The report ("dashboard as a report")

```powershell
pwsh scripts/telemetry-report.ps1                       # Markdown to stdout
pwsh scripts/telemetry-report.ps1 -Out telemetry-report.md -Since 2026-12-08T10:00:00Z -Until 2026-12-08T10:05:00Z
```

Sections: **Service RED** per service and route (requests, 4xx, 409, 429, 5xx, p50/p95/p99 from server spans),
**Dependencies** (cache hit ratio, cache errors, pricing fallbacks, RabbitMQ ready and dead-lettered messages, failed
database operations), **Business** (bookings created and cancelled, conflicts, booking events handled), the slowest
traces and the error spans. F-63 attaches it for the k6 window next to the k6 summary.

## Live viewer (opt-in, D-19)

```bash
docker compose -f compose.yaml -f deploy/observability/compose.viewer.yaml --env-file deploy/full.env --profile full --profile viewer up -d --wait
# open http://127.0.0.1:18888 - structured logs (filter on correlation.id), traces, metrics per service
pwsh scripts/k8s.ps1 up -Profile full -Viewer; pwsh scripts/k8s.ps1 forward viewer     # option B
```

The standalone Aspire dashboard is fed by the same collector (an extra exporter after the same redaction), keeps data
in memory only and runs without a login, so its UI is published on `127.0.0.1` only (option B: port-forward only) and
its OTLP port is never published and needs `VIEWER_OTLP_KEY` (RR-13). The files keep being written.

## Datadog (supported, not configured)

```bash
DD_API_KEY=... DD_SITE=datadoghq.eu docker compose -f compose.yaml -f deploy/observability/compose.datadog.yaml --env-file deploy/full.env up -d --wait
DD_API_KEY=... DD_SITE=datadoghq.eu pwsh scripts/k8s.ps1 up -Profile full -Datadog                 # option B
DD_API_KEY=... DD_APP_KEY=... DD_SITE=datadoghq.eu pwsh scripts/datadog-apply.ps1                  # dashboard + monitors
```

The overlay adds `datadog.yaml` (Datadog connector for APM stats, Datadog exporter, egress redaction) to the
collector only; services do not change and the files keep being written. Keys come from the shell, never from a
committed file or (option B) the OpenTofu state: `k8s.ps1` puts `DD_API_KEY` in the `otel-datadog` Secret and opens a
NetworkPolicy for the collector to port 443 outside private ranges. The versioned dashboard and monitors are in
[deploy/observability/datadog/](../../deploy/observability/datadog): Service RED, Dependencies and Business (the same
sections as the report); monitors for 5xx > 1 %, availability p95 > 200 ms, a non-empty dead-letter queue and a
queue backlog. `datadog-apply.ps1` is idempotent by title and only validates the files without keys (CI runs
`-Validate`). Enabling Datadog for any non-demo data needs a recorded decision (RR-15: third-party processor).
Not tested against a live Datadog account in this repository: the queries follow Datadog's OTLP metric mapping and
may need tag adjustments on first use.

## Checks in CI

| Check | Where |
|-------|-------|
| Every fragment combination (`base+file`, `+datadog`, `+viewer`, all) validates with the pinned collector, and option B pins the same version | `db` job: `scripts/otelcol-validate.sh` |
| Every service exports traces, metrics and logs; one trace runs gateway -> booking-api -> outbox -> RabbitMQ -> notification-worker; logs share trace ids and carry `correlation.id`; a forged `traceparent` is not trusted; health probes are not traced; RabbitMQ is scraped; no PII or tokens in files or stdout | `compose-smoke` and `k8s-smoke`: `scripts/telemetry-smoke.sh` |
| The files and the generated report as a 14-day artifact, uploaded only when the checks pass; the report also goes to the job summary | `telemetry-compose`, `telemetry-k8s` |
| OTLP reaches the collector only from the .NET services (NetworkPolicy) | `k8s-smoke`: `scripts/k8s-smoke.sh` |
| Gateway ignores inbound trace context with and without the SDK; export switch; query redaction | `tests/Gateway.IntegrationTests/ObservabilityTests.cs`, `GatewayTests.cs` |
| Serilog masks PII and tokens in destructured objects and scalars, keeps ids | `tests/Gateway.IntegrationTests/RedactionTests.cs` |

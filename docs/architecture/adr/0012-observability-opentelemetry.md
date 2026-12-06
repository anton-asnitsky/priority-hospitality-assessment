# ADR-0012: Observability with Serilog JSON logs and OpenTelemetry

- **Status:** Proposed - awaiting gate G2
- **Date:** 2026-12-06
- **Deciders:** arch-architecture-lead, arch-cloud-architect (author), devops-tech-leader, arch-security-architect; approval: Anton (human)
- **Traces:** B-05, B-25, B-20, R-14 - F-18, F-42, F-63, F-64 - [deployment view](../deployment.md) section 7

## Context
B-05 requires structured logging with correlation IDs, and B-25 requires monitoring with dashboards. With a gateway, several services and a broker (M5), a request crosses process and transport boundaries, so a single ID must connect logs, traces and the `AuditLog` row (F-18). The mandatory stack must not depend on any telemetry backend. Locally and in the cloud the backend differs (Grafana stack vs CloudWatch/X-Ray), but the application code must not change.

## Decision drivers
1. Vendor-neutral instrumentation: switching the backend is configuration only.
2. Logs, traces and metrics are correlated by one ID across HTTP and AMQP.
3. Works with **no** backend (core mode): logs to stdout, nothing else required.
4. Dashboards as code, reproducible on a clean clone; can show k6 results next to service metrics (F-63).
5. Light enough for a laptop; no PII in telemetry (GDPR, F-62).

## Considered options

### Instrumentation / logging
| Option | Pros | Cons |
|--------|------|------|
| **Serilog (JSON console + OTLP sink) + OpenTelemetry .NET for traces/metrics** | Serilog is in the technical environment; rich enrichers (`CorrelationId`); JSON stdout works everywhere; OTel gives automatic HTTP/EF/Npgsql/Redis/RabbitMQ.Client spans and W3C propagation | Two libraries to configure (Serilog for logs, OTel for traces/metrics) |
| OpenTelemetry only (ILogger -> OTLP) | One SDK | Loses Serilog enrichers and readable console JSON; diverges from the agreed stack |
| Vendor SDKs (App Insights, X-Ray SDK) | Turnkey in one cloud | Lock-in; a code change to move clouds |

### Local backend ("dashboard choice")
| Option | Pros | Cons |
|--------|------|------|
| **Grafana LGTM (`grafana/otel-lgtm`: Grafana + Prometheus + Tempo + Loki) behind our own OTel collector** | Full B-25 story: provisioned dashboards and alerts as code, log-trace-metric correlation, k6 Prometheus remote write; one extra container | ~1-1.5 GB RAM; single-image bundle is meant for dev/demo, not production |
| .NET Aspire dashboard | Tiny, zero config, excellent trace and structured log UI for .NET | In-memory only; no custom dashboards or alerts; weaker evidence for "dashboards" |
| Separate Prometheus + Tempo + Loki + Grafana containers | Production-like | Four containers and more config for no extra insight locally |
| Jaeger + Prometheus | Familiar | No log store; two UIs |

## Decision outcome
- **Logs:** Serilog, JSON to **stdout** always, plus the OpenTelemetry sink when `OTEL_EXPORTER_OTLP_ENDPOINT` is set. Every line carries `CorrelationId`, `TraceId`, `SpanId`, `service.name`, `deployment.environment`, and the user subject id (no names, emails or phones).
- **Traces and metrics:** OpenTelemetry .NET with ASP.NET Core, HttpClient, YARP, EF Core/Npgsql, StackExchange.Redis, `RabbitMQ.Client` 7 activity sources plus our own `outbox.publish` / `message.handle` spans ([ADR 0006](0006-async-messaging-with-outbox.md); no MassTransit) and runtime instrumentation, plus a custom `Hotel.Booking` meter (bookings, conflicts, cache, pricing fallback, outbox lag, notifications).
- **Correlation:** W3C `traceparent` is the technical link. `X-Correlation-ID` is the human-facing ID, accepted or generated at the edge (gateway, or booking-api in core mode), echoed in responses and ProblemDetails, propagated over HTTP and as AMQP headers (`X-Correlation-ID`, `correlation-id`, `traceparent`, captured in the outbox row at enqueue time), and stored on `AuditLog.CorrelationId`.
- **Pipeline:** apps -> **our OTel Collector (contrib)** -> backend. The collector owns batching, PII scrubbing, tail sampling (cloud) and exporters. The cloud uses ADOT (an OTel collector distribution) with the same pipeline shape -> CloudWatch Logs/Metrics + X-Ray.
- **Local backend:** **Grafana LGTM** in profile `observability` (part of `full`), with dashboards (Service RED, Dependencies, Business, Load test) and alert rules provisioned from `deploy/observability/`. **Aspire dashboard** is offered as the optional `aspire` profile for a lightweight developer loop. The final choice is a **decision for Anton at G2 (D-07)**; recommendation: LGTM.

## Consequences
- **Positive:** backend-agnostic code; the same pipeline locally and on AWS/Azure (Azure Monitor exporter); one ID ties together a browser error, a log line, a trace across gateway -> service -> broker -> worker, and an audit row; dashboards are reviewable as code.
- **Negative:** about 1.5 GB extra RAM in full mode. The collector is another config file to maintain. Two logging paths (stdout and OTLP) can duplicate logs in a backend; the cloud keeps the OTLP path for correlation and uses stdout only as a fallback with short retention.
- **Risks:** high-cardinality labels (booking id, user id) must stay in traces/logs, **never** in metric labels. PII scrubbing is enforced in the collector and reviewed by the security architect.

## Links
- [Deployment view](../deployment.md) sections 7 and 8
- [ADR 0010](0010-api-gateway-yarp.md) (correlation at the edge), [ADR 0011](0011-deployment-topology-and-cloud-target.md) (topology), [ADR 0014](0014-identity-and-access.md) (`access_token` redaction), [ADR 0015](0015-gdpr-erasure-with-event-sourcing.md) (PII, retention), [ADR 0016](0016-edge-protection-rate-limiting-and-headers.md) (rejection metrics)
- OpenTelemetry .NET: https://opentelemetry.io/docs/languages/dotnet/ - Grafana LGTM image: https://github.com/grafana/docker-otel-lgtm

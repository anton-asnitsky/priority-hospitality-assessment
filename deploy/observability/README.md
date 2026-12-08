# Observability configuration (F-64)

- `otelcol/` - the collector config fragments, shared by compose and option B (`deploy/k8s/charts/hotel-observability`):
  `base.yaml` (receivers, redaction, batch; no pipelines), `file.yaml` (default: OTLP JSON files),
  `datadog.yaml` (optional), `viewer.yaml` (optional Aspire dashboard). `sh scripts/otelcol-validate.sh` validates
  every combination with the pinned image.
- `compose.datadog.yaml`, `compose.viewer.yaml` - the opt-in overlays.
- `datadog/` - dashboard and monitors as code, applied by `pwsh scripts/datadog-apply.ps1`.

How to turn it on and read the data: [docs/quality/observability.md](../../docs/quality/observability.md).
Design: [ADR 0012](../../docs/architecture/adr/0012-observability-opentelemetry.md).

#!/bin/sh
# F-64 (B-25, ADR 0012 sections 2-4): telemetry fitness checks on the collector's files, after the full-mode smoke tests
# have driven traffic through the stack (bookings, e-mails, quotes).
#   docker compose --env-file deploy/full.env up -d --wait && sh scripts/compose-smoke.sh ... && sh scripts/telemetry-smoke.sh
# Checks: every service exports all three signals; one trace crosses gateway -> booking-api and one continues
# booking-api -> RabbitMQ -> notification-worker; log records share trace ids with spans and carry correlation.id;
# an inbound traceparent never reaches the files; RabbitMQ metrics are scraped; no e-mail, phone, JWT or seeded guest
# name in the files or in the services' stdout. Needs curl and jq.
set -eu
if command jq -b -n 1 > /dev/null 2>&1; then jq() { command jq -b "$@"; }; fi

data=${TELEMETRY_DIR:-observability/data}
gateway=${SMOKE_GATEWAY_URL:-http://localhost:8080}
services=${TELEMETRY_SERVICES:-"gateway booking-api pricing-api analytics-api loyalty-api notification-worker"}
# How to read the services' stdout; option B passes SMOKE_LOGS_CMD="sh scripts/ci/k8s-logs.sh".
logs_cmd=${SMOKE_LOGS_CMD:-"docker compose logs --no-log-prefix"}
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT

fail() {
  echo "::error::telemetry smoke: $*" >&2
  exit 1
}

# A request with a forged parent: its trace id must never appear in the files (the gateway starts a new root).
forged=4bf92f3577b34da6a3ce929d0e0e4736
curl -sS -o /dev/null -H "traceparent: 00-$forged-00f067aa0ba902b7-01" "$gateway/api/rooms/availability?checkIn=2030-01-10&checkOut=2030-01-12"

# The SDK exports metrics every 60 s by default; wait until every service has delivered each signal (max ~90 s).
has_all() { # has_all FILE ROOT -> 0 when every service appears as a resource
  for svc in $services; do
    jq -e --arg s "$svc" "select(.$2[]?.resource.attributes[]? | .key == \"service.name\" and .value.stringValue == \$s)" "$data/$1" > /dev/null 2>&1 || return 1
  done
}
i=0
until has_all traces.jsonl resourceSpans && has_all logs.jsonl resourceLogs && has_all metrics.jsonl resourceMetrics; do
  i=$((i + 1))
  [ "$i" -le 45 ] || fail "not every service ($services) exported traces, logs and metrics to $data within 90 s"
  sleep 2
done
echo "ok  traces, metrics and logs from: $services"

# Span projection: trace id, service, span name.
jq -r '.resourceSpans[] | (.resource.attributes[] | select(.key == "service.name") | .value.stringValue) as $s
  | .scopeSpans[].spans[] | [.traceId, $s, .name] | @tsv' "$data/traces.jsonl" > "$tmp/spans.tsv"
traces_with() { # traces_with SVC_A SVC_B -> trace ids that have spans from both services
  awk -F '\t' -v a="$1" -v b="$2" '$2 == a { A[$1] = 1 } $2 == b { B[$1] = 1 } END { for (t in A) if (t in B) print t }' "$tmp/spans.tsv"
}
[ -n "$(traces_with gateway booking-api)" ] || fail "no trace crosses gateway -> booking-api"
echo "ok  one trace crosses gateway -> booking-api ($(traces_with gateway booking-api | wc -l) traces)"
if echo "$services" | grep -q notification-worker; then
  [ -n "$(traces_with booking-api notification-worker)" ] || fail "no trace continues booking-api -> RabbitMQ -> notification-worker"
  grep -q "$(printf '\tnotification-worker\tmessage.handle')" "$tmp/spans.tsv" || fail "no message.handle span in notification-worker"
  grep -q "$(printf '\tbooking-api\toutbox.publish')" "$tmp/spans.tsv" || fail "no outbox.publish span in booking-api"
  # End to end: the browser's request through the gateway, the outbox relay and the broker to the worker.
  [ -n "$(traces_with gateway notification-worker)" ] || fail "no trace runs gateway -> booking-api -> RabbitMQ -> notification-worker"
  echo "ok  one trace runs gateway -> booking-api -> outbox.publish -> RabbitMQ -> notification-worker (message.handle)"
fi
if grep -q "$forged" "$data/traces.jsonl" "$data/logs.jsonl"; then
  fail "the forged inbound trace id $forged reached the telemetry files (ADR 0012 section 2)"
fi
echo "ok  an inbound traceparent from the internet is not trusted"
# Orchestrator probes (/health/live, /health/ready) are not traffic; /healthz of the SPA through the gateway is.
if jq -e '.resourceSpans[].scopeSpans[].spans[] | select(.kind == 2) | .attributes[]?
    | select(.key == "url.path" and (.value.stringValue | test("^/health(/|$)")))' "$data/traces.jsonl" > /dev/null 2>&1; then
  fail "health probes are traced as server spans"
fi
echo "ok  health probes are not traced"

# Logs: correlation.id on request logs, and trace ids shared with spans (the D-18 continuity check).
jq -r '.resourceLogs[].scopeLogs[].logRecords[] | select(any(.attributes[]?; .key == "correlation.id")) | .traceId // empty' \
  "$data/logs.jsonl" | sort -u > "$tmp/log-traces"
[ -s "$tmp/log-traces" ] || fail "no OTLP log record carries correlation.id"
cut -f1 "$tmp/spans.tsv" | sort -u > "$tmp/span-traces"
[ -n "$(comm -12 "$tmp/log-traces" "$tmp/span-traces")" ] || fail "log records and spans share no trace id"
echo "ok  log records carry correlation.id and share trace ids with spans"

# Metrics: HTTP server latency (with exemplars available) and the scraped broker.
metric() { jq -e --arg n "$1" 'select(any(.resourceMetrics[].scopeMetrics[].metrics[]; .name == $n))' "$data/metrics.jsonl" > /dev/null 2>&1; }
metric http.server.request.duration || fail "no http.server.request.duration metric"
if echo "$services" | grep -q notification-worker; then
  metric rabbitmq_queue_messages_ready || fail "no RabbitMQ metrics scraped from :15692"
  metric rabbitmq_detailed_queue_messages_ready || fail "no per-queue RabbitMQ metrics scraped from :15692/metrics/detailed"
fi
echo "ok  metrics: http.server.request.duration, RabbitMQ scrape"

# Redaction (ADR 0012 section 3, T-43): files and stdout are free of contact data, tokens and the seeded names.
pii='[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+\.[A-Za-z0-9.-]*example|eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.|202-555-01|Avery|Jordan'
# Only file names and counts are printed: the CI log is public, so the matched values never are.
leaks=$(grep -Ec "$pii" "$data"/*.jsonl | grep -v ':0$' || true)
[ -z "$leaks" ] || fail "personal data or a token in the telemetry files (matching lines per file: $(echo $leaks))"
for svc in $services; do
  $logs_cmd "$svc" > "$tmp/stdout" 2>&1 || true
  count=$(grep -Ec "$pii" "$tmp/stdout" || true)
  [ "$count" = 0 ] || fail "personal data or a token in $svc's stdout logs ($count lines)"
done
echo "ok  no e-mail, phone, JWT or seeded guest name in the files or the stdout logs"
echo "telemetry smoke test passed"

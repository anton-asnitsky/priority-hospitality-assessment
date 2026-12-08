#!/usr/bin/env bash
# F-63 (B-20, S-09, deployment view section 8): the load test, end to end, on the full stack (deployment option A).
#
#   bash scripts/load-test.sh          # every scenario (~25 min); the stack must be built: docker compose ... build
#   SOAK=1 bash scripts/load-test.sh     # plus the 30-minute soak
#   SCENARIOS="smoke contention" bash scripts/load-test.sh
#   KEEP_RESULTS=1 SCENARIOS="rate_limit" bash scripts/load-test.sh   # re-run one, keep the others, rebuild the report
#
# Steps: start the full stack with deploy/loadtest/compose.loadtest.yaml (raised per-client limits only) -> seed the
# dataset -> smoke -> search_load with the cache on -> booking_journey -> contention -> capacity (stepped arrival rate)
# -> search_load with the cache off
# (booking-api recreated with REDIS_HOST empty) -> rate_limit with the DEFAULT limits (overlay removed) -> soak if
# asked. For each scenario it keeps the k6 summary (JSON + Markdown), the peak CPU and memory per container, and the
# telemetry report for the scenario's time window (scripts/telemetry-report.ps1, F-64). Everything ends up in
# tests/load/results/report.md. Exit status 1 when any k6 threshold failed. Needs docker compose; pwsh is used when
# installed, else the PowerShell container image.
set -euo pipefail

cd "$(dirname "$0")/.."
results=tests/load/results
mkdir -p "$results" observability/data
[ "${KEEP_RESULTS:-0}" = 1 ] || rm -f "$results"/*.json "$results"/*.md "$results"/*.html "$results"/*.tsv

# Fallback when pwsh is not installed (CI runners have it).
PWSH_IMAGE=mcr.microsoft.com/powershell:7.5-ubuntu-24.04@sha256:042240d57ec9e47e511033b92625a8d95875ee5860af3015992c248b58a8be81

# Local stack only: the load-test overlay switches the per-client limits off (threat model RR-31).
case "${K6_BASE_URL:-http://gateway:8080}" in
  http://gateway:8080 | http://localhost:8080 | http://127.0.0.1:8080) ;;
  *) echo "K6_BASE_URL must be the local gateway; this script never targets another host" >&2 && exit 2 ;;
esac

export OTELCOL_USER="${OTELCOL_USER:-$(id -u):$(id -g)}"
export K6_USER="${K6_USER:-$(id -u):$(id -g)}"
full=(--env-file deploy/full.env)
load=(-f compose.yaml -f deploy/loadtest/compose.loadtest.yaml --env-file deploy/full.env)
scenarios=${SCENARIOS:-"seed smoke search_load_on booking_journey contention capacity search_load_off rate_limit"}
[ "${SOAK:-0}" = 1 ] && scenarios="$scenarios soak"
failed=()

log() { printf '\n== %s %s\n' "$(date -u +%H:%M:%S)" "$*"; }

telemetry_report() { # name since until
  local out="$results/telemetry-$1.md"
  sleep 12 # the collector batches and the files flush every few seconds
  if command -v pwsh > /dev/null; then
    pwsh -NoProfile -File scripts/telemetry-report.ps1 -Since "$2" -Until "$3" -Out "$out" -Top 5 || true
  else
    # Pinned image, no network, the checkout read-only; only the results folder is writable.
    docker run --rm -u "$(id -u):$(id -g)" --network none --cap-drop ALL --security-opt no-new-privileges \
      -v "$PWD:/repo:ro" -v "$PWD/$results:/repo/$results" -w /repo "$PWSH_IMAGE" \
      pwsh -NoProfile -File scripts/telemetry-report.ps1 -Since "$2" -Until "$3" -Out "$out" -Top 5 || true
  fi
}

sample_resources() { # name; samples `docker stats` every 5 s into <results>/resources-<name>.tsv until killed
  while :; do
    docker stats --no-stream --format '{{.Name}}\t{{.CPUPerc}}\t{{.MemUsage}}' >> "$results/resources-$1.tsv" 2> /dev/null || true
    sleep 5
  done
}

run_k6() { # name script [k6 args...]
  local name=$1 script=$2
  shift 2
  local since until sampler status=0
  since=$(date -u +%Y-%m-%dT%H:%M:%SZ)
  sample_resources "$name" &
  sampler=$!
  log "k6 $name ($script)"
  docker compose "${full[@]}" --profile loadtest run --rm \
    -e K6_WEB_DASHBOARD=true -e K6_WEB_DASHBOARD_EXPORT="/results/$name.html" -e K6_WEB_DASHBOARD_PORT=-1 \
    k6 run --quiet "$@" "$script" || status=$?
  kill "$sampler" 2> /dev/null || true
  wait "$sampler" 2> /dev/null || true
  until=$(date -u +%Y-%m-%dT%H:%M:%SZ)
  # A repeated scenario (KEEP_RESULTS=1) replaces its earlier window.
  { grep -v "^$name	" "$results/windows.tsv" 2> /dev/null || true; } > "$results/windows.tmp"
  printf '%s\t%s\t%s\t%s\n' "$name" "$since" "$until" "$status" >> "$results/windows.tmp"
  mv "$results/windows.tmp" "$results/windows.tsv"
  [ "$status" = 0 ] || failed+=("$name")
  telemetry_report "$name" "$since" "$until"
}

stack_up() { # compose args... [-- services...]
  local args=()
  while [ $# -gt 0 ] && [ "$1" != -- ]; do
    args+=("$1")
    shift
  done
  [ $# -gt 0 ] && shift
  docker compose "${args[@]}" up -d --wait --wait-timeout 240 "$@"
}

log "environment"
{
  echo "| Item | Value |"
  echo "|------|-------|"
  echo "| Date (UTC) | $(date -u +%Y-%m-%dT%H:%M:%SZ) |"
  echo "| Commit | \`$(git rev-parse --short HEAD 2> /dev/null || echo unknown)\` |"
  echo "| CPU | $( (grep -m1 'model name' /proc/cpuinfo 2> /dev/null | cut -d: -f2 | xargs) || sysctl -n machdep.cpu.brand_string 2> /dev/null || echo unknown), $(nproc 2> /dev/null || sysctl -n hw.ncpu) logical cores |"
  echo "| Memory | $(awk '/MemTotal/ {printf "%.1f GB", $2 / 1048576}' /proc/meminfo 2> /dev/null || echo unknown) |"
  echo "| OS | $(uname -sr) |"
  echo "| Docker | $(docker version --format '{{.Server.Version}}') |"
  echo "| k6 | $(docker compose "${full[@]}" --profile loadtest run --rm k6 version 2> /dev/null | head -1) |"
  echo "| Container limits | booking-api 1 CPU / 512 MB, gateway 0.5 CPU / 256 MB, others as in compose.yaml |"
} > "$results/environment.md"
cat "$results/environment.md"

log "full stack with the load-test overlay (raised per-client limits)"
stack_up "${load[@]}"

for s in $scenarios; do
  case $s in
    seed) run_k6 seed seed.js ;;
    smoke) run_k6 smoke smoke.js ;;
    search_load_on) run_k6 search_load-cache-on search_load.js -e CACHE=on ;;
    booking_journey) run_k6 booking_journey booking_journey.js ;;
    contention) run_k6 contention contention.js ;;
    capacity) run_k6 capacity capacity.js ;;
    search_load_off)
      log "booking-api without Redis (REDIS_HOST empty)"
      REDIS_HOST='' stack_up "${load[@]}" -- booking-api
      run_k6 search_load-cache-off search_load.js -e CACHE=off
      log "booking-api with Redis again"
      stack_up "${load[@]}" -- booking-api
      ;;
    rate_limit)
      log "default limits: gateway, booking-api and pricing-api without the overlay"
      stack_up "${full[@]}" -- gateway booking-api pricing-api
      run_k6 rate_limit rate_limit.js
      ;;
    soak)
      log "load-test overlay again for the soak"
      stack_up "${load[@]}" -- gateway booking-api pricing-api
      run_k6 soak soak.js
      ;;
    report) ;; # only rebuild report.md from the kept results (KEEP_RESULTS=1 SCENARIOS=report)
    *) echo "unknown scenario $s" >&2 && exit 2 ;;
  esac
done

log "report"
{
  echo "# Load test report"
  echo
  cat "$results/environment.md"
  echo
  echo "## k6 results"
  echo
  while IFS=$'\t' read -r name since until status; do
    [ -f "$results/$name.md" ] && cat "$results/$name.md"
    echo "Window ${since} - ${until}, k6 exit status ${status}."
    echo
    if [ -s "$results/resources-$name.tsv" ]; then
      echo "Peak CPU and memory per container during the window (docker stats every 5 s):"
      echo
      echo "| Container | Peak CPU % | Peak memory |"
      echo "|-----------|------------|-------------|"
      awk -F'\t' '{
          gsub(/%/, "", $2); split($3, m, " / "); mem = m[1]; v = mem + 0
          if (mem ~ /GiB/) v *= 1024; else if (mem ~ /KiB/) v /= 1024
          if (!($1 in cpu) || $2 + 0 > cpu[$1]) cpu[$1] = $2 + 0
          if (!($1 in mx) || v > mx[$1]) mx[$1] = v
        } END { for (c in cpu) printf "| %s | %.0f | %.0f MiB |\n", c, cpu[c], mx[c] }' "$results/resources-$name.tsv" |
        sed 's/grand-hotel-//; s/-1 |/ |/' | sort
      echo
    fi
  done < "$results/windows.tsv"
  echo "## Server-side telemetry per scenario (scripts/telemetry-report.ps1)"
  while IFS=$'\t' read -r name _ _ _; do
    if [ -f "$results/telemetry-$name.md" ]; then
      echo
      echo "<details><summary>$name</summary>"
      echo
      sed 's/^# /#### /; s/^## /#### /' "$results/telemetry-$name.md"
      echo
      echo "</details>"
    fi
  done < "$results/windows.tsv"
} > "$results/report.md"
echo "report: $results/report.md (HTML dashboards: $results/*.html)"

# Nothing that looks like a token may reach the results (they are uploaded as a CI artifact; security review S1).
# header.payload. of a JWT (the k6 HTML dashboards embed base64 data, so a bare 'eyJ' is not enough).
jwt='eyJ[A-Za-z0-9_-]{8,}\.eyJ[A-Za-z0-9_-]{8,}\.'
if grep -rlE "$jwt" "$results" > /dev/null 2>&1; then
  echo "::error::a JWT was found in $results: $(grep -rlE "$jwt" "$results" | tr '\n' ' ')" >&2
  exit 1
fi

if [ ${#failed[@]} -gt 0 ]; then
  echo "::error::k6 thresholds failed in: ${failed[*]}" >&2
  exit 1
fi

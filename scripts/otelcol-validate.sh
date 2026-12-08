#!/bin/sh
# F-64 (ADR 0012 rule 2): the collector image and its config fragments are versioned together. Validates every
# supported combination with the pinned image (the one compose.yaml uses), so the dormant Datadog and viewer
# fragments cannot rot: base+file (default), +datadog (dummy key), +viewer, and all four.
#   sh scripts/otelcol-validate.sh
set -eu
root=$(cd "$(dirname "$0")/.." && pwd)
version=$(sed -n 's/.*opentelemetry-collector-contrib:${OTELCOL_VERSION:-\([0-9.]*\)}.*/\1/p' "$root/compose.yaml")
[ -n "$version" ] || { echo "::error::no pinned collector version in compose.yaml" >&2; exit 1; }
grep -q "opentelemetry-collector-contrib:$version@sha256:" "$root/deploy/k8s/versions.hcl" \
  || { echo "::error::deploy/k8s/versions.hcl does not pin collector $version (compose.yaml)" >&2; exit 1; }
image=otel/opentelemetry-collector-contrib:$version
for combo in "base file" "base file datadog" "base file viewer" "base file datadog viewer"; do
  args=""
  for fragment in $combo; do args="$args --config=/etc/otelcol/$fragment.yaml"; done
  # shellcheck disable=SC2086 # one argument per fragment
  if ! out=$(docker run --rm -e DD_API_KEY=ci-dummy-not-a-key -e DD_SITE=datadoghq.com -e VIEWER_OTLP_KEY=ci-dummy \
      -v "$root/deploy/observability/otelcol:/etc/otelcol:ro" "$image" validate $args 2>&1); then
    echo "$out" >&2
    echo "::error::collector $version rejects: $combo" >&2
    exit 1
  fi
  echo "ok  otelcol-contrib $version validates: $combo"
done

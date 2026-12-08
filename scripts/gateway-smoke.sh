#!/bin/sh
# F-50: the gateway in full mode (ADR 0010). Run after compose-smoke.sh has passed through the gateway:
#   docker compose --env-file deploy/full.env up -d --build --wait
#   SMOKE_BASE_URL=http://localhost:8080 sh scripts/compose-smoke.sh && sh scripts/gateway-smoke.sh
# Covers: liveness, the routing allow-list (internal paths are 404), the token pre-check, encoded paths, edge headers,
# and one correlation id from the gateway to booking-api's logs. Needs curl and jq.
set -eu
# Windows (Git Bash): jq.exe writes CRLF unless -b, and a trailing \r breaks `read` and string comparisons.
if command jq -b -n 1 > /dev/null 2>&1; then jq() { command jq -b "$@"; }; fi

gw=${GATEWAY_URL:-http://localhost:8080}
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
# F-47: how to read a service's logs; option B passes SMOKE_LOGS_CMD="sh scripts/ci/k8s-logs.sh".
logs_cmd=${SMOKE_LOGS_CMD:-docker compose logs --no-color}

fail() {
  echo "::error::gateway smoke: $*" >&2
  exit 1
}

# get URL [curl args...] -> status; headers in $tmp/h, body in $tmp/b
get() {
  url=$1
  shift
  curl -sS -D "$tmp/h" -o "$tmp/b" -w '%{http_code}' "$@" "$url"
}

[ "$(get "$gw/health/live")" = 200 ] || fail "gateway liveness"
echo "ok  /health/live"

for path in /.well-known/jwks.json /internal/guests/1/contact /health/ready /metrics /swagger/index.html; do
  status=$(get "$gw$path")
  [ "$status" = 404 ] || fail "$path answered $status, expected 404 (never routed)"
  jq -e '.code == "not_found"' "$tmp/b" > /dev/null || fail "$path: not a not_found problem"
done
echo "ok  internal paths are not routed"

status=$(get "$gw/api/audit-log")
[ "$status" = 401 ] || fail "protected route without a token answered $status"
grep -qi '^www-authenticate: Bearer' "$tmp/h" || fail "401 without WWW-Authenticate"
status=$(get "$gw/api/audit-log" -H 'Authorization: Bearer not-a-jwt')
[ "$status" = 401 ] || fail "garbage token answered $status"
grep -qi 'invalid_token' "$tmp/h" || fail "garbage token: no invalid_token"
echo "ok  token pre-check (401 without or with a bad token)"

# Encoded separators (security review H1): the gateway refuses them, and the SPA's nginx normalises them, so
# /api%2F... can no longer bounce between the two. A loop would show as a timeout or 5xx/429 here.
spa=${SPA_URL:-http://localhost:3000}
status=$(get "$gw/api%2Faudit-log" --path-as-is)
[ "$status" = 400 ] || fail "gateway: /api%2Faudit-log answered $status, expected 400"
status=$(get "$spa/api%2Faudit-log" --path-as-is --max-time 10)
[ "$status" = 401 ] || fail "SPA proxy: /api%2Faudit-log answered $status, expected 401 (normalised, no loop)"
echo "ok  encoded separators: refused at the gateway, normalised by nginx, no proxy loop"

cid="gw-smoke-$(date +%s)"
status=$(get "$gw/api/rooms/availability?checkin=2030-01-01&checkout=2030-01-02" -H "X-Correlation-ID: $cid" -H 'X-User-Id: admin' -H 'X-Role: Admin')
grep -qi "^x-correlation-id: $cid" "$tmp/h" || fail "correlation id not echoed"
grep -qi "^content-security-policy: default-src 'none'" "$tmp/h" || fail "API answer without the strict CSP"
grep -qi '^cache-control: no-store' "$tmp/h" || fail "API answer without no-store"
! grep -qi '^server:' "$tmp/h" || fail "Server header leaked"
echo "ok  edge headers on API answers"

sleep 1
$logs_cmd booking-api | grep -q "\"correlation.id\":\"$cid\"" \
  || fail "booking-api did not log the gateway's correlation id"
$logs_cmd gateway | grep -q "\"correlation.id\":\"$cid\"" \
  || fail "the gateway did not log the correlation id"
echo "ok  one correlation id from the gateway to booking-api"

if $logs_cmd gateway | grep -Eq 'eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}|[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}'; then
  fail "token or e-mail address in the gateway logs"
fi
echo "ok  no tokens or e-mail addresses in gateway logs"
echo "gateway smoke test passed"

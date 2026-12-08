#!/bin/sh
# F-40: end-to-end smoke test of the running compose stack, through the frontend's port as a browser would.
#   docker compose up -d --build --wait && sh scripts/compose-smoke.sh
# Covers: static tier and headers, the hotel time zone in index.html, availability, demo login,
# create / read / cancel a booking, and booking-api readiness. Needs curl and jq.
set -eu
# Windows (Git Bash): jq.exe writes CRLF unless -b, and a trailing \r breaks `read` and string comparisons.
if command jq -b -n 1 > /dev/null 2>&1; then jq() { command jq -b "$@"; }; fi

base=${SMOKE_BASE_URL:-http://localhost:3000}
api=${SMOKE_API_URL:-http://localhost:5080}
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
# F-47: how to read a service's logs; option B passes SMOKE_LOGS_CMD="sh scripts/ci/k8s-logs.sh".
logs_cmd=${SMOKE_LOGS_CMD:-}
if [ -z "$logs_cmd" ] && command -v docker > /dev/null 2>&1; then logs_cmd="docker compose logs --no-log-prefix"; fi

fail() {
  echo "::error::compose smoke: $*" >&2
  exit 1
}

# request METHOD URL [JSON body] -> body in $tmp/body, prints the status code.
request() {
  if [ -n "${3:-}" ]; then
    curl -sS -o "$tmp/body" -w '%{http_code}' -X "$1" -H 'Content-Type: application/json' ${token:+-H "Authorization: Bearer $token"} --data "$3" "$2"
  else
    curl -sS -o "$tmp/body" -w '%{http_code}' -X "$1" ${token:+-H "Authorization: Bearer $token"} "$2"
  fi
}

expect() { # expect STATUS METHOD URL [body]
  status=$(request "$2" "$3" "${4:-}")
  [ "$status" = "$1" ] || fail "$2 $3 answered $status, expected $1: $(head -c 300 "$tmp/body")"
  echo "ok  $2 $3 -> $status"
}

token=
expect 200 GET "$base/healthz"
expect 200 GET "$base/search"
grep -q '<meta name="hotel-time-zone" content="' "$tmp/body" || fail "index.html has no hotel-time-zone meta"
grep -q '<div id="root">' "$tmp/body" || fail "SPA route did not fall back to index.html"
headers=$(curl -sS -D - -o /dev/null "$base/search")
echo "$headers" | grep -qi '^content-security-policy:' || fail "no Content-Security-Policy header"
echo "$headers" | grep -qi '^x-content-type-options: nosniff' || fail "no X-Content-Type-Options header"
# D-14: no 'unsafe-inline'; index.html carries a fresh style nonce that matches its meta tag.
csp=$(echo "$headers" | grep -i '^content-security-policy:')
case "$csp" in *unsafe-inline*) fail "CSP allows 'unsafe-inline'" ;; esac
echo "$csp" | grep -Eq "style-src 'self' 'nonce-[0-9a-f]{32}'" || fail "CSP has no style nonce: $csp"
page=$(curl -sS -D "$tmp/page-headers" "$base/search")
nonce=$(grep -i '^content-security-policy:' "$tmp/page-headers" | sed -E "s/.*'nonce-([0-9a-f]+)'.*/\1/")
echo "$page" | grep -q "<meta name=\"csp-nonce\" content=\"$nonce\"" || fail "csp-nonce meta does not match the CSP header"
grep -qi '^cache-control: no-store' "$tmp/page-headers" || fail "index.html is cacheable"
second=$(curl -sS -D - -o /dev/null "$base/search" | grep -i '^content-security-policy:' | sed -E "s/.*'nonce-([0-9a-f]+)'.*/\\1/")
[ "$second" != "$nonce" ] || fail "the style nonce is not fresh per response"
asset=$(echo "$page" | grep -o '/assets/[^"]*\.js' | head -n 1)
curl -sS -D - -o /dev/null "$base$asset" | grep -i '^content-security-policy:' | grep -q "nonce-" && fail "static assets carry a nonce"
echo "ok  CSP style nonce, no 'unsafe-inline'"

expect 200 GET "$api/health/ready"

# F-42: X-Correlation-ID is echoed and appears on booking-api's JSON log line for the request.
cid="smoke-$(date +%s)-$$"
curl -sS -D "$tmp/headers" -o /dev/null -H "X-Correlation-ID: $cid" "$base/api/rooms/availability?checkin=2030-01-01&checkout=2030-01-02"
grep -qi "^x-correlation-id: $cid" "$tmp/headers" || fail "X-Correlation-ID was not echoed"
echo "ok  X-Correlation-ID echoed"
if [ -n "$logs_cmd" ]; then
  sleep 1
  line=$($logs_cmd booking-api | grep "\"correlation.id\":\"$cid\"" | tail -n 1)
  [ -n "$line" ] || fail "no booking-api log line carries correlation.id $cid"
  echo "$line" | jq -e '."@t" and ."@mt" and .RequestPath == "/api/rooms/availability" and ."service.name" == "booking-api"' > /dev/null \
    || fail "booking-api log line is not the expected JSON: $line"
  case "$line" in *checkin=*) fail "the request log line contains the query string" ;; esac
  echo "ok  JSON log line with correlation.id"
fi

checkin=$(date -u -d '+30 days' +%F 2>/dev/null || date -u -v+30d +%F)
checkout=$(date -u -d '+32 days' +%F 2>/dev/null || date -u -v+32d +%F)
expect 200 GET "$base/api/rooms/availability?checkin=$checkin&checkout=$checkout"
room=$(jq -r '.rooms[0].roomId // empty' "$tmp/body")
[ -n "$room" ] || fail "availability returned no room: $(head -c 300 "$tmp/body")"

expect 401 POST "$base/api/bookings" "{\"roomId\":$room,\"checkIn\":\"$checkin\",\"checkOut\":\"$checkout\"}"

expect 200 POST "$base/api/auth/token" '{"username":"guest1","password":"guest1-demo"}'
token=$(jq -r '.accessToken' "$tmp/body")

expect 201 POST "$base/api/bookings" "{\"roomId\":$room,\"checkIn\":\"$checkin\",\"checkOut\":\"$checkout\"}"
booking=$(jq -r '.id' "$tmp/body")
expect 409 POST "$base/api/bookings" "{\"roomId\":$room,\"checkIn\":\"$checkin\",\"checkOut\":\"$checkout\"}"
expect 200 GET "$base/api/bookings/$booking"
expect 204 DELETE "$base/api/bookings/$booking"
expect 200 GET "$base/api/bookings/$booking"
[ "$(jq -r '.status' "$tmp/body")" = "Cancelled" ] || fail "booking $booking is not Cancelled"

# F-42 / T-43: after login and booking, no token or e-mail address may appear in booking-api's logs.
if [ -n "$logs_cmd" ]; then
  logs=$($logs_cmd booking-api)
  if echo "$logs" | grep -Eq 'eyJ[A-Za-z0-9_-]+\.'; then fail "booking-api logs contain a JWT"; fi
  if echo "$logs" | grep -Eq '[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+\.[A-Za-z]{2,}'; then fail "booking-api logs contain an e-mail address"; fi
  echo "ok  no tokens or e-mail addresses in booking-api logs"
fi

echo "compose smoke test passed"

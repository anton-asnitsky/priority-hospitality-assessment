#!/bin/sh
# F-40: end-to-end smoke test of the running compose stack, through the frontend's port as a browser would.
#   docker compose up -d --build --wait && sh scripts/compose-smoke.sh
# Covers: static tier and headers, the hotel time zone in index.html, availability, demo login,
# create / read / cancel a booking, and booking-api readiness. Needs curl and jq.
set -eu

base=${SMOKE_BASE_URL:-http://localhost:3000}
api=${SMOKE_API_URL:-http://localhost:5080}
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT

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

expect 200 GET "$api/health/ready"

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

echo "compose smoke test passed"

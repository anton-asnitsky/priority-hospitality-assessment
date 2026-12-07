#!/bin/sh
# F-51: the availability cache on the running full-mode stack (ADR 0013). Run after compose-smoke.sh:
#   docker compose --env-file deploy/full.env up -d --wait && sh scripts/cache-smoke.sh
# Covers: a search is stored in Redis under an avail:v1 key; a booking removes the room from the next search at
# once; with Redis stopped the search still answers 200 and readiness is Degraded (200), then Healthy again.
# Needs curl and jq.
set -eu

base=${SMOKE_BASE_URL:-http://localhost:8080}
api=${API_BASE_URL:-http://localhost:5080}
checkin=$(date -u -d '+45 days' +%F 2>/dev/null || date -u -v+45d +%F)
checkout=$(date -u -d '+46 days' +%F 2>/dev/null || date -u -v+46d +%F)
search="$base/api/rooms/availability?checkin=$checkin&checkout=$checkout"
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT

fail() {
  echo "::error::cache smoke: $*" >&2
  exit 1
}

redis_cli() {
  docker compose exec -T redis redis-cli --user booking --no-auth-warning "$@"
}

[ "$(curl -sS -o "$tmp/first" -w '%{http_code}' "$search")" = 200 ] || fail "search failed"
redis_cli --scan --pattern 'avail:v1:h1:*' > "$tmp/keys"
grep -q "^avail:v1:h1:$(echo "$checkin" | tr -d -):$(echo "$checkout" | tr -d -):" "$tmp/keys" || fail "no cache entry for the search in Redis"
! grep -qv '^avail:v1:' "$tmp/keys" || fail "unexpected keys in Redis"
echo "ok  search cached in Redis under avail:v1"

room=$(jq -r '.rooms[0].roomId' "$tmp/first")
token=$(curl -sS -H 'Content-Type: application/json' --data '{"username":"guest1","password":"guest1-demo"}' "$base/api/auth/token" | jq -r '.accessToken')
status=$(curl -sS -o "$tmp/booking" -w '%{http_code}' -H 'Content-Type: application/json' -H "Authorization: Bearer $token" \
  --data "{\"roomId\":$room,\"checkIn\":\"$checkin\",\"checkOut\":\"$checkout\"}" "$base/api/bookings")
[ "$status" = 201 ] || fail "booking answered $status"
curl -sS "$search" | jq -e --argjson room "$room" 'all(.rooms[]; .roomId != $room)' > /dev/null \
  || fail "room $room still offered right after it was booked"
booking=$(jq -r '.id' "$tmp/booking")
curl -sS -o /dev/null -X DELETE -H "Authorization: Bearer $token" "$base/api/bookings/$booking"
curl -sS "$search" | jq -e --argjson room "$room" 'any(.rooms[]; .roomId == $room)' > /dev/null \
  || fail "room $room not offered again after the cancellation"
echo "ok  booking and cancellation show in the next search at once"

docker compose stop redis > /dev/null 2>&1
[ "$(curl -sS -o /dev/null -w '%{http_code}' "$search")" = 200 ] || fail "search failed with Redis stopped"
[ "$(curl -sS "$api/health/ready")" = Degraded ] || fail "readiness not Degraded with Redis stopped"
docker compose --env-file deploy/full.env up -d --wait --wait-timeout 60 redis > /dev/null 2>&1
for i in $(seq 1 40); do [ "$(curl -sS "$api/health/ready")" = Healthy ] && break; sleep 1; done
[ "$(curl -sS "$api/health/ready")" = Healthy ] || fail "readiness did not recover after Redis came back"
echo "ok  Redis outage: search 200 from the database, readiness Degraded, then Healthy"
echo "cache smoke test passed"

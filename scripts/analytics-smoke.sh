#!/bin/sh
# F-68: analytics-api on the running full-mode stack (deploy/full.env). Run after pricing-smoke.sh:
#   docker compose --env-file deploy/full.env up -d --wait && sh scripts/analytics-smoke.sh
# Covers: /api/analytics/** through the gateway needs a token (401), Guests are refused (403), Staff read hotel 1 but
# not hotel 2, every answer is Cache-Control: no-store; analytics-api loaded the room inventory (12 sellable rooms) and
# consumes booking events (readiness Healthy); a booking made through booking-api (outbox -> RabbitMQ -> analytics-api)
# shows up as a sold night, a created booking today and revenue of its room type, and its cancellation removes the
# night and the revenue and counts as a cancellation today. Needs curl and jq.
set -eu

gateway=${GATEWAY_BASE_URL:-http://localhost:8080}
# booking-api directly for sign-in and bookings (sign-in is limited per address at the gateway; see messaging-smoke.sh).
api=${API_BASE_URL:-http://localhost:5080}
zone=${HOTEL_TIME_ZONE:-Asia/Jerusalem}
checkin=$(date -u -d '+71 days' +%F 2>/dev/null || date -u -v+71d +%F)
checkout=$(date -u -d '+73 days' +%F 2>/dev/null || date -u -v+73d +%F)
last_night=$(date -u -d '+72 days' +%F 2>/dev/null || date -u -v+72d +%F)
today=$(TZ="$zone" date +%F)
tmp=$(mktemp -d)
booking=""
guest=""

cleanup() {
  [ -z "$booking" ] || curl -sS -o /dev/null -X DELETE -H "Authorization: Bearer $guest" "$api/api/bookings/$booking" || true
  rm -rf "$tmp"
}
trap cleanup EXIT

fail() {
  echo "::error::analytics smoke: $*" >&2
  exit 1
}

sign_in() {
  curl -sS -H 'Content-Type: application/json' --data "{\"username\":\"$1\",\"password\":\"$1-demo\"}" "$api/api/auth/token" | jq -r '.accessToken'
}

# get <token|-> <path> -> status; body in $tmp/body, headers in $tmp/headers
get() {
  if [ "$1" = "-" ]; then
    curl -sS -D "$tmp/headers" -o "$tmp/body" -w '%{http_code}' "$gateway$2"
  else
    curl -sS -D "$tmp/headers" -o "$tmp/body" -w '%{http_code}' -H "Authorization: Bearer $1" "$gateway$2"
  fi
}

staff=$(sign_in staff)
guest=$(sign_in guest1)
occupancy="/api/analytics/occupancy?from=$checkin&to=$last_night"

[ "$(get - "$occupancy")" = 401 ] || fail "no token answered $(cat "$tmp/body")"
[ "$(get "$guest" "$occupancy")" = 403 ] || fail "a Guest token answered $(cat "$tmp/body")"
[ "$(get "$staff" "/api/analytics/occupancy?hotelId=2&from=$checkin&to=$last_night")" = 403 ] || fail "Staff read hotel 2: $(cat "$tmp/body")"
echo "ok  /api/analytics: no token 401, Guest 403, Staff of hotel 1 refused hotel 2"

docker compose exec -T analytics-api wget -qO- http://127.0.0.1:8080/health/ready | grep -q Healthy \
  || fail "analytics-api is not ready (database, inventory or consumer)"
[ "$(get "$staff" "$occupancy")" = 200 ] || fail "Staff occupancy answered $(cat "$tmp/body")"
grep -qi '^cache-control: no-store' "$tmp/headers" || fail "occupancy is not Cache-Control: no-store"
jq -e '[.days[].roomsAvailable] == [12, 12]' "$tmp/body" > /dev/null || fail "inventory is not 12 rooms: $(cat "$tmp/body")"
sold_before=$(jq '[.days[].roomsSold] | add' "$tmp/body")
get "$staff" "/api/analytics/bookings/trend?from=$today&to=$today" > /dev/null
created_before=$(jq '.totalCreated' "$tmp/body")
cancelled_before=$(jq '.totalCancelled' "$tmp/body")
revenue() {
  get "$staff" "/api/analytics/revenue?from=$checkin&to=$last_night" > /dev/null
  jq '[.lines[] | select(.roomType == "Deluxe") | .revenue] | add' "$tmp/body"
}
revenue_before=$(revenue)
echo "ok  Staff read occupancy (12 sellable rooms, no-store), trend and revenue through the gateway"

room=$(curl -sS "$api/api/rooms/availability?checkin=$checkin&checkout=$checkout&roomType=Deluxe" | jq -r '[.rooms[] | select(.roomType == "Deluxe") | .roomId][0]')
[ "$room" != null ] || fail "no free Deluxe room from $checkin"
status=$(curl -sS -o "$tmp/booking" -w '%{http_code}' -H 'Content-Type: application/json' -H "Authorization: Bearer $guest" \
  --data "{\"roomId\":$room,\"checkIn\":\"$checkin\",\"checkOut\":\"$checkout\"}" "$api/api/bookings")
[ "$status" = 201 ] || fail "booking answered $status: $(cat "$tmp/booking")"
booking=$(jq -r '.id' "$tmp/booking")
total=$(jq '.totalPrice // .totalAmount // .total' "$tmp/booking")

for i in $(seq 1 30); do
  get "$staff" "$occupancy" > /dev/null
  [ "$(jq '[.days[].roomsSold] | add' "$tmp/body")" -eq $((sold_before + 2)) ] && break
  sleep 1
done
[ "$(jq '[.days[].roomsSold] | add' "$tmp/body")" -eq $((sold_before + 2)) ] || fail "the 2-night booking is not in occupancy: $(cat "$tmp/body")"
get "$staff" "/api/analytics/bookings/trend?from=$today&to=$today" > /dev/null
[ "$(jq '.totalCreated' "$tmp/body")" -eq $((created_before + 1)) ] || fail "the booking is not in today's trend: $(cat "$tmp/body")"
jq -n --argjson a "$(revenue)" --argjson b "$revenue_before" --argjson t "$total" '($a - $b - $t) | fabs < 0.01' > /dev/null \
  || fail "Deluxe revenue did not grow by the booking total $total"
echo "ok  booking $booking: 2 nights sold, 1 created today, Deluxe revenue + $total"

curl -sS -o /dev/null -X DELETE -H "Authorization: Bearer $guest" "$api/api/bookings/$booking"
for i in $(seq 1 30); do
  get "$staff" "$occupancy" > /dev/null
  [ "$(jq '[.days[].roomsSold] | add' "$tmp/body")" -eq "$sold_before" ] && break
  sleep 1
done
[ "$(jq '[.days[].roomsSold] | add' "$tmp/body")" -eq "$sold_before" ] || fail "the cancelled booking still holds nights: $(cat "$tmp/body")"
get "$staff" "/api/analytics/bookings/trend?from=$today&to=$today" > /dev/null
[ "$(jq '.totalCancelled' "$tmp/body")" -eq $((cancelled_before + 1)) ] || fail "the cancellation is not in today's trend: $(cat "$tmp/body")"
jq -n --argjson a "$(revenue)" --argjson b "$revenue_before" '($a - $b) | fabs < 0.01' > /dev/null || fail "revenue kept the cancelled booking"
booking=""
echo "ok  cancellation: nights released, 1 cancelled today, revenue back"

#!/bin/sh
# F-53: pricing-api on the running full-mode stack (deploy/full.env). Run after messaging-smoke.sh:
#   docker compose --env-file deploy/full.env up -d --wait && sh scripts/pricing-smoke.sh
# Covers: a quote through the gateway is $100 per night by default (A-02) with source PricingService; validation is a
# 400 validation_failed; pricing-api loaded the room inventory from booking-api (readiness Healthy); with the occupancy
# rule switched on, booking all four Suites for a night (booking-api -> outbox -> RabbitMQ -> pricing-api projection)
# adds +20 % to that night only, and cancelling one removes it; booking-api prices a booking through pricing-api
# (PriceSource PricingService) and, with pricing-api stopped, still books at $100/night (PriceSource Fallback, D-05).
# pricing-api is restarted with the default rules at the end. Needs curl and jq.
set -eu

gateway=${GATEWAY_BASE_URL:-http://localhost:8080}
# booking-api directly for bookings (see messaging-smoke.sh: the gateway's key refresh cooldown after restarts).
api=${API_BASE_URL:-http://localhost:5080}
checkin=$(date -u -d '+61 days' +%F 2>/dev/null || date -u -v+61d +%F)
night2=$(date -u -d '+62 days' +%F 2>/dev/null || date -u -v+62d +%F)
checkout=$(date -u -d '+63 days' +%F 2>/dev/null || date -u -v+63d +%F)
tmp=$(mktemp -d)
bookings=""
token=""

cleanup() {
  for id in $bookings; do
    curl -sS -o /dev/null -X DELETE -H "Authorization: Bearer $token" "$api/api/bookings/$id" || true
  done
  docker compose --env-file deploy/full.env up -d --wait --wait-timeout 120 pricing-api > /dev/null 2>&1 || true
  rm -rf "$tmp"
}
trap cleanup EXIT

fail() {
  echo "::error::pricing smoke: $*" >&2
  exit 1
}

quote() {
  curl -sS -o "$tmp/quote" -w '%{http_code}' "$gateway/api/prices/quote?roomType=$1&checkin=$checkin&checkout=$checkout"
}

[ "$(quote Suite)" = 200 ] || fail "quote through the gateway answered $(cat "$tmp/quote")"
jq -e '.total == 200 and .source == "PricingService" and .currency == "USD" and ([.nights[].rate] == [100, 100])' "$tmp/quote" > /dev/null \
  || fail "default quote is not 2 x \$100: $(cat "$tmp/quote")"
echo "ok  quote through the gateway: 2 nights x \$100, source PricingService"

status=$(curl -sS -o "$tmp/problem" -w '%{http_code}' "$gateway/api/prices/quote?roomType=Suite&checkin=$checkout&checkout=$checkin")
[ "$status" = 400 ] && jq -e '.code == "validation_failed" and .errorCodes.checkout == ["checkout_after_checkin"]' "$tmp/problem" > /dev/null \
  || fail "reversed dates answered $status: $(cat "$tmp/problem")"
echo "ok  reversed dates are 400 validation_failed"

# Occupancy rule on: pricing-api restarts and reloads the inventory from booking-api (/internal/rooms).
PRICING_OCCUPANCY_RULE=true docker compose --env-file deploy/full.env up -d --wait --wait-timeout 120 pricing-api > /dev/null
docker compose exec -T pricing-api wget -qO- http://127.0.0.1:8080/health/ready | grep -q Healthy \
  || fail "pricing-api is not ready (inventory or consumer) with the occupancy rule on"
echo "ok  pricing-api ready with the occupancy rule: inventory loaded, consuming booking events"

token=$(curl -sS -H 'Content-Type: application/json' --data '{"username":"guest1","password":"guest1-demo"}' "$api/api/auth/token" | jq -r '.accessToken')
suites=$(curl -sS "$api/api/rooms/availability?checkin=$checkin&checkout=$night2&roomType=Suite" | jq -r '[.rooms[] | select(.roomType == "Suite") | .roomId] | .[]')
[ "$(echo "$suites" | wc -w)" -eq 4 ] || fail "expected 4 free Suites on $checkin, got: $suites"
for room in $suites; do
  status=$(curl -sS -o "$tmp/booking" -w '%{http_code}' -H 'Content-Type: application/json' -H "Authorization: Bearer $token" \
    --data "{\"roomId\":$room,\"checkIn\":\"$checkin\",\"checkOut\":\"$night2\"}" "$api/api/bookings")
  [ "$status" = 201 ] || fail "booking Suite $room answered $status"
  bookings="$bookings $(jq -r '.id' "$tmp/booking")"
done

# All four Suites booked on the first night: +20 % there, the second night stays $100.
for i in $(seq 1 30); do
  quote Suite > /dev/null
  jq -e '[.nights[].rate] == [120, 100]' "$tmp/quote" > /dev/null && break
  sleep 1
done
jq -e '[.nights[].rate] == [120, 100] and .nights[0].appliedRules == ["occupancy"] and .total == 220' "$tmp/quote" > /dev/null \
  || fail "occupancy surcharge missing after booking all Suites: $(cat "$tmp/quote")"
quote Deluxe > /dev/null
jq -e '.total == 200' "$tmp/quote" > /dev/null || fail "Deluxe changed with Suite occupancy: $(cat "$tmp/quote")"
echo "ok  all 4 Suites booked on $checkin: that night \$120 (occupancy), the next \$100; Deluxe unaffected"

first=$(echo "$bookings" | awk '{print $1}')
curl -sS -o /dev/null -X DELETE -H "Authorization: Bearer $token" "$api/api/bookings/$first"
for i in $(seq 1 30); do
  quote Suite > /dev/null
  jq -e '.total == 200' "$tmp/quote" > /dev/null && break
  sleep 1
done
jq -e '.total == 200' "$tmp/quote" > /dev/null || fail "surcharge kept after a cancellation: $(cat "$tmp/quote")"
echo "ok  one Suite cancelled: back to \$100 per night"

# booking-api -> pricing-api (PRICING_URL in deploy/full.env): the booking records where its price came from.
price_of() {
  docker compose exec -T -e PGPASSWORD="${BOOKING_DB_PASSWORD:-dev-only-booking}" db \
    psql -h 127.0.0.1 -U booking_app -d booking -v ON_ERROR_STOP=1 --no-psqlrc -Atc \
    "select \"PriceSource\" || ' ' || \"TotalAmount\" from \"Bookings\" where \"Id\" = '$1'"
}
book() {
  status=$(curl -sS -o "$tmp/booking" -w '%{http_code}' -H 'Content-Type: application/json' -H "Authorization: Bearer $token" \
    --data "{\"roomId\":$1,\"checkIn\":\"$checkin\",\"checkOut\":\"$checkout\"}" "$api/api/bookings")
  [ "$status" = 201 ] || fail "booking room $1 answered $status: $(cat "$tmp/booking")"
  id=$(jq -r '.id' "$tmp/booking")
  bookings="$bookings $id"
}
deluxe=$(curl -sS "$api/api/rooms/availability?checkin=$checkin&checkout=$checkout" | jq -r '[.rooms[] | select(.roomType == "Deluxe") | .roomId] | .[0:2] | .[]')
[ "$(echo "$deluxe" | wc -w)" -eq 2 ] || fail "expected 2 free Deluxe rooms, got: $deluxe"
book "$(echo "$deluxe" | sed -n 1p)"
[ "$(price_of "$id")" = "PricingService 200.00" ] || fail "booking not priced by pricing-api: $(price_of "$id")"
echo "ok  booking-api priced a booking through pricing-api (PriceSource PricingService)"

docker compose --env-file deploy/full.env stop pricing-api > /dev/null 2>&1
book "$(echo "$deluxe" | sed -n 2p)"
[ "$(price_of "$id")" = "Fallback 200.00" ] || fail "booking without pricing-api is not a \$100/night fallback: $(price_of "$id")"
echo "ok  pricing-api stopped: the booking still succeeds at \$100/night (PriceSource Fallback)"
echo "pricing smoke test passed"

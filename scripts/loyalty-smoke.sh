#!/bin/sh
# F-71: loyalty-api on the running full-mode stack (deploy/full.env). Run after analytics-smoke.sh:
#   docker compose --env-file deploy/full.env up -d --wait && sh scripts/loyalty-smoke.sh
# Covers: /api/loyalty/** through the gateway needs a token (401) and answers Cache-Control: no-store; a guest reads
# their own member but not another guest's (403), Staff read any member, only an Admin adjusts (Guest 403, debit below
# zero 409); loyalty-api is ready (database, consumer, outbox). A booking made through booking-api (outbox -> RabbitMQ
# -> loyalty-api) earns 10 points per $1 as pending points with an Earn ledger entry, and its cancellation reverses
# them (Reverse entry). The Admin adjustment it makes is taken back at the end. Needs curl and jq.
set -eu

gateway=${GATEWAY_BASE_URL:-http://localhost:8080}
# booking-api directly for sign-in and bookings (sign-in is limited per address at the gateway; see messaging-smoke.sh).
api=${API_BASE_URL:-http://localhost:5080}
checkin=$(date -u -d '+81 days' +%F 2>/dev/null || date -u -v+81d +%F)
checkout=$(date -u -d '+83 days' +%F 2>/dev/null || date -u -v+83d +%F)
tmp=$(mktemp -d)
booking=""
guest=""

cleanup() {
  [ -z "$booking" ] || curl -sS -o /dev/null -X DELETE -H "Authorization: Bearer $guest" "$api/api/bookings/$booking" || true
  rm -rf "$tmp"
}
trap cleanup EXIT

fail() {
  echo "::error::loyalty smoke: $*" >&2
  exit 1
}

# sign_in <user> -> token; the whole answer in $tmp/<user>.json. The token endpoint allows 5 sign-ins a minute per IP
# (T-04) and the smoke tests before this one already used some, so a 429 waits for its Retry-After and tries again.
sign_in() {
  for _ in 1 2 3; do
    status=$(curl -sS -D "$tmp/$1.headers" -o "$tmp/$1.json" -w '%{http_code}' -H 'Content-Type: application/json' \
      --data "{\"username\":\"$1\",\"password\":\"$1-demo\"}" "$api/api/auth/token")
    [ "$status" = 429 ] || break
    wait=$(grep -i '^retry-after:' "$tmp/$1.headers" | tr -dc '0-9')
    sleep "${wait:-60}"
  done
  [ "$status" = 200 ] || fail "sign-in as $1 answered $status: $(cat "$tmp/$1.json")"
  jq -r '.accessToken' "$tmp/$1.json"
}

# call <token|-> <method> <path> [body] -> status; body in $tmp/body, headers in $tmp/headers
call() {
  auth=""
  [ "$1" = "-" ] || auth="Authorization: Bearer $1"
  if [ -n "${4:-}" ]; then
    curl -sS -D "$tmp/headers" -o "$tmp/body" -w '%{http_code}' -X "$2" -H "${auth:-X-No-Auth: 1}" -H 'Content-Type: application/json' --data "$4" "$gateway$3"
  else
    curl -sS -D "$tmp/headers" -o "$tmp/body" -w '%{http_code}' -X "$2" -H "${auth:-X-No-Auth: 1}" "$gateway$3"
  fi
}

guest=$(sign_in guest1)
guest_id=$(jq -r '.guestId' "$tmp/guest1.json")
other=$(sign_in guest2)
staff=$(sign_in staff)
admin=$(sign_in admin)
member="/api/loyalty/members/$guest_id"

docker compose exec -T loyalty-api wget -qO- http://127.0.0.1:8080/health/ready | grep -q Healthy \
  || fail "loyalty-api is not ready (database, consumer or outbox)"
[ "$(call - GET /api/loyalty/tiers)" = 401 ] || fail "no token answered $(cat "$tmp/body")"
[ "$(call "$guest" GET /api/loyalty/tiers)" = 200 ] || fail "tiers answered $(cat "$tmp/body")"
jq -e '[.[].tier] == ["Silver","Gold","Platinum"]' "$tmp/body" > /dev/null || fail "unexpected tiers: $(cat "$tmp/body")"
[ "$(call "$guest" GET "$member")" = 200 ] || fail "own member answered $(cat "$tmp/body")"
grep -qi '^cache-control: no-store' "$tmp/headers" || fail "the member is not Cache-Control: no-store"
[ "$(call "$other" GET "$member")" = 403 ] || fail "another guest read the member: $(cat "$tmp/body")"
[ "$(call "$staff" GET "$member")" = 200 ] || fail "Staff could not read the member: $(cat "$tmp/body")"
[ "$(call "$guest" POST "$member/adjustments" '{"points":100,"reason":"Goodwill"}')" = 403 ] || fail "a Guest adjusted points"
[ "$(call "$staff" POST "$member/adjustments" '{"points":100,"reason":"Goodwill"}')" = 403 ] || fail "Staff adjusted points"
echo "ok  /api/loyalty: no token 401, no-store, own member 200, another guest 403, Staff read, only Admin adjusts"

call "$guest" GET "$member" > /dev/null
pending_before=$(jq '.pendingPoints' "$tmp/body")
balance_before=$(jq '.pointsBalance' "$tmp/body")
[ "$(call "$admin" POST "$member/adjustments" "{\"points\":-$((balance_before + 1)),\"reason\":\"Correction\"}")" = 409 ] \
  || fail "a debit below zero answered $(cat "$tmp/body")"
[ "$(call "$admin" POST "$member/adjustments" '{"points":250,"reason":"Goodwill"}')" = 200 ] || fail "Admin credit answered $(cat "$tmp/body")"
[ "$(jq '.pointsBalance' "$tmp/body")" -eq $((balance_before + 250)) ] || fail "the credit is not in the balance: $(cat "$tmp/body")"
[ "$(call "$admin" POST "$member/adjustments" '{"points":-250,"reason":"Correction"}')" = 200 ] || fail "Admin debit answered $(cat "$tmp/body")"
echo "ok  Admin credit and debit (balance back to $balance_before), debit below zero 409"

room=$(curl -sS "$api/api/rooms/availability?checkin=$checkin&checkout=$checkout&roomType=Standard" | jq -r '[.rooms[] | select(.roomType == "Standard") | .roomId][0]')
[ "$room" != null ] || fail "no free Standard room from $checkin"
status=$(curl -sS -o "$tmp/booking" -w '%{http_code}' -H 'Content-Type: application/json' -H "Authorization: Bearer $guest" \
  --data "{\"roomId\":$room,\"checkIn\":\"$checkin\",\"checkOut\":\"$checkout\"}" "$api/api/bookings")
[ "$status" = 201 ] || fail "booking answered $status: $(cat "$tmp/booking")"
booking=$(jq -r '.id' "$tmp/booking")
total=$(jq '.totalPrice // .totalAmount // .total' "$tmp/booking")
earned=$(jq -n --argjson t "$total" '($t * 10) | floor')

for i in $(seq 1 30); do
  call "$guest" GET "$member" > /dev/null
  [ "$(jq '.pendingPoints' "$tmp/body")" -eq $((pending_before + earned)) ] && break
  sleep 1
done
[ "$(jq '.pendingPoints' "$tmp/body")" -eq $((pending_before + earned)) ] || fail "the booking did not earn $earned pending points: $(cat "$tmp/body")"
[ "$(call "$guest" GET "$member/ledger?pageSize=5")" = 200 ] || fail "ledger answered $(cat "$tmp/body")"
jq -e --arg b "$booking" --argjson p "$earned" '[.items[] | select(.bookingId == $b and .kind == "Earn" and .points == $p and .pending)] | length == 1' "$tmp/body" > /dev/null \
  || fail "no pending Earn entry of $earned for the booking: $(cat "$tmp/body")"
echo "ok  booking $booking ($total) earned $earned pending points with an Earn entry"

curl -sS -o /dev/null -X DELETE -H "Authorization: Bearer $guest" "$api/api/bookings/$booking"
for i in $(seq 1 30); do
  call "$guest" GET "$member" > /dev/null
  [ "$(jq '.pendingPoints' "$tmp/body")" -eq "$pending_before" ] && break
  sleep 1
done
[ "$(jq '.pendingPoints' "$tmp/body")" -eq "$pending_before" ] || fail "the cancellation did not reverse the points: $(cat "$tmp/body")"
call "$guest" GET "$member/ledger?pageSize=5" > /dev/null
jq -e --arg b "$booking" --argjson p "$earned" '[.items[] | select(.bookingId == $b and .kind == "Reverse" and .points == -$p)] | length == 1' "$tmp/body" > /dev/null \
  || fail "no Reverse entry for the cancelled booking: $(cat "$tmp/body")"
booking=""
echo "ok  cancellation reversed the points (Reverse entry)"

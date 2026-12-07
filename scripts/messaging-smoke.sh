#!/bin/sh
# F-52: integration events on the running full-mode stack with messaging on (ADR 0006). Run after compose-smoke.sh:
#   RABBITMQ_HOST=rabbitmq docker compose --env-file deploy/full.env up -d --wait && sh scripts/messaging-smoke.sh
# Covers: vhost /hotel and the per-service users exist; a booking and its cancellation reach booking.events through the
# outbox as booking-created.v1 and booking-cancelled.v1 with message-id = eventId and no personal data; the booking
# user cannot sign in to the management API; with RabbitMQ stopped a booking still commits (readiness Degraded) and its
# event arrives once the broker is back. Uses a temporary queue, deleted at the end. Needs curl and jq.
set -eu

# booking-api directly: CI restarts it with messaging on, and the gateway re-reads the new signing key only after its
# key refresh cooldown (F-50), so a fresh token would get 401 there for a while. The gateway path is covered elsewhere.
api=${API_BASE_URL:-http://localhost:5080}
base=$api
mgmt=${RABBITMQ_MANAGEMENT_URL:-http://localhost:15672}/api
vhost=%2Fhotel
queue=smoke.booking-events
checkin=$(date -u -d '+47 days' +%F 2>/dev/null || date -u -v+47d +%F)
checkout=$(date -u -d '+48 days' +%F 2>/dev/null || date -u -v+48d +%F)
tmp=$(mktemp -d)
# Credentials go to curl in netrc files, never on the command line (process list, gitleaks).
mgmt_host=$(echo "$mgmt" | sed -e 's|^[a-z]*://||' -e 's|[:/].*||')
printf 'machine %s login admin password %s\n' "$mgmt_host" "${RABBITMQ_ADMIN_PASSWORD:-dev-only-rabbitmq-admin}" > "$tmp/admin.netrc"
printf 'machine %s login booking password %s\n' "$mgmt_host" "${RABBITMQ_BOOKING_PASSWORD:-dev-only-rabbitmq-booking}" > "$tmp/booking.netrc"
admin="--netrc-file $tmp/admin.netrc"
trap 'curl -sS -o /dev/null $admin -X DELETE "$mgmt/queues/$vhost/$queue" || true; rm -rf "$tmp"' EXIT

fail() {
  echo "::error::messaging smoke: $*" >&2
  exit 1
}

put() {
  curl -sS -o /dev/null -w '%{http_code}' $admin -X PUT -H 'Content-Type: application/json' --data "$2" "$mgmt/$1"
}

curl -sS $admin "$mgmt/users" | jq -e '[.[].name] | sort == ["admin","booking"]' > /dev/null || fail "unexpected broker users"
[ "$(curl -sS -o /dev/null -w '%{http_code}' --netrc-file "$tmp/booking.netrc" "$mgmt/whoami")" = 401 ] \
  || fail "the booking user can use the management API"
echo "ok  vhost /hotel with users admin and booking; booking has no management access"

case "$(put "exchanges/$vhost/booking.events" '{"type":"topic","durable":true}')" in 201 | 204) ;; *) fail "cannot declare booking.events" ;; esac
case "$(put "queues/$vhost/$queue" '{"durable":true,"auto_delete":false}')" in 201 | 204) ;; *) fail "cannot declare the smoke queue" ;; esac
curl -sS -o /dev/null $admin -X POST -H 'Content-Type: application/json' --data '{"routing_key":"*.v1"}' \
  "$mgmt/bindings/$vhost/e/booking.events/q/$queue"

token=$(curl -sS -H 'Content-Type: application/json' --data '{"username":"guest1","password":"guest1-demo"}' "$base/api/auth/token" | jq -r '.accessToken')

# book <checkin> <checkout>: books the first free room as guest1 and prints the booking id.
book() {
  room=$(curl -sS "$base/api/rooms/availability?checkin=$1&checkout=$2" | jq -r '.rooms[0].roomId')
  status=$(curl -sS -o "$tmp/booking" -w '%{http_code}' -H 'Content-Type: application/json' -H "Authorization: Bearer $token" \
    --data "{\"roomId\":$room,\"checkIn\":\"$1\",\"checkOut\":\"$2\"}" "$base/api/bookings")
  [ "$status" = 201 ] || fail "booking answered $status"
  jq -r '.id' "$tmp/booking"
}

# receive <booking id> <count>: waits up to 60 s for the booking's events and keeps them in $tmp/messages.
receive() {
  : > "$tmp/messages"
  for i in $(seq 1 60); do
    curl -sS $admin -X POST -H 'Content-Type: application/json' \
      --data '{"count":50,"ackmode":"ack_requeue_false","encoding":"auto"}' "$mgmt/queues/$vhost/$queue/get" \
      | jq -c --arg stream "booking-$1" '.[] | select(.payload | fromjson | .streamId == $stream)' >> "$tmp/messages"
    [ "$(wc -l < "$tmp/messages")" -ge "$2" ] && break
    sleep 1
  done
  [ "$(wc -l < "$tmp/messages")" -eq "$2" ] || fail "expected $2 events of booking $1, got $(wc -l < "$tmp/messages")"
}

booking=$(book "$checkin" "$checkout")
curl -sS -o /dev/null -X DELETE -H "Authorization: Bearer $token" "$base/api/bookings/$booking"
receive "$booking" 2
jq -s -e '[.[].routing_key] | sort == ["booking-cancelled.v1","booking-created.v1"]' "$tmp/messages" > /dev/null \
  || fail "unexpected routing keys"
jq -s -e 'all(.[]; .properties.message_id == (.payload | fromjson | .eventId) and .properties.delivery_mode == 2)' "$tmp/messages" > /dev/null \
  || fail "message-id or delivery mode wrong"
! grep -q '@' "$tmp/messages" || fail "an e-mail address is on the wire"
echo "ok  booking and cancellation published to booking.events through the outbox"

docker compose stop rabbitmq > /dev/null 2>&1
booking=$(book "$checkin" "$checkout")
for i in $(seq 1 30); do [ "$(curl -sS "$api/health/ready")" = Degraded ] && break; sleep 1; done
[ "$(curl -sS "$api/health/ready")" = Degraded ] || fail "readiness not Degraded with RabbitMQ stopped"
docker compose --env-file deploy/full.env up -d --wait --wait-timeout 120 rabbitmq > /dev/null 2>&1
receive "$booking" 1
for i in $(seq 1 30); do [ "$(curl -sS "$api/health/ready")" = Healthy ] && break; sleep 1; done
[ "$(curl -sS "$api/health/ready")" = Healthy ] || fail "readiness did not recover after RabbitMQ came back"
curl -sS -o /dev/null -X DELETE -H "Authorization: Bearer $token" "$base/api/bookings/$booking"
echo "ok  RabbitMQ outage: the booking committed, readiness Degraded, its event published after the restart"
echo "messaging smoke test passed"

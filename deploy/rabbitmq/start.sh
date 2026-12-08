#!/bin/sh
# F-52, F-53, F-68: renders the broker's users, vhost and permissions from the environment, then starts RabbitMQ.
# One least-privilege user per service (threat model T-38), all in vhost /hotel:
#   admin         management UI on 127.0.0.1:15672 only (local operations)
#   booking       may write to the booking.events exchange; F-66: configures, writes and reads only its own push queue
#                 booking.realtime-push and its retry objects (booking.requeue, booking.dlx, booking.dead-letter,
#                 booking.delay.*), and reads booking.events to bind that queue. It can never configure booking.events.
#   notification  configures, writes and reads only its own notification.* queues and exchanges (work, delay, requeue,
#                 dead-letter) and may read booking.events to bind its queues to it; never publishes there
#   pricing       the same for pricing.* (F-53: occupancy projection)
#   analytics     the same for analytics.* (F-68: booking facts for the dashboard)
# Exchanges that producers publish to are declared here, so no producer needs configure rights (T-38).
# Passwords are DEV-ONLY defaults (.env.example).
# Re-imported on every start, so a changed password in .env applies after `docker compose up -d`.
set -eu

: "${RABBITMQ_ADMIN_PASSWORD:?RABBITMQ_ADMIN_PASSWORD must be set}"
: "${RABBITMQ_BOOKING_PASSWORD:?RABBITMQ_BOOKING_PASSWORD must be set}"
: "${RABBITMQ_NOTIFICATION_PASSWORD:?RABBITMQ_NOTIFICATION_PASSWORD must be set}"
: "${RABBITMQ_PRICING_PASSWORD:?RABBITMQ_PRICING_PASSWORD must be set}"
: "${RABBITMQ_ANALYTICS_PASSWORD:?RABBITMQ_ANALYTICS_PASSWORD must be set}"

# Control characters would make the JSON invalid: refuse them instead of starting a broken broker.
for p in "$RABBITMQ_ADMIN_PASSWORD" "$RABBITMQ_BOOKING_PASSWORD" "$RABBITMQ_NOTIFICATION_PASSWORD" "$RABBITMQ_PRICING_PASSWORD" "$RABBITMQ_ANALYTICS_PASSWORD"; do
  case "$p" in *[[:cntrl:]]*) echo "start.sh: a RabbitMQ password contains control characters" >&2; exit 1 ;; esac
done

# Import only adds or updates: a user removed from this file stays in the rabbitmq-data volume until
# `docker compose --profile "*" down -v` or `rabbitmqctl delete_user`.
# JSON string escaping for the two characters a password may contain that JSON reserves.
esc() { printf '%s' "$1" | sed -e 's/\\/\\\\/g' -e 's/"/\\"/g'; }

umask 077
mkdir -p /run/rabbitmq
cat > /run/rabbitmq/definitions.json <<JSON
{
  "vhosts": [{ "name": "/hotel" }],
  "exchanges": [
    { "name": "booking.events", "vhost": "/hotel", "type": "topic", "durable": true, "auto_delete": false, "internal": false, "arguments": {} }
  ],
  "users": [
    { "name": "admin", "password": "$(esc "$RABBITMQ_ADMIN_PASSWORD")", "tags": ["administrator"] },
    { "name": "booking", "password": "$(esc "$RABBITMQ_BOOKING_PASSWORD")", "tags": [] },
    { "name": "notification", "password": "$(esc "$RABBITMQ_NOTIFICATION_PASSWORD")", "tags": [] },
    { "name": "pricing", "password": "$(esc "$RABBITMQ_PRICING_PASSWORD")", "tags": [] },
    { "name": "analytics", "password": "$(esc "$RABBITMQ_ANALYTICS_PASSWORD")", "tags": [] }
  ],
  "permissions": [
    { "user": "admin", "vhost": "/hotel", "configure": ".*", "write": ".*", "read": ".*" },
    { "user": "booking", "vhost": "/hotel", "configure": "^booking\\\\.(realtime-push|requeue|dlx|dead-letter|delay\\\\..+)\$", "write": "^booking\\\\.(events|realtime-push|requeue|dlx|dead-letter|delay\\\\..+)\$", "read": "^booking\\\\.(events|realtime-push|requeue|dlx|dead-letter|delay\\\\..+)\$" },
    { "user": "notification", "vhost": "/hotel", "configure": "^notification\\\\.", "write": "^notification\\\\.", "read": "^(booking\\\\.events\$|notification\\\\.)" },
    { "user": "pricing", "vhost": "/hotel", "configure": "^pricing\\\\.", "write": "^pricing\\\\.", "read": "^(booking\\\\.events\$|pricing\\\\.)" },
    { "user": "analytics", "vhost": "/hotel", "configure": "^analytics\\\\.", "write": "^analytics\\\\.", "read": "^(booking\\\\.events\$|analytics\\\\.)" }
  ]
}
JSON

exec docker-entrypoint.sh rabbitmq-server

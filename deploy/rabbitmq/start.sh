#!/bin/sh
# F-52: renders the broker's users, vhost and permissions from the environment, then starts RabbitMQ.
# One least-privilege user per service (threat model T-38), all in vhost /hotel:
#   admin         management UI on 127.0.0.1:15672 only (local operations)
#   booking       may write to the booking.events exchange only; configures and reads nothing
# Exchanges that producers publish to are declared here, so no producer needs configure rights (T-38).
# The notification worker's user is added with its queues. Passwords are DEV-ONLY defaults (.env.example).
# Re-imported on every start, so a changed password in .env applies after `docker compose up -d`.
set -eu

: "${RABBITMQ_ADMIN_PASSWORD:?RABBITMQ_ADMIN_PASSWORD must be set}"
: "${RABBITMQ_BOOKING_PASSWORD:?RABBITMQ_BOOKING_PASSWORD must be set}"

# Control characters would make the JSON invalid: refuse them instead of starting a broken broker.
for p in "$RABBITMQ_ADMIN_PASSWORD" "$RABBITMQ_BOOKING_PASSWORD"; do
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
    { "name": "booking", "password": "$(esc "$RABBITMQ_BOOKING_PASSWORD")", "tags": [] }
  ],
  "permissions": [
    { "user": "admin", "vhost": "/hotel", "configure": ".*", "write": ".*", "read": ".*" },
    { "user": "booking", "vhost": "/hotel", "configure": "^\$", "write": "^booking\\\\.events\$", "read": "^\$" }
  ]
}
JSON

exec docker-entrypoint.sh rabbitmq-server

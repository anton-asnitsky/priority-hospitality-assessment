#!/bin/sh
# F-52: renders the broker's users, vhost and permissions from the environment, then starts RabbitMQ.
# One least-privilege user per service (threat model T-38), all in vhost /hotel:
#   admin         management UI on 127.0.0.1:15672 only (local operations)
#   booking       may declare and write the booking.events exchange; reads nothing
# The notification worker's user is added with its queues. Passwords are DEV-ONLY defaults (.env.example).
# Re-imported on every start, so a changed password in .env applies after `docker compose up -d`.
set -eu

: "${RABBITMQ_ADMIN_PASSWORD:?RABBITMQ_ADMIN_PASSWORD must be set}"
: "${RABBITMQ_BOOKING_PASSWORD:?RABBITMQ_BOOKING_PASSWORD must be set}"

# JSON string escaping for the two characters a password may contain that JSON reserves.
esc() { printf '%s' "$1" | sed -e 's/\\/\\\\/g' -e 's/"/\\"/g'; }

umask 077
mkdir -p /run/rabbitmq
cat > /run/rabbitmq/definitions.json <<JSON
{
  "vhosts": [{ "name": "/hotel" }],
  "users": [
    { "name": "admin", "password": "$(esc "$RABBITMQ_ADMIN_PASSWORD")", "tags": ["administrator"] },
    { "name": "booking", "password": "$(esc "$RABBITMQ_BOOKING_PASSWORD")", "tags": [] }
  ],
  "permissions": [
    { "user": "admin", "vhost": "/hotel", "configure": ".*", "write": ".*", "read": ".*" },
    { "user": "booking", "vhost": "/hotel", "configure": "^booking\\\\.events\$", "write": "^booking\\\\.events\$", "read": "^\$" }
  ]
}
JSON

exec docker-entrypoint.sh rabbitmq-server

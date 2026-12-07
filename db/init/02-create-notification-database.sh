#!/bin/sh
# F-52: database `notification` and its least-privilege roles (ADR 0018, services.md 6.3), like 01 does for booking.
#
#   notification_migrator  DDL owner of database `notification`; used only by the notification-migrate step and CI.
#   notification_app       runtime role of notification-worker: CONNECT + USAGE here, table grants from its migrations.
#
# Idempotent, so it runs in two places: by the postgres image on an empty `pgdata` volume, and by the compose one-shot
# `notification-db-init` on every `up` of the messaging profile, which adds the database to a volume created before
# F-52 and re-applies the passwords from .env. Needs PGHOST (or the image's socket) and a superuser.
set -eu

: "${NOTIFICATION_MIGRATOR_PASSWORD:?NOTIFICATION_MIGRATOR_PASSWORD must be set}"
: "${NOTIFICATION_DB_PASSWORD:?NOTIFICATION_DB_PASSWORD must be set}"

# Passwords travel as psql variables quoted with :'var', never spliced into the SQL text.
psql -v ON_ERROR_STOP=1 --no-psqlrc \
  --username "$POSTGRES_USER" --dbname "${POSTGRES_DB:-postgres}" \
  --set migrator_password="$NOTIFICATION_MIGRATOR_PASSWORD" \
  --set app_password="$NOTIFICATION_DB_PASSWORD" <<'SQL'
SELECT 'CREATE ROLE notification_migrator LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS'
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'notification_migrator')\gexec
SELECT 'CREATE ROLE notification_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS CONNECTION LIMIT 20'
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'notification_app')\gexec
-- Re-applied on every run: keep the passwords out of the server log whatever log_statement says.
SET log_statement = 'none';
ALTER ROLE notification_migrator PASSWORD :'migrator_password';
ALTER ROLE notification_app PASSWORD :'app_password';
RESET log_statement;
-- The worker holds a transaction (inbox row) while it calls booking-api and SMTP: never let a stuck send pin a
-- connection (CONNECTION LIMIT 20 vs prefetch 16 and the pool).
ALTER ROLE notification_app SET idle_in_transaction_session_timeout = '60s';
ALTER ROLE notification_app SET statement_timeout = '30s';

SELECT 'CREATE DATABASE notification OWNER notification_migrator ENCODING ''UTF8'' TEMPLATE template0'
WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'notification')\gexec
REVOKE ALL ON DATABASE notification FROM PUBLIC;
GRANT CONNECT ON DATABASE notification TO notification_app;
-- Timestamps are timestamptz in UTC (D-09).
ALTER DATABASE notification SET timezone TO 'UTC';

\connect notification
-- The migrator owns the schema it migrates; no other role may create objects in it.
ALTER SCHEMA public OWNER TO notification_migrator;
REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO notification_app;
SQL

echo "02-create-notification-database: database 'notification' with roles notification_migrator and notification_app is ready."

#!/bin/sh
# Creates the per-service databases and least-privilege login roles (ADR 0018, deployment.md 4.1).
# Runs once, as the container superuser, when the `pgdata` volume is empty.
#
#   booking_migrator  DDL owner of database `booking`; used only by the `migrate` step and CI.
#   booking_app       runtime role of booking-api: CONNECT + USAGE only here; table grants
#                     come from EF Core migrations, versioned with the tables they protect.
#
# Pricing, notification, analytics and loyalty databases are added here with F-52/F-53/F-68/F-71.
set -eu

: "${BOOKING_MIGRATOR_PASSWORD:?BOOKING_MIGRATOR_PASSWORD must be set}"
: "${BOOKING_DB_PASSWORD:?BOOKING_DB_PASSWORD must be set}"

# Passwords travel as psql variables quoted with :'var', never spliced into the SQL text.
psql -v ON_ERROR_STOP=1 --no-psqlrc \
  --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" \
  --set migrator_password="$BOOKING_MIGRATOR_PASSWORD" \
  --set app_password="$BOOKING_DB_PASSWORD" <<'SQL'
CREATE ROLE booking_migrator LOGIN PASSWORD :'migrator_password'
  NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
CREATE ROLE booking_app LOGIN PASSWORD :'app_password'
  NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS
  CONNECTION LIMIT 50;

CREATE DATABASE booking OWNER booking_migrator ENCODING 'UTF8' TEMPLATE template0;
REVOKE ALL ON DATABASE booking FROM PUBLIC;
GRANT CONNECT ON DATABASE booking TO booking_app;
-- Timestamps are timestamptz in UTC (D-09).
ALTER DATABASE booking SET timezone TO 'UTC';
-- Service roles reach only their own database, not the maintenance one.
REVOKE CONNECT ON DATABASE postgres FROM PUBLIC;
REVOKE CONNECT ON DATABASE template1 FROM PUBLIC;

\connect booking
-- The migrator owns the schema it migrates; no other role may create objects in it.
ALTER SCHEMA public OWNER TO booking_migrator;
REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO booking_app;
SQL

echo "01-create-databases: database 'booking' with roles booking_migrator and booking_app is ready."

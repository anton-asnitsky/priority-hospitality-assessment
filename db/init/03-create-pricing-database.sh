#!/bin/sh
# F-53: database `pricing` and its least-privilege roles (ADR 0018, services.md 6.2), like 01 does for booking.
#
#   pricing_migrator  DDL owner of database `pricing`; used only by the pricing-migrate step and CI.
#   pricing_app       runtime role of pricing-api: CONNECT + USAGE here, table grants from its migrations.
#
# Idempotent, so it runs in two places: by the postgres image on an empty `pgdata` volume, and by the compose one-shot
# `pricing-db-init` on every `up` of the pricing profile, which adds the database to a volume created before
# F-53 and re-applies the passwords from .env. Needs PGHOST (or the image's socket) and a superuser.
set -eu

: "${PRICING_MIGRATOR_PASSWORD:?PRICING_MIGRATOR_PASSWORD must be set}"
: "${PRICING_DB_PASSWORD:?PRICING_DB_PASSWORD must be set}"

# Passwords travel as psql variables quoted with :'var', never spliced into the SQL text.
psql -v ON_ERROR_STOP=1 --no-psqlrc \
  --username "$POSTGRES_USER" --dbname "${POSTGRES_DB:-postgres}" \
  --set migrator_password="$PRICING_MIGRATOR_PASSWORD" \
  --set app_password="$PRICING_DB_PASSWORD" <<'SQL'
SELECT 'CREATE ROLE pricing_migrator LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS'
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'pricing_migrator')\gexec
SELECT 'CREATE ROLE pricing_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS CONNECTION LIMIT 20'
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'pricing_app')\gexec
-- Re-applied on every run: keep the passwords out of the server log whatever log_statement says.
SET log_statement = 'none';
ALTER ROLE pricing_migrator PASSWORD :'migrator_password';
ALTER ROLE pricing_app PASSWORD :'app_password';
RESET log_statement;
-- Quotes and projection updates are short; a stuck statement or transaction must never pin a pooled connection
-- (CONNECTION LIMIT 20 vs prefetch 16 and the request pool).
ALTER ROLE pricing_app SET idle_in_transaction_session_timeout = '60s';
ALTER ROLE pricing_app SET statement_timeout = '30s';

SELECT 'CREATE DATABASE pricing OWNER pricing_migrator ENCODING ''UTF8'' TEMPLATE template0'
WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'pricing')\gexec
REVOKE ALL ON DATABASE pricing FROM PUBLIC;
GRANT CONNECT ON DATABASE pricing TO pricing_app;
-- Timestamps are timestamptz in UTC (D-09).
ALTER DATABASE pricing SET timezone TO 'UTC';

\connect pricing
-- The migrator owns the schema it migrates; no other role may create objects in it.
ALTER SCHEMA public OWNER TO pricing_migrator;
REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO pricing_app;
SQL

echo "03-create-pricing-database: database 'pricing' with roles pricing_migrator and pricing_app is ready."

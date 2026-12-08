#!/bin/sh
# F-68: database `analytics` and its least-privilege roles (ADR 0018, services.md 6.4), like 03 does for pricing.
#
#   analytics_migrator  DDL owner of database `analytics`; used only by the analytics-migrate step and CI.
#   analytics_app       runtime role of analytics-api: CONNECT + USAGE here, table grants from its migrations.
#
# Idempotent, so it runs in two places: by the postgres image on an empty `pgdata` volume, and by the compose one-shot
# `analytics-db-init` on every `up` of the analytics profile, which adds the database to a volume created before
# F-68 and re-applies the passwords from .env. Needs PGHOST (or the image's socket) and a superuser.
set -eu

: "${ANALYTICS_MIGRATOR_PASSWORD:?ANALYTICS_MIGRATOR_PASSWORD must be set}"
: "${ANALYTICS_DB_PASSWORD:?ANALYTICS_DB_PASSWORD must be set}"

# Passwords travel as psql variables quoted with :'var', never spliced into the SQL text.
psql -v ON_ERROR_STOP=1 --no-psqlrc \
  --username "$POSTGRES_USER" --dbname "${POSTGRES_DB:-postgres}" \
  --set migrator_password="$ANALYTICS_MIGRATOR_PASSWORD" \
  --set app_password="$ANALYTICS_DB_PASSWORD" <<'SQL'
SELECT 'CREATE ROLE analytics_migrator LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS'
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'analytics_migrator')\gexec
SELECT 'CREATE ROLE analytics_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS CONNECTION LIMIT 20'
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'analytics_app')\gexec
-- Re-applied on every run: keep the passwords out of the server log whatever log_statement says.
SET log_statement = 'none';
ALTER ROLE analytics_migrator PASSWORD :'migrator_password';
ALTER ROLE analytics_app PASSWORD :'app_password';
RESET log_statement;
-- Reports and projection updates are short; a stuck statement or transaction must never pin a pooled connection
-- (CONNECTION LIMIT 20 vs prefetch 16 and the request pool).
ALTER ROLE analytics_app SET idle_in_transaction_session_timeout = '60s';
ALTER ROLE analytics_app SET statement_timeout = '30s';

SELECT 'CREATE DATABASE analytics OWNER analytics_migrator ENCODING ''UTF8'' TEMPLATE template0'
WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'analytics')\gexec
REVOKE ALL ON DATABASE analytics FROM PUBLIC;
GRANT CONNECT ON DATABASE analytics TO analytics_app;
-- Timestamps are timestamptz in UTC (D-09).
ALTER DATABASE analytics SET timezone TO 'UTC';

\connect analytics
-- The migrator owns the schema it migrates; no other role may create objects in it.
ALTER SCHEMA public OWNER TO analytics_migrator;
REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO analytics_app;
SQL

echo "04-create-analytics-database: database 'analytics' with roles analytics_migrator and analytics_app is ready."

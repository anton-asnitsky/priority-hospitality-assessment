#!/bin/sh
# F-71: database `loyalty` and its least-privilege roles (ADR 0018, services.md 6.5), like 04 does for analytics.
#
#   loyalty_migrator  DDL owner of database `loyalty`; used only by the loyalty-migrate step and CI.
#   loyalty_app       runtime role of loyalty-api: CONNECT + USAGE here, table grants from its migrations.
#
# Idempotent, so it runs in two places: by the postgres image on an empty `pgdata` volume, and by the compose one-shot
# `loyalty-db-init` on every `up` of the loyalty profile, which adds the database to a volume created before
# F-71 and re-applies the passwords from .env. Needs PGHOST (or the image's socket) and a superuser.
set -eu

: "${LOYALTY_MIGRATOR_PASSWORD:?LOYALTY_MIGRATOR_PASSWORD must be set}"
: "${LOYALTY_DB_PASSWORD:?LOYALTY_DB_PASSWORD must be set}"

# Passwords travel as psql variables quoted with :'var', never spliced into the SQL text.
psql -v ON_ERROR_STOP=1 --no-psqlrc \
  --username "$POSTGRES_USER" --dbname "${POSTGRES_DB:-postgres}" \
  --set migrator_password="$LOYALTY_MIGRATOR_PASSWORD" \
  --set app_password="$LOYALTY_DB_PASSWORD" <<'SQL'
SELECT 'CREATE ROLE loyalty_migrator LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS'
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'loyalty_migrator')\gexec
SELECT 'CREATE ROLE loyalty_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS CONNECTION LIMIT 20'
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'loyalty_app')\gexec
-- Re-applied on every run: keep the passwords out of the server log whatever log_statement says.
SET log_statement = 'none';
ALTER ROLE loyalty_migrator PASSWORD :'migrator_password';
ALTER ROLE loyalty_app PASSWORD :'app_password';
RESET log_statement;
-- Ledger writes and reads are short; a stuck statement or transaction must never pin a pooled connection
-- (CONNECTION LIMIT 20 vs prefetch 16 and the request pool).
ALTER ROLE loyalty_app SET idle_in_transaction_session_timeout = '60s';
ALTER ROLE loyalty_app SET statement_timeout = '30s';

SELECT 'CREATE DATABASE loyalty OWNER loyalty_migrator ENCODING ''UTF8'' TEMPLATE template0'
WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'loyalty')\gexec
REVOKE ALL ON DATABASE loyalty FROM PUBLIC;
GRANT CONNECT ON DATABASE loyalty TO loyalty_app;
-- Timestamps are timestamptz in UTC (D-09).
ALTER DATABASE loyalty SET timezone TO 'UTC';

\connect loyalty
-- The migrator owns the schema it migrates; no other role may create objects in it.
ALTER SCHEMA public OWNER TO loyalty_migrator;
REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO loyalty_app;
SQL

echo "05-create-loyalty-database: database 'loyalty' with roles loyalty_migrator and loyalty_app is ready."

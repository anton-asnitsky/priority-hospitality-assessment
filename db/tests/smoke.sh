#!/bin/sh
# F-03 acceptance check: the compose `db` service is up and the init script created the
# database and least-privilege roles (ADR 0018). Run after `docker compose up -d --wait db`.
# Uses the dev-only defaults unless the variables are set (e.g. from .env).
set -eu

MIGRATOR_PASSWORD="${BOOKING_MIGRATOR_PASSWORD:-dev-only-booking-migrator}"
APP_PASSWORD="${BOOKING_DB_PASSWORD:-dev-only-booking}"

# Connect over TCP inside the container so password (scram-sha-256) authentication is exercised.
as_role() { # role password database sql
  docker compose exec -T -e PGPASSWORD="$2" db \
    psql -h 127.0.0.1 -U "$1" -d "$3" -v ON_ERROR_STOP=1 --no-psqlrc -Atc "$4"
}

expect() { # description expected actual
  if [ "$2" = "$3" ]; then
    echo "ok   - $1"
  else
    echo "FAIL - $1: expected '$2', got '$3'" >&2
    exit 1
  fi
}

expect "server is PostgreSQL 18" "18" \
  "$(as_role booking_app "$APP_PASSWORD" booking "select current_setting('server_version_num')::int / 10000")"
expect "booking_app can connect to booking" "booking_app" \
  "$(as_role booking_app "$APP_PASSWORD" booking "select current_user")"
expect "database time zone is UTC (D-09)" "UTC" \
  "$(as_role booking_app "$APP_PASSWORD" booking "select current_setting('TimeZone')")"
expect "booking_app cannot create objects in public" "f" \
  "$(as_role booking_app "$APP_PASSWORD" booking "select has_schema_privilege('public', 'CREATE')")"
expect "booking_app is not privileged" "f|f|f" \
  "$(as_role booking_app "$APP_PASSWORD" booking "select rolsuper, rolcreatedb, rolcreaterole from pg_roles where rolname = current_user")"
expect "booking_app cannot create temporary tables" "f" \
  "$(as_role booking_app "$APP_PASSWORD" booking "select has_database_privilege('booking', 'TEMP')")"
expect "booking_migrator is not privileged" "f|f|f" \
  "$(as_role booking_migrator "$MIGRATOR_PASSWORD" booking "select rolsuper, rolcreatedb, rolcreaterole from pg_roles where rolname = current_user")"
expect "booking_migrator owns database booking and schema public" "booking_migrator|booking_migrator" \
  "$(as_role booking_migrator "$MIGRATOR_PASSWORD" booking "select pg_get_userbyid(d.datdba), pg_get_userbyid(n.nspowner) from pg_database d, pg_namespace n where d.datname = 'booking' and n.nspname = 'public'")"
expect "booking_migrator can run DDL" "1" \
  "$(as_role booking_migrator "$MIGRATOR_PASSWORD" booking "create table public.smoke_probe (id int); insert into public.smoke_probe values (1); select count(*) from public.smoke_probe" | tail -n 1)"
as_role booking_migrator "$MIGRATOR_PASSWORD" booking "drop table public.smoke_probe" > /dev/null

for other_db in postgres template1; do
  if as_role booking_app "$APP_PASSWORD" "$other_db" "select 1" > /dev/null 2>&1; then
    echo "FAIL - booking_app must not connect to database $other_db" >&2
    exit 1
  fi
  echo "ok   - booking_app cannot connect to database $other_db"
done

echo "db smoke test passed"

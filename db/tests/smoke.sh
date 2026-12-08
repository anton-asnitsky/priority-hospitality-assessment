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

# F-52: database `notification` (db/init/02-create-notification-database.sh), isolated from booking both ways.
NOTIFICATION_MIGRATOR_PASSWORD="${NOTIFICATION_MIGRATOR_PASSWORD:-dev-only-notification-migrator}"
NOTIFICATION_APP_PASSWORD="${NOTIFICATION_DB_PASSWORD:-dev-only-notification}"
expect "notification_migrator owns database notification and schema public" "notification_migrator|notification_migrator" \
  "$(as_role notification_migrator "$NOTIFICATION_MIGRATOR_PASSWORD" notification "select pg_get_userbyid(d.datdba), pg_get_userbyid(n.nspowner) from pg_database d, pg_namespace n where d.datname = 'notification' and n.nspname = 'public'")"
expect "notification_app is not privileged and cannot create objects" "f|f|f|f" \
  "$(as_role notification_app "$NOTIFICATION_APP_PASSWORD" notification "select rolsuper, rolcreatedb, rolcreaterole, has_schema_privilege('public', 'CREATE') from pg_roles where rolname = current_user")"
expect "database notification is UTC (D-09)" "UTC" \
  "$(as_role notification_app "$NOTIFICATION_APP_PASSWORD" notification "select current_setting('TimeZone')")"
for pair in "notification_app:$NOTIFICATION_APP_PASSWORD:booking" "notification_app:$NOTIFICATION_APP_PASSWORD:postgres" \
  "notification_migrator:$NOTIFICATION_MIGRATOR_PASSWORD:booking" "notification_migrator:$NOTIFICATION_MIGRATOR_PASSWORD:postgres" \
  "booking_app:$APP_PASSWORD:notification" "booking_migrator:$MIGRATOR_PASSWORD:notification"; do
  role=${pair%%:*}; rest=${pair#*:}; password=${rest%%:*}; other_db=${rest#*:}
  if as_role "$role" "$password" "$other_db" "select 1" > /dev/null 2>&1; then
    echo "FAIL - $role must not connect to database $other_db" >&2
    exit 1
  fi
  echo "ok   - $role cannot connect to database $other_db"
done

# F-53: database `pricing` (db/init/03-create-pricing-database.sh), isolated from the others both ways.
PRICING_MIGRATOR_PASSWORD="${PRICING_MIGRATOR_PASSWORD:-dev-only-pricing-migrator}"
PRICING_APP_PASSWORD="${PRICING_DB_PASSWORD:-dev-only-pricing}"
expect "pricing_migrator owns database pricing and schema public" "pricing_migrator|pricing_migrator" \
  "$(as_role pricing_migrator "$PRICING_MIGRATOR_PASSWORD" pricing "select pg_get_userbyid(d.datdba), pg_get_userbyid(n.nspowner) from pg_database d, pg_namespace n where d.datname = 'pricing' and n.nspname = 'public'")"
expect "pricing_app is not privileged and cannot create objects" "f|f|f|f" \
  "$(as_role pricing_app "$PRICING_APP_PASSWORD" pricing "select rolsuper, rolcreatedb, rolcreaterole, has_schema_privilege('public', 'CREATE') from pg_roles where rolname = current_user")"
expect "database pricing is UTC (D-09)" "UTC" \
  "$(as_role pricing_app "$PRICING_APP_PASSWORD" pricing "select current_setting('TimeZone')")"
for pair in "pricing_app:$PRICING_APP_PASSWORD:booking" "pricing_app:$PRICING_APP_PASSWORD:notification" \
  "pricing_app:$PRICING_APP_PASSWORD:postgres" "pricing_migrator:$PRICING_MIGRATOR_PASSWORD:booking" \
  "pricing_migrator:$PRICING_MIGRATOR_PASSWORD:postgres" "booking_app:$APP_PASSWORD:pricing" \
  "notification_app:$NOTIFICATION_APP_PASSWORD:pricing"; do
  role=${pair%%:*}; rest=${pair#*:}; password=${rest%%:*}; other_db=${rest#*:}
  if as_role "$role" "$password" "$other_db" "select 1" > /dev/null 2>&1; then
    echo "FAIL - $role must not connect to database $other_db" >&2
    exit 1
  fi
  echo "ok   - $role cannot connect to database $other_db"
done

# F-68: database `analytics` (db/init/04-create-analytics-database.sh), isolated from the others both ways.
ANALYTICS_MIGRATOR_PASSWORD="${ANALYTICS_MIGRATOR_PASSWORD:-dev-only-analytics-migrator}"
ANALYTICS_APP_PASSWORD="${ANALYTICS_DB_PASSWORD:-dev-only-analytics}"
expect "analytics_migrator owns database analytics and schema public" "analytics_migrator|analytics_migrator" \
  "$(as_role analytics_migrator "$ANALYTICS_MIGRATOR_PASSWORD" analytics "select pg_get_userbyid(d.datdba), pg_get_userbyid(n.nspowner) from pg_database d, pg_namespace n where d.datname = 'analytics' and n.nspname = 'public'")"
expect "analytics_app is not privileged and cannot create objects" "f|f|f|f" \
  "$(as_role analytics_app "$ANALYTICS_APP_PASSWORD" analytics "select rolsuper, rolcreatedb, rolcreaterole, has_schema_privilege('public', 'CREATE') from pg_roles where rolname = current_user")"
expect "database analytics is UTC (D-09)" "UTC" \
  "$(as_role analytics_app "$ANALYTICS_APP_PASSWORD" analytics "select current_setting('TimeZone')")"
for pair in "analytics_app:$ANALYTICS_APP_PASSWORD:booking" "analytics_app:$ANALYTICS_APP_PASSWORD:notification" \
  "analytics_app:$ANALYTICS_APP_PASSWORD:pricing" "analytics_app:$ANALYTICS_APP_PASSWORD:postgres" \
  "analytics_migrator:$ANALYTICS_MIGRATOR_PASSWORD:booking" "analytics_migrator:$ANALYTICS_MIGRATOR_PASSWORD:postgres" \
  "booking_app:$APP_PASSWORD:analytics" "notification_app:$NOTIFICATION_APP_PASSWORD:analytics" \
  "pricing_app:$PRICING_APP_PASSWORD:analytics"; do
  role=${pair%%:*}; rest=${pair#*:}; password=${rest%%:*}; other_db=${rest#*:}
  if as_role "$role" "$password" "$other_db" "select 1" > /dev/null 2>&1; then
    echo "FAIL - $role must not connect to database $other_db" >&2
    exit 1
  fi
  echo "ok   - $role cannot connect to database $other_db"
done

echo "db smoke test passed"

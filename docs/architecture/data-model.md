# Data model notes

The schema itself is described in [services.md](services.md) section 5 and lives in the EF Core
migrations under `src/Booking.Infrastructure/Persistence/Migrations`. This page records the
database routines and their verified plans ([ADR 0018](adr/0018-database-access-via-routines.md) rule 2),
and the idempotent SQL script generated from the migrations (F-34).

## `public.available_rooms(p_hotel_id integer, p_check_in date, p_check_out date)` (F-12)

Returns the `Rooms` rows of the hotel with `Status = 'Active'` and no booking with `Status <> 'Cancelled'`
whose `[CheckIn, CheckOut)` overlaps `[p_check_in, p_check_out)`. A booking that ends on `p_check_in`
does not block (A-04).

- `LANGUAGE sql STABLE SECURITY INVOKER`, no `SET` clause, single `SELECT`: PostgreSQL inlines it into
  the caller's query, so the API's `ORDER BY "RoomNumber"` is part of one plan.
- The overlap test repeats the exclusion constraint `EX_Bookings_Room_NoOverlap` exactly:
  `daterange("CheckIn", "CheckOut", '[)') && ...` and `"Status" <> 'Cancelled'` (its partial-index
  predicate). Any change to that constraint must change this function in the same migration.
- `EXECUTE` is revoked from `PUBLIC` and granted to `booking_app` only (`GrantMatrixTests`).
- Called from `AvailabilityQuery` with `FromSql` (parameterised). The API validates the dates; the
  function also requires `p_check_in < p_check_out`, so equal, inverted or NULL dates return no rows
  (not every room, and no `daterange` error).
- Operators resolve through the caller's `search_path` (`pg_catalog` first; `booking_app` has no
  `CREATE` anywhere). A `SET search_path` clause would stop inlining, so the function has none.
- Follow-up: record `EXPLAIN (GENERIC_PLAN)` once Npgsql auto-prepare is switched on (ADR 0018).

### Plan (PostgreSQL 18.7, 12 rooms, 3,000 bookings, `EXPLAIN (ANALYZE, BUFFERS, COSTS OFF)`, 2026-12-07)

```
Sort  Sort Key: r."RoomNumber"
  ->  Hash Right Anti Join  Hash Cond: (b."RoomId" = r."Id")
        ->  Bitmap Heap Scan on "Bookings" b
              Recheck Cond: (daterange("CheckIn", "CheckOut", '[)') && '[2027-06-10,2027-06-13)'::daterange)
                            AND ("Status" <> 'Cancelled')
              ->  Bitmap Index Scan on "EX_Bookings_Room_NoOverlap"
                    Index Cond: (daterange("CheckIn", "CheckOut", '[)') && '[2027-06-10,2027-06-13)'::daterange)
        ->  Hash  ->  Seq Scan on "Rooms" r  Filter: ("HotelId" = 1) AND ("Status" = 'Active')
Execution Time: 0.192 ms (shared hit=14)
```

No `Function Scan` node: the function is inlined. Bookings are found through the exclusion
constraint's GiST index; `Rooms` (12 rows) is a sequential scan, which is the right choice at
this size. Re-check the plan when M7 adds hotels or rooms reach the thousands.

## Idempotent SQL script `db/scripts/booking.sql` (F-34)

`db/scripts/booking.sql` holds every Booking migration as plain SQL, so a DBA can review and apply
the schema without the .NET SDK. It is generated, never edited by hand:

```bash
dotnet build -c Release && dotnet tool restore
sh db/generate-script.sh            # regenerate after adding a migration, and commit the result
```

The script is `dotnet ef migrations script --idempotent` with the UTF-8 BOM and CRs removed.
Each migration's statements run inside a `DO` block, guarded by its `__EFMigrationsHistory` row,
so the script applies only what a database is missing. Apply it as the DDL owner, never as
`booking_app`:

```bash
docker compose up -d --wait db
docker compose exec -T -e PGPASSWORD=dev-only-booking-migrator db \
  psql -h 127.0.0.1 -U booking_migrator -d booking -v ON_ERROR_STOP=1 --no-psqlrc -q < db/scripts/booking.sql
```

The script is checked in four ways:

| Check | Where |
|-------|-------|
| The committed script matches the migrations (a new migration without a regenerated script fails) | CI `backend`: `sh db/generate-script.sh --check` |
| Applying it twice to the compose database succeeds, and the seed has 12 rooms | CI `db` job |
| It builds the same database as EF Core's migrator: columns, constraints, indexes, routines, triggers, extensions, the ACLs of schemas, tables, sequences and routines, and the history rows | `SqlScriptTests.Script_builds_the_same_schema_as_the_migrations` |
| Applying it again changes nothing, EF Core then has no pending migration, and `booking_app` can read the seed | `SqlScriptTests` (the other three tests) |

One difference is expected. The script indents every statement in a `DO` block by four spaces,
including dollar-quoted routine bodies, so `pg_get_functiondef` shows that extra indentation.
The routines behave the same, and the schema test compares routine bodies without leading
whitespace.

Never edit a merged migration. A change is a new migration plus a regenerated script, and it
needs DBA review (project rule).

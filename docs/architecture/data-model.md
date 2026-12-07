# Data model notes

The schema itself is described in [services.md](services.md) section 5 and lives in the EF Core
migrations under `src/Booking.Infrastructure/Persistence/Migrations`. This page records the
database routines and their verified plans ([ADR 0018](adr/0018-database-access-via-routines.md) rule 2).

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

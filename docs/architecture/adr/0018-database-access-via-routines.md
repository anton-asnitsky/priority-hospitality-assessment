# ADR 0018 - Database access via stored procedures and functions

- **Status:** Accepted (G2, 2026-12-06) - D-17: Anton approved the recommendation (EF Core + tested grant matrix + `available_rooms` (M1) and `outbox_claim` (M5) routines, Npgsql auto-prepare, compiled queries); full sealing not adopted
- **Date:** 2026-12-06
- **Deciders:** Anton (final word - human direction); `arch-architecture-lead` (approver); `dba-tech-leader` (author); `arch-security-architect`, `dev-tech-leader`, `arch-software-architect` (consulted)
- **Decision driver:** human direction - Anton, 2026-12-06: *"Database: Consider to seal all data access usage via stored procedures/functions if this complies with EF Core."*
- **Traces:** R-02, R-11..R-14, S-04; B-21, B-22; F-10, F-12, F-13, F-14, F-18, F-34, F-52, F-54 - threat model T-16, T-31, T-32, T-52

## Context and problem statement

Today the Booking service reaches PostgreSQL through EF Core 10 LINQ and
`SaveChanges` under the runtime role `booking_app` (DML on its own tables), with
DDL only through `booking_migrator` in the one-shot `migrate` container
([`../services.md`](../services.md) section 4). Anton asked us to consider
**sealing all data access behind PostgreSQL routines** (procedures and
functions), so that the runtime role holds `EXECUTE` and nothing else.

The question has two parts: (1) does EF Core 10 with the Npgsql provider support
it without giving up what other ADRs depend on - the exclusion constraint and
`xmin` token ([ADR 0005](0005-double-booking-prevention.md)), the SaveChanges
interceptor that writes `AuditLog`, and from M5 the event store and outbox in the
same transaction ([ADR 0007](0007-event-sourced-audit-and-cqrs.md),
[ADR 0006](0006-async-messaging-with-outbox.md)); (2) is it worth it for this
product and the 5-hour mandatory budget.

## Decision drivers

- **Human direction** (above) - evaluated seriously, answered honestly
- Least privilege for the runtime role and blast radius of stolen API credentials (T-31)
- SQL injection resistance (T-16)
- Double-booking correctness stays a database guarantee (ADR 0005)
- R-14 / ADR 0007: audit, event store, read models, outbox and idempotency rows commit in **one** transaction
- Clean Architecture: aggregates and change tracking in Domain/Application, persistence detail in Infrastructure only ([ADR 0003](0003-clean-architecture-in-services.md))
- Migration discipline: migrations committed, never edited after merge; `db/scripts/booking.sql` idempotent and generated from them (F-34)
- Testability on real PostgreSQL (Testcontainers; InMemory prohibited)
- Developer velocity: M1 has ~2 h, F-10 is sized 0.5 h (roadmap "Hours 2-3")
- Reviewer perception: idiomatic .NET/EF Core, with visible database judgement

## What EF Core 10 and Npgsql actually support (verified 2026-12-06)

| Capability | EF Core 10 | Npgsql EF Core provider (PostgreSQL 18) | Consequence here |
|------------|-----------|------------------------------------------|------------------|
| Map `SaveChanges` inserts / updates / deletes to routines | `InsertUsingStoredProcedure`, `UpdateUsingStoredProcedure`, `DeleteUsingStoredProcedure` since EF7, in `Microsoft.EntityFrameworkCore.Relational` 7.0-11.0 [1][2]. Per type and per operation; change tracking, interceptors and the `SaveChanges` transaction are unchanged. Microsoft: *"Support for stored procedure mapping does not imply that stored procedures are recommended"* [2] | Supported since Npgsql EF 7.0; **PostgreSQL 14+ required for output parameters** [3] | Works; aggregates and the audit interceptor stay as they are |
| Returning generated values | Output parameters, result columns, or a rows-affected return value [2] | **Output parameters only**: result columns and return values raise `StoredProcedureResultColumnsNotSupported` / `StoredProcedureReturnValueNotSupported` ("PostgreSQL stored procedures do not support result columns / return values; use output parameters instead") [4] | Every procedure returns ids, `xmin` and row counts via `INOUT` parameters |
| Optimistic concurrency | Routine must filter on the original token and report rows affected; EF compares and throws `DbUpdateConcurrencyException` [2] (`HasOriginalValueParameter`, `HasRowsAffectedParameter`) | `xmin` as `uint` concurrency token [5]; the procedure must `RETURNING xmin INTO` an `INOUT` parameter and `GET DIAGNOSTICS ... ROW_COUNT` into the rows-affected output | Feasible, hand-written per entity; not exercised by Npgsql docs - spike needed |
| Parameter binding | Positional only; parameters must be declared in the routine's order [2] | `CALL proc(...)` | Signature drift between C# config and SQL is a runtime error, caught only by integration tests |
| Exclusion violation inside a routine | - | `23P01` propagates as `PostgresException` inside `DbUpdateException` unless the routine catches it | ADR 0005 mapping unchanged, **if routines do not swallow errors** |
| Query via set-returning function (SRF) | `FromSql($"SELECT * FROM f({p})")` parameterises interpolations and is **composable** over table-valued functions; must return all entity columns; entities are tracked [6] | Same SQL; `SELECT ... FROM f(...)` | Reads through SRFs work, including loading an aggregate for update |
| Function mapping | `HasDbFunction` on an `IQueryable<T>`-returning method maps a table-valued function, composable in LINQ [7] | Relational feature, rendered as `FROM "f"(...)` | Optional typed alternative to `FromSql` |
| `Include` / navigation over an SRF | Composes SQL joins to the **underlying tables** | - | Fails with `permission denied` if tables are not granted (option 1) |
| Several routine calls in one transaction | `SaveChanges` batches all commands in one transaction; explicit `BeginTransactionAsync` for multi-step use cases [8] | Functions and `CALL` run in the caller's transaction; a procedure called inside a transaction block **cannot COMMIT** [9] | Same-transaction rule holds; routines must never contain transaction control |
| Routine DDL in migrations | `migrationBuilder.Sql(...)` is the extension point [10]; EF does **not** generate routines from the mapping | `dotnet ef migrations script --idempotent` wraps each migration in a guarded `DO` block; routine bodies need their own dollar-quote tag (`$fn$`) - to be proven in the F-10 spike | Routines are hand-versioned SQL inside migrations |
| Inlining / plans | - | A SQL SRF is inlined into the caller's plan only if `LANGUAGE sql`, `STABLE`/`IMMUTABLE`, **not `SECURITY DEFINER`, no `SET` clauses**, single `SELECT` [11] | A sealed (definer, pinned `search_path`) read function is an optimisation fence: filters, paging and sorting composed on top cannot be pushed down |
| `SECURITY DEFINER` safety | - | PostgreSQL: pin `search_path` to trusted schemas with `pg_temp` last; `EXECUTE` is granted to `PUBLIC` by default - revoke and grant in one transaction [12] | Every definer routine is a privilege-escalation surface to review |
| Tests | Testcontainers `PostgreSqlBuilder` runs the real image [13] | Same migrations as production | Routines testable; only by integration tests |

## Considered options

1. **Sealed: all reads and writes via routines.** `booking_app` has no table
   grants, `EXECUTE` only; routines are `SECURITY DEFINER` owned by a non-login
   role, `search_path` pinned. EF Core SP mapping for every entity (incl.
   `AuditLog`, later `BookingEvents`, `OutboxMessage`, read models,
   `IdempotencyKeys`); every query through `FromSql` / `HasDbFunction` over SRFs.
2. **Hybrid:** writes through EF Core SP mapping (or command routines); reads of
   read models via SRFs; simple lookups via LINQ on granted tables.
3. **EF Core LINQ + `SaveChanges` for everything, least-privilege grants per
   table** (status quo).
4. **Targeted routines on the critical paths** (create/change booking,
   outbox claim, availability), LINQ elsewhere.

| Option | Pros | Cons |
|--------|------|------|
| 1 Sealed | Strongest blast-radius limit: stolen `booking_app` credentials can only call the published routines (no `SELECT * FROM "Guests"`); "database as an API" is reviewable in one place | **No injection gain**: EF Core already parameterises, and a routine with dynamic SQL can still be injected; every routine is `SECURITY DEFINER`, so the risk moves into routine code (search_path, owner rights, `PUBLIC` execute); `Include`/navigations break; definer SRFs are not inlined, so composed filters/paging cannot use the plan the DBA verified; ~25-35 routines by M5 (I/U/D x 8 tables + queries + read-model projections), positional signatures kept in sync by hand; business rules start leaking into PL/pgSQL; **~+1.5-2.5 h in M1** (~30-50 % of the mandatory budget) and more in M5; reviewers of a .NET/EF Core assessment may read it as fighting the ORM |
| 2 Hybrid | Writes sealed (no direct `INSERT/UPDATE` on `Bookings`, `Guests`) while LINQ stays for reads; aggregates and interceptor unchanged; reversible per entity (Infrastructure-only) | Still needs I/U/D procedures with `INOUT` `xmin` and rows-affected per written entity, including `AuditLog` and every M5 table written in the same transaction (event store, outbox, idempotency, read models) or the seal has holes; `SELECT` stays granted, so PII read exposure is unchanged - the main attack (data theft) is not addressed; ~+1-1.5 h in M1 |
| 3 LINQ + grants | Fastest; idiomatic; full LINQ, `Include`, compiled queries; interceptor-based audit/outbox is trivial; injection controlled by EF parameterisation + banned raw-SQL APIs; `UPDATE`/`DELETE` already revoked where it matters (audit, event store, T-32) | Stolen runtime credentials can read every owned table (incl. `Guests` PII) and update `Bookings`; the availability SQL lives in C# where the DBA reviews it via logs/`EXPLAIN` rather than as a database object |
| 4 Targeted routines | Routines where SQL is the right tool: set-based availability (plan owned and verified by the DBA), outbox claim with `FOR UPDATE SKIP LOCKED`; cheap | As proposed, "create/change booking" via a routine **adds nothing to correctness** (the exclusion constraint already guards every writer) but duplicates domain rules (stay validation, price, status transitions) in PL/pgSQL and splits the aggregate; it would also force the audit/event/outbox inserts of that transaction into routines or raw SQL |

## Decision outcome

**Chosen (approved by Anton at G2, 2026-12-06 - D-17): option 3 as the baseline,
hardened, plus option 4 limited to read-side and infrastructure routines - not
"all via routines".** Option 2 is
documented as a ready, Infrastructure-only upgrade path with explicit triggers.

Rationale in one line: the guarantees that matter (no double booking, append-only
audit, same-transaction outbox) are already enforced **declaratively** by
PostgreSQL constraints, grants and triggers; sealing everything in routines would
spend a third or more of the mandatory budget, move risk into `SECURITY DEFINER`
code and fight EF Core, while its one real benefit - limiting what stolen runtime
credentials can read - is better bought later with column grants or a hybrid
seal on the PII tables if a trigger occurs.

### Rules

| # | Rule | Milestone |
|---|------|-----------|
| 1 | Aggregates are loaded with LINQ and persisted with `SaveChanges` (change tracking, `xmin`, SaveChanges interceptor for `AuditLog` -> event store, outbox, read models in one transaction). No business rules in PL/pgSQL; the database holds **declarative integrity** only (constraints, exclusion, checks, append-only triggers) | M1 |
| 2 | **Availability** is a database function owned by the DBA: `public.available_rooms(p_hotel_id int, p_check_in date, p_check_out date) RETURNS SETOF "Rooms"` (or a keyless result type), `LANGUAGE sql STABLE`, not `STRICT`, **`SECURITY INVOKER`, no `SET` clause** so PostgreSQL can inline it and compose filters/paging; `NOT EXISTS` over `daterange(...) &&` so the exclusion constraint's GiST index serves it. Called from the `IAvailabilityQuery` adapter via `FromSql` (or `HasDbFunction`). Plan verified with `EXPLAIN (ANALYZE, BUFFERS)` in F-12 and recorded in `docs/architecture/data-model.md` | M1 (F-10 / F-12, ~15 min) |
| 3 | **Outbox claim** is a function `public.outbox_claim(p_batch int)` wrapping ADR 0006's `SELECT ... FOR UPDATE SKIP LOCKED` statement, `SECURITY INVOKER`, called inside the relay's transaction; same pattern for inbox purge and idempotency-key expiry | M5 (F-52) |
| 4 | Create / change / cancel booking stay EF Core writes; `23P01` -> 409 and `xmin` -> 409 exactly as in ADR 0005. No booking-write routine | M1 |
| 5 | Raw SQL only via parameterising APIs (`FromSql`, `SqlQuery`, `ExecuteSql` with interpolation) or `migrationBuilder.Sql` in migrations. `FromSqlRaw` / `ExecuteSqlRaw` / `SqlQueryRaw` are banned (BannedApiAnalyzers, warnings as errors); PL/pgSQL never builds SQL by concatenation (`EXECUTE format('%I', ...) ... USING` if dynamic SQL is ever unavoidable) | M1 |
| 6 | Routines default to `SECURITY INVOKER`. `SECURITY DEFINER` requires a review by `dba-tech-leader` + `arch-security-architect` and must: be owned by a dedicated `NOLOGIN` role with only the DML it needs (never `booking_migrator`, never a superuser), `SET search_path = pg_catalog, public, pg_temp` (PostgreSQL 15+ already denies `CREATE` on `public` to `PUBLIC`; keep it that way), `REVOKE ALL ... FROM PUBLIC` and `GRANT EXECUTE` in the same migration | Always |
| 7 | Routine DDL lives in EF Core migrations via `migrationBuilder.Sql`: each change is a **new** migration carrying the **full** `CREATE OR REPLACE` text as a string constant (never read from a mutable file, or the old migration would change); signature or return-type changes are `DROP FUNCTION <old signature>` + `CREATE`; `Down()` restores the previous body; bodies use a `$fn$` dollar-quote tag. CI applies `db/scripts/booking.sql` twice to an empty database to prove idempotency | M1 |
| 8 | Integration tests run the API with **`booking_app` credentials**, not the container superuser, so a missing grant or `EXECUTE` fails CI; a grant test asserts the matrix below (e.g. `has_table_privilege('booking_app', '"AuditLog"', 'UPDATE') = false`) | M1 |

### Role and grant model (follows from the decision)

| Role | Login | Owns | Privileges |
|------|-------|------|-----------|
| `booking_migrator` | yes, `migrate` container / CI only | schemas `public` (of database `booking`) and `read`, all tables, functions, triggers | DDL; runs migrations; never used by the API |
| `booking_app` | yes, booking-api | nothing | `CONNECT` on `booking`; `USAGE` on `public`, `read`, `extensions`; no `CREATE`, `TRUNCATE`, `REFERENCES`, `TRIGGER` anywhere; table grants below; `EXECUTE` only on the listed own routines |
| `booking_routines` (only if a `SECURITY DEFINER` routine is ever approved) | no | definer routines | exactly the DML those routines need |

| Object | `booking_app` grant | Milestone |
|--------|---------------------|-----------|
| `Rooms` | `SELECT` (inventory is seeded by migrations; widen only with a room-management feature) | M1 |
| `Guests` | `SELECT, INSERT, UPDATE` (erasure anonymises, ADR 0015) - no `DELETE` | M1 |
| `Bookings` | `SELECT, INSERT, UPDATE` - no `DELETE` (cancel is a status) | M1 |
| `AuditLog`, `BookingEvents` | `SELECT, INSERT` + `USAGE` on identity sequences; trigger rejects `UPDATE`/`DELETE` (T-32) | M1 / M5 |
| `OutboxMessage` | `SELECT, INSERT, UPDATE` (publish marks, attempts); purge of published rows via a migrator-owned job or `DELETE` granted only on this table | M5 |
| `ProcessedMessage`, `IdempotencyKeys` | `SELECT, INSERT, DELETE` (TTL purge) | M5 |
| `read.*` projections (F-55) | Narrower than planned: `read.GuestBookingHistory` `SELECT, INSERT, UPDATE` (history is never deleted); `read.RoomNightOccupancy` `SELECT, INSERT, DELETE` (nights are replaced, never updated); `USAGE` on schema `read`, no `CREATE`. Rebuilds run as `booking_migrator` (ADR 0007) | M5 |
| `Hotels`, `GuestPreferences` | `SELECT` / `SELECT, INSERT, UPDATE, DELETE` | M7 |
| Own routines | In the migration that creates each one: `REVOKE ALL ON FUNCTION <signature> FROM PUBLIC` + `GRANT EXECUTE ... TO booking_app` - `available_rooms` (M1), `outbox_claim` and purge functions (M5). `btree_gist` is installed in its own schema `extensions` so revokes and default privileges on `public` never touch extension functions | M1 / M5 |

Roles are cluster-wide and created by the compose init script (passwords from
`.env`); grants on database objects are applied by migrations so they are
versioned with the objects they protect.

### Upgrade path to option 2 (not planned; Infrastructure-only)

Because persistence is behind repositories and EF configurations (ADR 0003),
sealing writes later changes no Domain or Application code: add
`Insert/UpdateUsingStoredProcedure` to the `IEntityTypeConfiguration<T>` of
`Guests` and `Bookings` (procedures with `INOUT` id/`xmin` and a rows-affected
output), add procedures for every entity written in the same transaction, then
`REVOKE INSERT, UPDATE` on those tables. To also limit **reads** of PII, prefer
column-level `SELECT` grants on `Guests` or a definer lookup function over
sealing all reads. **Triggers to revisit:** a second writer to the Booking
database (staff tool, import, another team), a compliance requirement for
procedure-only access, or a hosted environment with real PII. Estimated cost at
that point: ~0.5 h per written entity incl. tests.

### Performance and testability (follow-up to Anton's review, 2026-12-06)

Anton asked whether the analysis accounts for precompiled execution plans of
routines versus "inline" EF Core SQL, and for testability.

**Plan caching on PostgreSQL works differently from the SQL Server folklore.**

| Claim | PostgreSQL 18 + Npgsql reality |
|-------|--------------------------------|
| "Routines are compiled once, with a ready plan" | PostgreSQL has **no shared, server-wide plan cache**. PL/pgSQL caches the plans of its statements **per session (connection)**, on the first call in that session. SQL-language functions are either inlined into the calling query (then planned with it, like any query) or planned per session; PostgreSQL 18 improved their plan caching. |
| "EF Core queries are compiled and planned on every run" | EF Core caches the **LINQ-to-SQL translation** after the first execution (query cache keyed by the expression tree); hot paths can use `EF.CompileAsyncQuery` to skip even the cache lookup. The SQL is **parameterised**, so the text is stable. |
| Server-side plan reuse for EF SQL | Npgsql **prepared statements are persistent per physical connection** and survive pool reuse. **Automatic preparation** (`Max Auto Prepare`, `Auto Prepare Min Usages`, default 5) prepares frequently executed statements with no code change - the same per-connection plan reuse a PL/pgSQL routine gets. It is **off by default**, so we turn it on. |
| Generic plans | Both prepared statements and routine statements switch to a generic plan after 5 executions when it is not more expensive (`plan_cache_mode`). The risk of a poor generic plan (parameter-sensitive queries) is the **same** for both, and is handled the same way. |

For our workload the planning cost is small compared with execution: the
critical query (availability) is a GiST-indexed range lookup over a handful of
rooms. The availability function is `LANGUAGE sql STABLE SECURITY INVOKER`
precisely so it can be **inlined** and use the GiST index; a `SECURITY DEFINER`
or PL/pgSQL version would block inlining and can be *slower*.

**Decision additions (performance):**
1. Enable Npgsql automatic preparation in every runtime connection string
   (`Max Auto Prepare=50;Auto Prepare Min Usages=3`), verified in the F-10 spike
   with EF Core (Npgsql calls it "somewhat experimental"; fallback: off, no
   functional impact).
2. Use `EF.CompileAsyncQuery` for the hot read paths (availability, booking by
   id, guest history) where it keeps the code readable.
3. Measure, don't assume: k6 scenarios (F-63) record p95 with and without
   auto-prepare, and `pg_stat_statements` (`plan_time` vs `exec_time`) is enabled
   in the compose database. If planning time proves material on a path, that
   path moves to a routine - the decision is evidence-based, per query.

**Testability.**

| Concern | EF Core + targeted routines (chosen) | All access via routines |
|---------|--------------------------------------|-------------------------|
| Business rules | In C# domain/application code: fast xUnit tests, no database, counted by coverlet toward the 80 % target | Partly in PL/pgSQL: every rule needs a database to test; invisible to .NET coverage |
| Data access | Repository + integration tests on real PostgreSQL (Testcontainers), as already mandated | Same, plus a test per routine path, error code and grant |
| Routine tests | Only `available_rooms` and `outbox_claim`: integration tests (and optionally pgTAP) | pgTAP or integration tests for every routine; a second test toolchain and language |
| Refactoring safety | Compiler + typed LINQ catch schema drift at build time | Signature drift between C# and SQL surfaces only at run time |
| Security tests | Integration tests run as `booking_app` prove the grant matrix | Same, as EXECUTE grants |

Testability therefore also favours keeping rules in C# and routines narrow.

Sources: [PostgreSQL 18 release notes - improved SQL-language function plan caching](https://www.postgresql.org/docs/current/release-18.html), [PL/pgSQL plan caching](https://www.postgresql.org/docs/current/plpgsql-implementation.html#PLPGSQL-PLAN-CACHING), [PREPARE and generic plans / plan_cache_mode](https://www.postgresql.org/docs/current/sql-prepare.html), [Npgsql prepared statements and automatic preparation](https://npgsql.org/doc/prepare.html), [EF Core compiled queries and query caching](https://learn.microsoft.com/ef/core/performance/advanced-performance-topics#compiled-queries).

### Consequences

- Good: ADR 0005, 0006 and 0007 are unchanged - correctness and the
  same-transaction rule stay declarative and EF-native; M1 cost is one SQL
  function (~15 min) plus a grant test.
- Good: the availability query becomes a DBA-owned, plan-verified database object
  that still composes with LINQ (inlinable `SECURITY INVOKER` SQL function).
- Good: injection controls are explicit (banned raw APIs, no concatenated dynamic
  SQL) and the runtime role's grants are tested, not just documented.
- Bad: Anton's "seal everything" is **not** adopted (Anton agreed at G2); stolen `booking_app`
  credentials can still read owned tables incl. `Guests` (residual risk, local
  demo with fake PII; covered by T-31 and the upgrade triggers).
- Bad: the availability SQL moves out of C# into a migration; changing it needs a
  new migration, not a code edit.
- Neutral: if option 2 is ever triggered (upgrade path above), the mapping is supported by EF
  Core 10 + Npgsql; a spike must first prove `INOUT xmin` +
  rows-affected on `UpdateUsingStoredProcedure`, `23P01` propagation and
  idempotent-script generation with routine bodies, and M1 must be re-planned
  (+1-2.5 h).

## Links

- [ADR 0002](0002-postgresql-as-database.md), [ADR 0003](0003-clean-architecture-in-services.md), [ADR 0005](0005-double-booking-prevention.md), [ADR 0006](0006-async-messaging-with-outbox.md), [ADR 0007](0007-event-sourced-audit-and-cqrs.md), [ADR 0015](0015-gdpr-erasure-with-event-sourcing.md), [ADR 0017](0017-public-identifiers-uuidv7.md)
- [`../services.md`](../services.md) sections 4, 5; [threat model](../../security/threat-model.md) T-16, T-31, T-32, T-52
- Sources (checked 2026-12-06):
  1. [`InsertUsingStoredProcedure` API - Microsoft.EntityFrameworkCore.Relational 7.0-11.0](https://learn.microsoft.com/en-us/dotnet/api/microsoft.entityframeworkcore.relationalentitytypebuilderextensions.insertusingstoredprocedure)
  2. [What's new in EF Core 7.0 - Stored procedure mapping](https://learn.microsoft.com/ef/core/what-is-new/ef-core-7.0/whatsnew) (returning values, optimistic concurrency, positional parameters)
  3. [Npgsql EF Core 7.0 release notes](https://npgsql.org/efcore/release-notes/7.0.html) ("PostgreSQL support has been added for stored procedure mapping ... PostgreSQL 14 or above is required ... (for output parameters)")
  4. [Npgsql EF Core `NpgsqlStrings`](https://www.npgsql.org/efcore/api/Npgsql.EntityFrameworkCore.PostgreSQL.Internal.NpgsqlStrings.html) (`StoredProcedureResultColumnsNotSupported`, `StoredProcedureReturnValueNotSupported`)
  5. [Npgsql EF Core - concurrency tokens (`xmin`)](https://www.npgsql.org/efcore/modeling/concurrency.html)
  6. [EF Core - SQL queries (`FromSql`, composition, limitations)](https://learn.microsoft.com/en-us/ef/core/querying/sql-queries)
  7. [EF Core - user-defined function mapping (table-valued functions)](https://learn.microsoft.com/ef/core/querying/user-defined-function-mapping)
  8. [EF Core - transactions](https://learn.microsoft.com/en-us/ef/core/saving/transactions)
  9. [PostgreSQL - PL/pgSQL transaction management](https://www.postgresql.org/docs/current/plpgsql-transactions.html)
  10. [EF Core - custom migration operations (`MigrationBuilder.Sql`)](https://learn.microsoft.com/ef/core/managing-schemas/migrations/operations)
  11. [PostgreSQL wiki - inlining of SQL functions](https://wiki.postgresql.org/wiki/Inlining_of_SQL_functions)
  12. [PostgreSQL - `CREATE FUNCTION`, "Writing SECURITY DEFINER Functions Safely"](https://www.postgresql.org/docs/current/sql-createfunction.html)
  13. [Testcontainers for .NET - PostgreSQL module](https://dotnet.testcontainers.org/modules/postgres)

# ADR 0002 - PostgreSQL 18 as the database

- **Status:** Accepted (intent capture, 2026-12-06) - recorded as `DECIDED` in `aidlc/spaces/default/memory/project.md`
- **Date:** 2026-12-06
- **Deciders:** Anton (decided at intent capture); `arch-architecture-lead` (record author); `dba-tech-leader` (consulted)
- **Traces:** R-02, R-11..R-14, A-04, S-04, S-08; B-01, B-21, B-22; F-03, F-10, F-34

## Context and problem statement

R-02 requires Entity Framework with **SQL Server or PostgreSQL**. The core
business rule is that a room can never be booked for overlapping nights (A-04,
vision principle "Correct first"), under concurrency and with several API
replicas. The stack must run from a clean clone with `docker compose up` on any
reviewer machine, in CI (Testcontainers) and, as a reference, in a managed cloud.

## Decision drivers

- Enforce "no overlapping stays per room" declaratively in the database
- Free, small, cross-platform container (including ARM laptops) and fast Testcontainers startup
- First-class EF Core 10 provider
- Room for later bonuses without a new data store: event store (B-21), read models (B-22), JSON payloads
- Managed equivalents on AWS and Azure

## Considered options

| Option | Pros | Cons |
|--------|------|------|
| **PostgreSQL 18** (Npgsql EF Core provider) | `daterange` + `EXCLUDE USING gist` make overlap impossible in one constraint ([ADR 0005](0005-double-booking-prevention.md)); `jsonb` for events and audit changes; native `uuidv7()` ([ADR 0017](0017-public-identifiers-uuidv7.md)); small official image for amd64/arm64; RDS / Azure Flexible Server | No exclusion constraints in other engines, so the invariant is engine-specific; Npgsql-specific mapping (`xmin`, `23P01`) |
| SQL Server 2022 / 2025 (EF Core SqlServer) | Mature EF provider; familiar in .NET shops; `rowversion` | No range types or exclusion constraints: overlap needs serializable transactions, locking hints or a room-night table; large container, x64-only image (no native ARM); Developer edition licence terms for anything beyond development |
| SQLite | Zero setup | Not allowed by R-02; weak concurrency; not a production story |

## Decision outcome

**Chosen: PostgreSQL 18**, run as `postgres:18-alpine` in compose, Testcontainers in
CI, RDS for PostgreSQL in the reference cloud design.

- The double-booking invariant is an **exclusion constraint** on
  `(RoomId, daterange(CheckIn, CheckOut, '[)'))` for non-cancelled bookings -
  details and rejected alternatives in [ADR 0005](0005-double-booking-prevention.md).
- One server, **one database and one runtime role per service**, plus a separate
  DDL owner used only by the one-shot `migrate` container
  ([`../services.md`](../services.md) section 4, [ADR 0011](0011-deployment-topology-and-cloud-target.md)).
- EF Core migrations are committed and never edited after merge; an idempotent
  SQL script `db/scripts/booking.sql` is generated from them (F-34).
- The EF Core InMemory provider is prohibited for tests: it cannot enforce the constraint.

### Consequences

- Good: correctness under any concurrency is a database guarantee, provable with a
  parallel-requests integration test on real PostgreSQL.
- Good: event store, read models and JSON audit changes live in the same engine; no
  extra data store until Redis (cache) in M5.
- Bad: the overlap invariant is PostgreSQL-specific. Exit path to SQL Server: a
  room-night table with a unique key, or pessimistic locking (ADR 0005 options 6 / 4).
- Neutral: everything else goes through EF Core, so most code is provider-agnostic.

## Links

- [ADR 0005](0005-double-booking-prevention.md), [ADR 0007](0007-event-sourced-audit-and-cqrs.md), [ADR 0011](0011-deployment-topology-and-cloud-target.md), [ADR 0017](0017-public-identifiers-uuidv7.md), [ADR 0018](0018-database-access-via-routines.md)
- Technical environment: `aidlc/spaces/default/knowledge/aidlc-shared/technical-environment.md`
- PostgreSQL docs: range types, exclusion constraints, `btree_gist`

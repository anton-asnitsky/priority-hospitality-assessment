# ADR 0017 - Public identifiers: UUIDv7 for bookings and guests

- **Status:** Accepted (G2, 2026-12-06) - D-03 approved by Anton; 403 for foreign resources kept (D-04)
- **Date:** 2026-12-06
- **Deciders:** `arch-architecture-lead` (author, approver), `arch-security-architect`, `arch-software-architect`, `dba-tech-leader` (consulted); Anton at G2 (changes the API contract)
- **Traces:** R-07..R-13, A-01; B-16, B-17; F-10, F-11, F-14, F-16, F-62 - threat model T-11, RR-06

## Context and problem statement

R-11..R-13 mandate an `Id` column on `Rooms`, `Guests` and `Bookings` but not
its type. F-14/F-16 return **403** (not 404) when a guest asks for another
guest's booking or history, which tells the caller that the id exists (RR-06).
With sequential integers (`/api/bookings/124`, `/api/guests/2/bookings`) that
turns every 403 into an enumeration oracle. [ADR 0014](0014-identity-and-access.md)
already models `sub` and `guest_id` as UUIDs. The software architect's ER model
and OpenAPI draft used integers. One rule must hold across schema, API, events and tokens.

## Decision drivers

- Ids that appear in URLs and tokens must not be guessable (OWASP API1 defence in depth; authorisation stays the real control)
- R-11..R-13 kept literally: the column is still called `Id`
- One id per entity: no mapping layer between an internal and a public key
- Index locality and insert performance in PostgreSQL
- Domain can create the id before saving (event stream id, `Location` header, outbox)

## Considered options

| Option | Pros | Cons |
|--------|------|------|
| **A. `Id uuid` holding UUIDv7 for `Guests` and `Bookings`; integer ids for reference data (`Rooms`, `Hotels`)** | One key; not enumerable (74 random bits); time-ordered, so B-tree inserts stay append-like; generated in the domain (`Guid.CreateVersion7()`, .NET 9+); PostgreSQL 18 has native `uuidv7()` for SQL-side defaults | 16 bytes instead of 4; longer URLs; the id leaks its creation millisecond |
| B. `int Id` + separate `PublicId uuid` | Small internal FKs | Two ids per entity, mapping in every DTO, event and log; easy to leak the int by mistake |
| C. `int Id` and answer 404 for foreign resources | No schema change | Contradicts F-14/F-16 acceptance criteria (product decision); ids still enumerable via 404 vs 200 timing |
| D. Random UUIDv4 | Not enumerable | Random inserts fragment the primary-key index |
| E. Hashids / encoded ints | Short URLs | Obfuscation, not security; secret salt to manage |

## Decision outcome

**Chosen: option A.**

| Entity | `Id` type | Why |
|--------|-----------|-----|
| `Guests` | `uuid` (UUIDv7) | Appears in `/api/guests/{id}/...`, `guest_id` claim, events |
| `Bookings` | `uuid` (UUIDv7) | Appears in `/api/bookings/{id}`, stream id `booking-{uuid}`, events |
| `Rooms` | `int` | Public inventory (room numbers are printed on doors); returned by anonymous search |
| `Hotels` (M7) | `int` | A-01 fixes "Hotel ID 1" |
| `AuditLog` | `bigint` identity | Internal, append-only; `EntityId` is text and stores the uuid |
| Demo users | `sub` = user UUID (ADR 0014) | Guests also carry `guest_id` |

- Ids are generated in the domain (`Booking.Create`, `Guest.Register`) so the
  aggregate, its domain events and the HTTP `Location` header share one id before
  `SaveChanges`. Seed scripts may use PostgreSQL 18 `uuidv7()`.
- OpenAPI: `format: uuid` on booking and guest ids; events: `publicId` definition in
  `envelope.v1.schema.json`. Route constraints (`{id:guid}`) give 404 for malformed ids
  before any lookup.
- Authorisation is unchanged: ownership checks in the application layer remain the
  control (ADR 0014); unguessable ids only make probing impractical.

### Consequences

- Good: RR-06 (403 reveals existence) becomes a low residual risk; consistent ids
  across DB, API, tokens, events and logs.
- Good: append-friendly index behaviour, unlike UUIDv4.
- Bad: wider keys and indexes (negligible at hotel scale); longer URLs in the SPA.
- Bad: the creation time is readable from the id; acceptable because booking ids are
  only shown to their owner and staff.
- Neutral: Anton kept 403 for foreign resources at G2 (D-04, RR-06 accepted); if 404 is ever preferred, this ADR still holds.

## Links

- [ADR 0014](0014-identity-and-access.md) (claims), [ADR 0005](0005-double-booking-prevention.md) (`RoomId` stays `int` in the exclusion constraint)
- [`../services.md`](../services.md) section 5, [`../../api/openapi.yaml`](../../api/openapi.yaml), [`../events/README.md`](../events/README.md)
- [Threat model](../../security/threat-model.md) T-11, RR-06

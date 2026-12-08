# ADR 0015: GDPR export and erasure with an event-sourced audit trail

- **Status:** Accepted (G2, 2026-12-06) - residual risks RR-11 and RR-14 accepted with the threat model (D-11)
- **Date:** 2026-12-06
- **Deciders:** Anton (approver), `arch-architecture-lead`
- **Author:** `arch-security-architect` - **Consulted:** `dba-tech-leader`, `arch-software-architect`, `security-tech-leader`
- **Issue:** F-32

## Context and problem statement
B-17 requires GDPR data export and deletion (F-62: export JSON, erase PII but
keep bookings/audit). B-21 makes the audit trail **event sourced** and
**append-only** (F-54: `BookingCreated`, `BookingDatesChanged`,
`BookingCancelled`; AuditLog is a projection). Erasure (Art. 17) and immutability
conflict if events contain personal data. Bookings must also be kept for
accounting (Art. 17(3)(b) legal obligation). The design must be decided now,
before the first event schema ships, because events are never rewritten.

## Decision drivers
- Event store stays truly append-only (no UPDATE/DELETE, replay must keep working).
- Erasure is complete for directly identifying data and verifiable by a test.
- Simplicity: no key-management service in a local-only demo.
- Retain booking and financial facts for the accounting period.
- Also covers secondary copies: read models, cache, queues, logs, offline PWA data.

## Considered options
| Option | How it works | Pros | Cons |
|--------|--------------|------|------|
| **A. PII-free events + PII only in mutable `Guests` table** | Events carry `guestId` (UUID) only; names/contacts live in `Guests`; erasure anonymises the `Guests` row and PII-bearing read models | Simple; no crypto; replay unaffected; event store never touched | Discipline needed: a PII field in an event is a defect (enforced by test + review); pseudonymous ids remain |
| B. Crypto-shredding | PII in events encrypted with a per-guest data key; erasure deletes the key | Allows PII inside events; strong erasure guarantee | Key store + rotation + backup of keys; replay must handle "shredded" fields; overkill when events don't need PII |
| C. Anonymising projections only | Events keep PII; read models hide it | Easiest to build | **Does not erase**: PII remains in the store - non-compliant |
| D. Rewrite / delete events | Remove or redact events on erasure | Clean data | Breaks append-only guarantee, hash chain and replay; contradicts B-21 |

## Decision outcome
Chosen: **Option A - PII-free events with a reference to `Guests`**, with
**crypto-shredding (B) reserved** for any future event that genuinely must carry
personal data (requires a new ADR). Option C is rejected as non-compliant, D as
incompatible with B-21.

### Rules
1. Domain and integration event schemas carry ids, dates, amounts, statuses only. Free-text fields (notes, special requests) and special-category data (dietary preferences, F-70) are **never** in events.
2. **No exception for notifications** (amended at Architecture Lead consolidation, 2026-12-06, to match the event contracts): `BookingCreated` / `BookingDatesChanged` / `BookingCancelled` integration messages carry `guestId` only. The notification worker fetches `email` + `firstName` at send time from booking-api `GET /internal/guests/{id}/contact` with a service token ([ADR 0014](0014-identity-and-access.md) section 6) and keeps them in memory only; an erased guest returns 404/410 and the e-mail is skipped. Queues and DLQs therefore hold no PII (DLQ TTL 7 days still applies).
3. `AuditLog.Changes` (if used) records field **names** for PII columns, never values.
4. A test scans event payloads in the integration suite for email / phone patterns and seeded demo names.

### Erasure flow - `DELETE /api/guests/{id}` (self or Admin, ADR 0014)
| Step | Action |
|------|--------|
| 1 | Precondition: no active future bookings (else 409 with guidance to cancel); request body confirms `{"confirm": "ERASE"}` |
| 2 | In one transaction: `Guests` row -> `FirstName = "Erased"`, `LastName = "Guest"`, `Email = erased+{guestId}@invalid.local` (keeps unique constraint), `Phone = NULL`, `ErasedAt = now`; delete `GuestPreferences`; append `GuestErased {guestId, erasedAt, actorId}` (no PII); insert id into `ErasedGuests` tombstone table |
| 3 | Projections handle `GuestErased`: anonymise PII in read models (guest history, staff views, analytics have none by design) |
| 4 | Side effects via outbox: `GuestErased` makes notification purge its send-log rows and loyalty pseudonymise the member; pending notifications for the guest are skipped because the contact lookup now returns 410; add `sub` to token deny-list until expiry; disable the demo login. Nothing to evict from Redis: only anonymous availability results are cached ([ADR 0013](0013-availability-caching-redis.md)) |
| 5 | Bookings, amounts, loyalty ledger amounts, event store and AuditLog are **retained** (pseudonymous, legal obligation) |
| 6 | Response 204; security log entry "guest erased" with actor `sub` and correlation id |

Backups (cloud): restore procedure re-applies `ErasedGuests` before the database goes live.
Client: on 204 the SPA logs out and wipes PWA offline storage.

### Export - `GET /api/guests/{id}/export` (self or Admin)
- `application/json`, `Content-Disposition: attachment; filename="guest-export-{date}.json"`, `Cache-Control: no-store`; rate limit 3/hour; audited.
- Versioned schema: `{ "schemaVersion": "1", "exportedAt", "guest": {...}, "bookings": [...], "preferences": {...}, "loyalty": {...}, "activity": [ {action, entityType, entityId, timestamp, actorRole} ] }`.
- `activity` comes from the event stream for the guest's bookings; staff identities are reported as `actorRole` only (third-party data protection).

### Retention
| Data | Retention | Basis |
|------|-----------|-------|
| Event store, AuditLog (pseudonymous) | 7 years (configurable `Retention:AuditYears`) | Accounting / legal obligation; then archived or deleted by stream |
| `Guests` PII | Until erasure | Contract |
| `ErasedGuests` tombstones | As long as backups exist | Re-apply erasure after restore |
| Application logs and telemetry files (OTel collector `traces/metrics/logs.jsonl`, CI artifacts; Datadog if enabled) | 14 days (no PII by rule; pseudonymous ids and, locally, IPs remain) - file rotation `max_days: 14`, Datadog on the shortest plan covering it; the opt-in local `viewer` (Aspire dashboard, D-19) keeps data in memory only until it stops ([ADR 0012](0012-observability-opentelemetry.md)) | Security monitoring, operations |
| DLQ messages | 7 days | Operations |
| PWA offline data | 7 days, cleared on logout | UX |

## Consequences
- Good: event store remains immutable and replayable; erasure is a single, testable transaction; no key management.
- Good: same rules make logs and analytics PII-free by construction.
- Bad: pseudonymous ids remain linked to booking facts for 7 years; already-sent emails, Mailpit and container logs are not purged instantly (RR-11).
- Bad: schema discipline required - every new event is reviewed by the security architect.
- Follow-ups: F-54 (event schemas, payload PII test), F-62 (endpoints, projections, tombstone), F-52 (contact lookup at send time, skip on 410, DLQ TTL), F-18 (`Changes` rule), F-67 (wipe on erasure/logout), F-70 (preferences outside events).

## As built (F-62, 2026-12-08)
- `DELETE /api/guests/{id}` and `GET /api/guests/{id}/export` as specified, self or Admin (`GuestPrivacyAccess`; Staff 403).
  "Active future bookings" = not cancelled, not checked out, check-out after today in the hotel's time zone.
- `Phone` becomes an empty string, not NULL: the column stays `NOT NULL` and `CK_Guests_Erased_Anonymised` makes
  every anonymised value (including the empty phone) mandatory once `ErasedAt` is set.
- `GuestErased` is stored in the event store on stream `guest-{id}` (the `BookingEvents` table; replays filter on the
  `booking-` prefix), projected to AuditLog (`Erased`, entity `Guest`, field names and role only) and published as
  `guest-erased.v1` with `requestedByRole` and `legalHoldRetained: [Bookings, AuditLog]`. The data carries the
  requesting role rather than the actor id; the actor id is in the event metadata and the security log.
- Token deny-list: booking-api refuses Guest tokens whose `guest_id` has a tombstone (cached "erased" for longer than
  any token lives; "not erased" for 10 s, so another instance follows within 10 s). The demo login of an erased guest
  answers the generic 401.
- Step 3 needs no projection change: the read models hold no personal data. Step 4 consumers: notification deletes its
  send-log rows (`notification.guest-erased.v1`); pricing and loyalty queues join with F-71. `GuestPreferences` joins
  with F-70.
- Concurrency: the erasure runs in one transaction holding a per-guest advisory lock that new bookings of the guest
  also take (after their room locks), and a new booking re-checks `ErasedAt` under it. So a booking and an erasure of
  the same guest never interleave, concurrent erasures both answer 204, and Staff/Admin cannot book for an erased
  guest (404 `guest_not_found`).
- The export limit (3 per hour) is per user, so it also caps an Admin across all guests.
- Accepted by Anton 2026-12-08 (RR-20..RR-23 in the threat model): a booking event that the notification worker handles after
  `GuestErased` (out of order) logs one more id-only send-log row (skipped e-mail, contact 410); the internal 410
  tells `guests.contact` callers that a guest was erased.
- `Down()` of the migration refuses to drop `ErasedGuests` while it holds tombstones.
- Not built: the restore runbook that re-applies `ErasedGuests` (cloud deployments only).

## Links
- Requirements: R-12, R-14; B-17, B-21, B-22, B-07
- Features: F-18, F-52, F-54, F-55, F-62, F-67, F-70
- [Threat model](../../security/threat-model.md) T-18, T-32..T-34, T-40, T-50; RR-11, RR-14
- [ASVS mapping](../../security/asvs-mapping.md) V14; API1, API3
- Related: [ADR 0014](0014-identity-and-access.md) (who may export/erase, service tokens); [ADR 0007](0007-event-sourced-audit-and-cqrs.md) (event store, AuditLog projection); [ADR 0006](0006-async-messaging-with-outbox.md) (outbox, consumers); event contracts in [`../events/README.md`](../events/README.md)

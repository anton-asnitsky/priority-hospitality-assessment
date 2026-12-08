# Test suites

F-44 (B-19). This page maps the API endpoints and the user journeys to the tests that cover them, and
says how to run each suite. Coverage numbers live in [coverage.md](coverage.md).

## API integration tests

`tests/Booking.IntegrationTests` drives the real API with `WebApplicationFactory` against a real
PostgreSQL 18 (Testcontainers; Redis 8 for the cache tests, RabbitMQ 4.4 for the outbox tests), migrated by EF Core, connecting as the least-privilege `booking_app`
role. No in-memory provider is used anywhere.

| Endpoint | Happy path | Negative cases | Test class |
|----------|------------|----------------|------------|
| `GET /api/rooms/availability` | Free rooms with price; touching stays do not block | Overlaps block, out-of-service rooms hidden, empty result, invalid dates as field errors, anonymous only for the search itself | `Rooms/AvailabilityEndpointTests` |
| `POST /api/bookings` | Guest books a free room (201 + `Location`); staff book for a named guest; checkout day bookable by the next guest | Overlap 409 `room_unavailable`, unknown room 404, invalid body field errors, anonymous 401, guest booking for another guest 403, staff naming an unknown guest, server-owned fields ignored | `Bookings/CreateBookingEndpointTests` |
| `GET /api/bookings/{id}` | Owner and staff read | Other guest 403, unknown or malformed id 404, anonymous 401 | `Bookings/BookingDetailsEndpointTests` |
| `PUT /api/bookings/{id}` | Owner moves a booking, total and audit follow; staff change a guest's booking | Availability re-checked excluding itself, cancelled / checked-in / due bookings not modifiable, other guest 403, invalid bodies, server-owned fields ignored | `Bookings/BookingDetailsEndpointTests` |
| `DELETE /api/bookings/{id}` | Soft delete frees the room, audited once, idempotent 204; staff cancel | Other guest 403, unknown 404, anonymous 401, cancelled booking cannot change, closes the day before check-in | `Bookings/CancelBookingEndpointTests` |
| `GET /api/guests/{id}/bookings` | Newest check-in first, status filter, paging; guest reads own history | Other guest 403, unknown guest 404 for staff, anonymous 401, invalid query values | `Guests/GuestBookingsEndpointTests` |
| `GET /api/guests/{id}/export`, `DELETE /api/guests/{id}` (F-62) | Guest downloads their data (attachment, `no-store`, schema 1, bookings, activity with roles only); erasure anonymises the row, keeps bookings, stores the tombstone, `GuestErased` in the event store, audit and outbox; idempotent 204; admin sees the anonymised export | Staff and other guests 403, unknown guest 404, fourth export in an hour 429, missing or wrong confirmation 400, current or upcoming booking 409; after erasure the old token 401, sign-in 401, internal contact 410 `guest_erased`; `guest-erased.v1` valid against its schema with no personal data; notification send log deleted for that guest only | `Guests/GuestPrivacyEndpointTests`, `Messaging/OutboxTests`, `Application/GuestPrivacyTests`, `Domain/GuestErasureTests`, Notification `NotificationWorkerTests`, `PurgeErasedGuestTests`, E2E `guest-data.e2e.ts` |
| `GET /api/audit-log` | Admin reads one booking's trail newest first (create, staff change, cancel) with actors and changes; paging and time window; no personal data in the log | Staff and guests 403, anonymous 401, invalid filters as field errors | `Audit/AuditLogEndpointTests` |
| Availability cache (F-51) | A result cached by one instance is served by another from Redis; a booking or cancellation on one instance shows on the other at once; moving a booking refreshes its old and new months only; a search that read the old state while a booking committed cannot cache it; core mode caches in memory | Redis paused: search and booking still work, readiness `Degraded`; Redis holds only `avail:v1` keys; the ACL user is never denied a command; compose runs the tested Redis arguments | `Rooms/AvailabilityCacheTests`, `Rooms/RedisComposeTests` (+ `scripts/cache-smoke.sh` on the compose stack) |
| `Idempotency-Key` (F-52, D-08) | A retry with the same key and body gets the same 201 body and books once; six racing retries create one booking and all get it; keys are per user; an expired key books again; the clean-up removes only expired keys | Same key with another body 422 `idempotency_key_reused` and nothing booked; a malformed key is a 400 field error; the stored response has no personal data | `Bookings/IdempotencyKeyTests`, `Application/CreateBookingTests` |
| Internal API and service tokens (F-52, F-53, ADR 0014 section 6, T-51) | A client-credentials request returns a 5-minute `aud=booking-internal` token with the client's scopes; a `guests.contact` token reads a guest's e-mail and first name only, `no-store`; a new guest's contact is current; a `rooms.read` token lists every room (hotel, number, type, status only), `no-store`; `/internal/*` routes equal `booking-internal.yaml` | Wrong secret, unknown or secret-less client 401 `invalid_client`; missing grant or secret 400 `invalid_request`; other grant 400 `unsupported_grant_type`; a scope outside the client's list 400 `invalid_scope`; a token without the scope 403 (also `pricing` on contacts, `notification` and `analytics` on rooms); user tokens (guest, staff, admin) and no token 401 on `/internal/*`; a service token 401 on `/api/*`; unknown guest 404 `guest_not_found`; token requests and calls per client 429 over the limit | `Internal/InternalApiTests`, `Api/ApiDocsTests`, `Auth/RoleMatrixTests` |
| Integration events (F-52) | Create, change and cancel publish `booking-created.v1`, `booking-dates-changed.v1`, `booking-cancelled.v1` to `booking.events` through the outbox with `streamVersion` 1-2-3, `message-id` = `eventId`, persistent delivery, correlation id and `traceparent`, each valid against its JSON Schema in `docs/architecture/events` (ADR 0019); `outbox_claim` leases disjoint batches oldest first and skips rows another relay has locked | No personal data on the wire; an unroutable message stays in the outbox with a backoff and readiness `Degraded`; the `booking` broker user cannot declare other exchanges or any queue; without `RabbitMq:Host` nothing is enqueued; RabbitMQ runs from the committed `deploy/rabbitmq` files | `Messaging/OutboxTests` on Testcontainers RabbitMQ 4.4 (+ `scripts/messaging-smoke.sh` on the compose stack, broker outage included) |
| Search rate limit (F-46) | 30 anonymous searches pass, signed-in users get their own bucket of 60, other endpoints unaffected | 429 `rate_limited` + `Retry-After` + problem+json; behind the trusted proxy each browser has its own bucket; a forwarded address from an untrusted peer or a client-added hop is ignored; rejection logged with a hashed client | `Rooms/AvailabilityRateLimitTests` (+ `scripts/rate-limit-smoke.sh` on the compose stack) |
| `POST /api/auth/token` (mock auth) | Short-lived token per demo user, no personal data | One generic 401, missing fields, sixth attempt per window 429 + `Retry-After` | `Auth/TokenEndpointTests` |

**Concurrency** (R-12, the double-booking rule):

- `Concurrent_requests_for_the_same_room_and_dates_book_it_exactly_once`: 20 parallel `POST`s per room
  for four rooms; exactly one 201 per room and 409 `room_unavailable` for every other request (the
  exclusion constraint decides; deadlock victims are mapped to 409 too, never 500).
- `Concurrent_changes_that_read_a_stale_row_fail_with_concurrency_conflict`: parallel updates of one
  booking; each either succeeds or gets 409 `concurrency_conflict`, and the row changed exactly as often
  as requests succeeded (optimistic concurrency on `xmin`).

**Role matrix** (F-45, ADR 0014): `Auth/RoleMatrixTests` walks Guest / Staff / Admin through every
protected operation. Staff and Admin view, edit and cancel any guest's booking, book on a guest's behalf
and read any history; a guest gets 403 `forbidden` on another guest's booking, history or `guestId`, and
the booking is left unchanged; only Admin reads the audit log.

**Event store** (F-54, ADR 0007): `Persistence/EventStoreTests` books, changes and cancels through the API and checks
that `BookingEvents` holds `BookingCreated`, `BookingDatesChanged`, `BookingCancelled` at stream versions 1-2-3 with the
acting user, role and correlation id in the metadata; that each event has exactly one `AuditLog` row with its `EventId`;
and that `BookingReplayer` rebuilds the `Bookings` row from the stream after every step. A fresh database migrated to
`AddPriceSource`, given a booking with two audit rows, then migrated to the latest version gets a `BookingImported`
baseline at version 2 that replays to the row, and the next change is version 3. Two writers that load the same booking and both save append one event; the loser fails with a concurrency conflict (409) whether the `Bookings` row version or the unique stream version stops it. The outbox test checks that each
published `eventId` is the stored event's. `GrantMatrixTests` give `booking_app` only `SELECT, INSERT` on
`BookingEvents` (and `USAGE` only on its sequence) and show that `UPDATE`, `DELETE` and `TRUNCATE` fail with "append-only" even for the table owner (T-32).
`Booking.UnitTests/Infrastructure/BookingReplayerTests` cover the fold (imported baseline, gaps, a wrong first event,
another booking's event, an empty stream), the payload round trip and the unknown type or version errors.

**Read models** (F-55, ADR 0007): `Persistence/ReadModelTests` books, moves and cancels through the API and checks
after each step that `read.RoomNightOccupancy` holds exactly the booked nights, that `read.GuestBookingHistory` follows
(room, dates, nights, status, timestamps), that search and `GET /api/guests/{id}/bookings` answer from them, and that a
fresh database migrated across F-54 and F-55 backfills rows equal to a replay of the events; injected drift is reported
by `ReadModelRebuilder.VerifyAsync` and repaired by `RebuildAsync`; a night of a booking that does not exist is rejected by the foreign key; `booking_app` cannot delete history. `GrantMatrixTests`
pin the read-model grants and the `read` schema (`USAGE`, no `CREATE`). `Booking.UnitTests` cover `ReadModelRows`,
the `projections` command line, the occupancy-key translation (409 `room_unavailable`) and `Architecture/CqrsTests`
(commands use no read port, queries never commit).

**Gateway** (F-50): `tests/Gateway.IntegrationTests` hosts the YARP gateway with `WebApplicationFactory`
in front of a fake booking-api and SPA on a real loopback port (JWKS, readiness, an `/api` echo and an HTML
page with its own CSP). It covers routing and the never-routed paths, the token pre-check (valid, wrong key,
HS256, expired, wrong audience, garbage, key rotation, a JWKS that is down, forged key ids not flooding the
JWKS), header stripping and forwarded addresses, correlation ids, security headers (strict CSP on API answers,
the SPA's own CSP kept), the three rate limits, CORS and start-up validation. In CI, `compose-smoke` also runs
the whole smoke test through port 8080 in full mode and `scripts/gateway-smoke.sh`.

**Notification worker** (F-52): `tests/Notification.UnitTests` covers the EN/HE templates (subjects, ISO dates,
invariant amounts, Hebrew right-to-left, HTML encoding), envelope reading (malformed, foreign producer or version,
missing members, unknown event type), the use case with fakes (send and log, duplicate, unknown guest, failed send),
the Kiota contact client and token provider on a stub handler (token only for booking-api's host, scheme and port;
caching; 404 = unknown guest), the queues against `asyncapi.yaml`, and the layering rule.
`tests/Notification.IntegrationTests` runs the worker with `WebApplicationFactory` against real PostgreSQL 18,
RabbitMQ 4.4 (the committed broker definitions) and Mailpit: booking events become one EN + HE e-mail each even when
delivered twice; an unknown guest is logged as skipped; a failing lookup is retried through a delay tier; a message
that keeps failing, or a malformed one, reaches `notification.dead-letter` with its reason; the broker user cannot
publish booking events or declare other services' queues; the database role has exactly its grants; the committed
`db/scripts/notification.sql` builds the same schema twice; the inbox clean-up keeps recent rows. In CI,
`scripts/messaging-smoke.sh` checks the same path on the full compose stack, including a broker outage.

**Pricing service** (F-53): `tests/Pricing.UnitTests` covers the rate rules ($100 base, seasons inclusive and wrapping
the new year, occupancy strictly above the threshold or not at all without inventory, percentages summed not
compounded, cent rounding per night with a total that adds up, a 10 % floor for stacked discounts), rate-card
validation, booking-event reading (each event type, malformed, foreign producer or version, stream version 0, unknown
room type, empty stay), the projection's stream-version rule, the queues against `asyncapi.yaml`, and the layering rule.
`tests/Pricing.IntegrationTests` runs pricing-api with `WebApplicationFactory` against real PostgreSQL 18 and RabbitMQ
4.4: default and seasonal quotes with the response shape, every validation code, the per-caller limit (429),
correlation ids, health, invalid settings stopping start-up (incl. the demo secret outside Development); with the
occupancy rule, booking events over the broker raise and lower the surcharge, a late or repeated event never
overwrites newer state, a date change moves the occupied nights, a malformed event reaches `pricing.dead-letter`, and
the inventory reload inserts, updates and deletes rooms; the mapped routes equal `pricing-api.yaml`; the database role
has exactly its grants and no DDL; `db/scripts/pricing.sql` builds the same schema twice; past stays are purged; the
broker user cannot publish booking events or declare other services' queues. The gateway suite checks the anonymous
`GET /api/prices/quote` route and its 429. booking-api's side (part 3): `Booking.UnitTests` runs the pricing-api client
through the real DI wiring and resilience pipeline with a stubbed network (a valid quote is charged; a transient error is
retried; persistent errors, an unreachable or slow service and an open circuit fall back to $100/night and are counted
by reason; implausible quotes for another stay, currency or source, wrong nights, negative rates or a total that does
not add up are never charged; a caller's cancellation is not a fallback; no base URL = static pricing; unsafe base URLs
stop start-up) and checks that search quotes once per room type; `Booking.IntegrationTests` books, changes and searches
through the API with a stubbed pricing-api (quote charged, `PriceSource` stored, correlation id passed, no user token
forwarded) and with a failing one (booking made at $100, `Fallback`). In CI, `scripts/pricing-smoke.sh` books all
Suites on the full compose stack and checks the occupancy surcharge through the gateway, then checks that a booking is
priced by pricing-api and that, with pricing-api stopped, it is still made at $100/night with `PriceSource` `Fallback`.
Member price (F-71 part 2): `Pricing.UnitTests` adds the tier rule (each tier, summed with a season, off or unknown
tier = public price, percentages validated), `MemberTierTests` (newer, stale and repeated tier events, unknown tier,
erasure tombstone, event reading with the member's stream, wrong producer, malformed) and `MemberPriceAccessTests`
(booking-api's `prices.member` token only; Guest, Staff and Admin tokens, a wrong scope, audience or client id get the
public price); `Pricing.IntegrationTests` `MemberPricingTests` runs tier events and `GuestErased` over the broker
and quotes with real tokens against a stubbed JWKS (discount only for booking-api's token; the guest's own
token, Staff, a wrong scope, audience, key or an expired token get the public price; a malformed `guestId` is a 400; a
stale event and a tier change after erasure change nothing), plus `MemberTiers` grants without DELETE, the pricing
broker user refused on `loyalty.events`, and the loyalty rule refusing to start without the broker and the JWKS.
booking-api: `PricingServiceTests` sends `guestId` with its token only for a guest; `PricingServiceIntegrationTests`
checks that search quotes stay anonymous and create and change send the booking's guest with an `aud=pricing-api`
token; `InternalApiTests` checks that this token opens nothing on booking-api.

**Analytics service** (F-68): `tests/Analytics.UnitTests` covers booking-event reading (each event type, malformed,
foreign producer or version, nights that do not match the dates, implausible totals or currency), the fact's rules (the
stream version decides the current state; the booking and cancellation times are kept from whichever event carries
them, so a late creation still counts), the report maths (range limits, nights and revenue inside the range, cent
rounding, hotel days across DST), who may read which hotel, the queues against `asyncapi.yaml`, and the layering rule.
`tests/Analytics.IntegrationTests` runs analytics-api with `WebApplicationFactory` against real PostgreSQL 18 and
RabbitMQ 4.4 and a stubbed JWKS: no token, forged, expired or foreign tokens 401; guests 403; staff read only their
hotels and admin any, always `no-store`; identity headers from outside are ignored; every bad parameter is 400 with a
stable code; 429 per user; bookings, date changes and cancellations over the broker move all three reports, a late
creation still counts on its day and never reopens a cancelled booking, and a malformed event reaches the dead-letter
queue; the mapped routes equal `analytics-api.yaml`; the database role has exactly its grants and no DDL;
`db/scripts/analytics.sql` builds the same schema twice; the broker user cannot publish booking events or declare other
services' queues. The gateway suite checks the `/api/analytics` route. In CI, `scripts/analytics-smoke.sh` books and
cancels on the full compose stack and checks the three reports through the gateway, then `e2e/analytics.e2e.ts` signs in
as staff, checks the charts and tables (axe clean) and sends a guest back to `/search`.

**Loyalty service** (F-71): `tests/Loyalty.UnitTests` covers the points arithmetic (10 per whole unit, the cap), the
tier for a balance and the next tier, the per-booking accrual (first event, delta on a date change, reversal, a stale or
duplicate version changes nothing, a cancellation that overtakes the creation, a cancelled booking never earns again),
balances (posted on the check-out day, pending before, cancelled bookings count for nothing), promotions and demotions
with their stream version, erasure, event reading (each type, malformed, foreign producer, nights or totals that do not
match), the use cases over an in-memory store (earn once, posting at midnight in the hotel zone, reversal demotes,
erased members, the ledger's pending flag, Admin credits and the zero floor, the export), who may read, export and
adjust, the queues against `asyncapi.yaml`, and the layering rule. `tests/Loyalty.IntegrationTests` runs loyalty-api
against real PostgreSQL 18 and RabbitMQ 4.4 and a stubbed JWKS: no token or forged tokens 401; another guest 403; staff
read any member but not the export; only an Admin adjusts; bad ids, paging and adjustments 400; a debit below zero 409;
always `no-store`; booking events over the broker earn, adjust and reverse exactly once; an Admin's credit is published
as `LoyaltyTierChanged` on `loyalty.events`; `GuestErased` closes the member and later events change nothing; the mapped
routes equal `loyalty-api.yaml`; the database role has exactly its grants (`PointsLedger` append-only) and no DDL;
`db/scripts/loyalty.sql` builds the same schema twice; the broker user cannot publish booking events, declare other
services' queues or delete its exchange. Notification's suites cover the tier-upgrade e-mail (promotion only, EN + HE,
logged without a booking id). The frontend's `LoyaltyPage.test.tsx` covers the owner and staff views, the top tier,
paging, 403, an erased member and the unavailable service (404/502/503). In CI, `scripts/loyalty-smoke.sh` checks
access, earning and reversal through the gateway on the full compose stack.

Cross-cutting suites: error handling (ProblemDetails, no internals), bearer validation, startup guards,
health checks, correlation ids, audit rows, constraints, grants, migrations and the idempotent SQL script.

## End-to-end tests (Playwright)

`frontend/e2e` runs three journeys in Chromium against the **running compose stack** (nginx, API,
PostgreSQL), not a dev server:

| Journey | File | What it proves |
|---------|------|----------------|
| Search and book | `search-and-book.e2e.ts` | Anonymous search, Book sends a visitor to sign in and back to the same results, the booking page opens with status, nights and room |
| Edit and cancel | `edit-and-cancel.e2e.ts` | A guest moves a booking (one more night, total recalculated), cancels it through the confirmation dialog, and the page turns read-only |
| Guest history | `guest-history.e2e.ts` | The new booking shows under Upcoming in "My bookings" and opens from there; back link returns |
| Analytics dashboard (F-68, full mode only) | `analytics.e2e.ts` | Staff open the dashboard, set a range, and see occupancy, the trend and revenue as charts and tables; a guest is sent to `/search` with no Analytics link. Skipped unless `E2E_FULL_MODE` is set (runs on port 8080 after `analytics-smoke.sh`) |

Every journey also checks, through an automatic fixture (`e2e/fixtures.ts`):

- **CSP** (ADR 0016, D-14): every HTML response has a CSP with `script-src 'self'` and no
  `'unsafe-inline'`, no `securitypolicyviolation` event fires, and every `<style>` element AntD
  injects carries the response's nonce.
- **The policy blocks**: a `<style>` inserted without the nonce is refused and reported.
- **Accessibility**: axe-core (WCAG 2.0 to 2.2 A/AA) on each page and on the cancel dialog; serious or
  critical violations fail the journey.

Stays use random dates 60 to 480 days ahead, so runs against the same stack rarely collide. The
journeys run serially because the token endpoint allows five sign-ins a minute per client.

### What the first E2E run found (fixed in F-44)

- The frontend CSP still carried `style-src 'unsafe-inline'`, which ADR 0009 / 0016 forbid, because
  AntD injects its theme variables as `<style>` elements even in zero-runtime mode. The pre-approved
  contingency (D-14) is now in place: nginx puts a fresh `$request_id` nonce into the CSP header and a
  `csp-nonce` meta tag of every `index.html` response (served `no-store`); `ConfigProvider csp` stamps it
  on AntD's styles; a narrow shim stamps the two `@rc-component/util` styles that ignore the provider
  (Modal scroll lock, scrollbar probe). Any other inline style is still blocked.
- `Typography` secondary text used AntD's 45 % black (about 3.4:1); `colorTextDescription` is now 65 %.
- Booking links in "My bookings" had an `aria-label` that did not contain their visible text (WCAG
  2.5.3); the link name is now the visible text.

## Running

| Suite | Command |
|-------|---------|
| API integration | `dotnet test tests/Booking.IntegrationTests` (Docker) |
| Notification worker | `dotnet test tests/Notification.UnitTests` and `dotnet test tests/Notification.IntegrationTests` (Docker) |
| Pricing service | `dotnet test tests/Pricing.UnitTests` and `dotnet test tests/Pricing.IntegrationTests` (Docker) |
| E2E | `docker compose up -d --build --wait`, then `cd frontend && npx playwright install chromium && npm run e2e` |
| Load (k6, F-63) | `bash scripts/load-test.sh` on the built full stack; scenarios in [tests/load/](../../tests/load), results in [performance.md](performance.md) |

`E2E_BASE_URL` points the journeys at another URL. In CI the journeys run in the `compose-smoke` job
after the smoke script; on failure the Playwright report and traces are uploaded as `playwright-report`.

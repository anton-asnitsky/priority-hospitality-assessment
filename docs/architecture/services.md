# Bounded contexts and service map

> **Owner:** `arch-software-architect` - **Reviewers:** `arch-architecture-lead`,
> `dev-tech-leader`, `dba-tech-leader`, `arch-security-architect`
> **AI-DLC:** Inception 2.6 Domain Design, 2.7 Units Generation, 2.8 Contract Design
> **Issue:** F-32 - **Status:** Approved at gate **G2** by Anton, 2026-12-06 - **Date:** 2026-12-06

This page answers four questions for every part of the system: *what does it
own, what does it expose, what does it publish/consume, and when does it
appear.* System-level C4 context/container views live in
[`README.md`](README.md) (Architecture Lead); contracts live in
[`../api/openapi.yaml`](../api/openapi.yaml) and [`events/`](events/README.md).

## 1. Guiding rules

1. **The mandatory scope (M0-M3) runs with Booking service + PostgreSQL + SPA only.**
   Every bonus is an *addition* behind a port or a new subscriber, never a
   change to a mandatory contract ([ADR 0004](adr/0004-service-decomposition-and-evolution.md)).
2. **Each service owns its data.** No service reads another service's tables;
   facts cross boundaries as versioned events or through a published API.
3. **Simplest integration that works:** in-process first; asynchronous events
   when a second service needs a fact; synchronous calls only with timeout,
   retry with jitter, circuit breaker and a fallback ([ADR 0008](adr/0008-pricing-integration.md)).
4. **Correctness lives in the database:** double booking is impossible at the
   PostgreSQL level, not only in code ([ADR 0005](adr/0005-double-booking-prevention.md)).
5. **No PII in events.** Events carry `guestId`; contact details are fetched
   from the owner (Booking) when needed. GDPR erasure therefore never has to
   rewrite an event log.

## 2. Context map

```mermaid
flowchart LR
  subgraph Core["Core domain"]
    BK["Booking context<br/>reservations, rooms, guests,<br/>audit, event store"]
  end
  subgraph Supporting["Supporting subdomains"]
    PR["Pricing context<br/>rates, seasons, occupancy"]
    LY["Loyalty context<br/>points ledger, tiers"]
  end
  subgraph Generic["Generic subdomains"]
    NT["Notification context<br/>email via SMTP"]
    AN["Analytics context<br/>occupancy, trends, revenue"]
    ID["Identity - mock JWT<br/>hosted in Booking"]
  end
  BK -- "Customer-Supplier: sync quote API" --> PR
  BK -- "Published Language: booking events" --> NT
  BK -- "Published Language: booking events" --> AN
  BK -- "Published Language: booking events" --> LY
  BK -- "Published Language: booking + inventory events" --> PR
  LY -- "LoyaltyTierChanged" --> PR
  LY -- "LoyaltyTierChanged" --> NT
  NT -.->|"Open Host - guest contact lookup"| BK
```

*Guest preferences (B-08) and multi-property (B-10) are **modules inside the
Booking context**, not services - see section 3.*

## 3. Service catalogue

| Service / module | Type | Responsibility | Milestone | Deployable |
|------------------|------|----------------|-----------|------------|
| **Booking** | Core service | Availability, booking lifecycle (create, change, cancel), rooms inventory, guests, mock token issuing, audit log, event store, outbox, SignalR hub | **M1** (hub M6) | `booking-api` |
| Guest preferences (B-08) | Module in Booking | Room / floor / bed / dietary preferences per guest; shown to staff, pre-fill search | M7 | inside `booking-api` |
| Multi-property (B-10) | Module in Booking | `Hotels` catalogue, `HotelId` on rooms and bookings, default hotel `1` | M7 | inside `booking-api` |
| **Pricing** (B-06) | Supporting service | Nightly rate quote: base rate ($100, A-02) plus opt-in season, occupancy and loyalty-tier rules | M5 | `pricing-api` |
| **Notification** (B-07) | Generic service | Email confirmations / changes / cancellations / tier upgrades via SMTP (Mailpit) | M5 | `notification-worker` |
| **Analytics** (B-15) | Read-side service | Occupancy per day, bookings and cancellations over time, revenue by room type | M6 | `analytics-api` |
| **Loyalty** (B-09) | Supporting service | Points ledger (earn / adjust / reverse), tiers Silver / Gold / Platinum, benefits | M7 | `loyalty-api` |
| **Gateway** (B-02) | Edge | YARP reverse proxy: single entry point, routing, edge rate limiting, security headers, WebSocket pass-through (same origin, so CORS only for the Vite dev origin). No business logic. Owned by the cloud architect ([ADR 0010](adr/0010-api-gateway-yarp.md)). | M5 | `gateway` |

**Why preferences and multi-property are modules, not services.** Both change
the *same* aggregate boundaries as booking (a booking belongs to a hotel; a
guest's preferences belong to the guest record Booking already owns), they have
no independent scaling or release cadence, and no second service needs their
facts. Extracting them would add a network hop and a distributed consistency
problem for no benefit. Their code lives in separate folders/namespaces with no
cross-module table access, so extraction remains possible (criteria in ADR 0004).

**Why Analytics is a service, not a Booking read model.** Its queries are
long-range aggregations that must not compete with the booking write path, it
is Staff/Admin-only, and it is a natural event subscriber. Booking-local read
models (availability, guest history) stay inside Booking ([ADR 0007](adr/0007-event-sourced-audit-and-cqrs.md)).

## 4. Data ownership

One PostgreSQL 18 server in compose (cost and simplicity, decided by the cloud
architect); **one database and one runtime login role per service** (`booking_app`,
`pricing_app`, ...). A role can only `CONNECT` to its own database, so ownership
is enforced, not just documented. DDL runs under a separate owner role
(`booking_migrator`, ...) used **only** by the one-shot `migrate` container
(EF Core bundle) before the API starts; services never migrate on startup
([ADR 0011](adr/0011-deployment-topology-and-cloud-target.md); `dba-tech-leader` consulted, threat T-31).

**Data access style ([ADR 0018](adr/0018-database-access-via-routines.md), approved by Anton at G2 2026-12-06 - D-17).**
Anton asked (2026-12-06) to consider sealing all data access behind stored
procedures/functions. Decided answer: aggregates are read with LINQ and written
with `SaveChanges` (so the exclusion constraint, `xmin`, the audit interceptor and
the same-transaction outbox stay EF-native); PostgreSQL routines only where SQL
is the right tool - the availability query as an inlinable `SECURITY INVOKER`
SQL function `available_rooms(...)` (M1) and `outbox_claim` (M5); runtime grants
per table as in ADR 0018, tested in CI by running integration tests as
`booking_app`; Npgsql auto-prepare and EF compiled queries on hot paths. Sealing writes via EF Core stored-procedure mapping is documented
there as an Infrastructure-only upgrade path, not planned.

| Service | Store | Database / schema | Tables it owns (writes) | Others may read it? |
|---------|-------|-------------------|--------------------------|---------------------|
| Booking | PostgreSQL | `booking` / `public` | `Rooms`, `Guests`, `Bookings`, `AuditLog` (R-11..R-14); `Hotels`, `GuestPreferences` (M7); `IdempotencyKeys`, `BookingEvents`, `OutboxMessage`, `ProcessedMessage` (inbox for `booking.realtime-push`) (M5, [ADR 0006](adr/0006-async-messaging-with-outbox.md)) | No - only via API / events |
| Booking (read side) | PostgreSQL | `booking` / `read` | `RoomNightOccupancy`, `GuestBookingHistory` (M5, F-55; inline projections, rebuilt from `BookingEvents` by `projections rebuild`) | No |
| Booking (cache) | Redis | keys `avail:v1:*`, tags `avail:h{hotelId}[:m{yyyy-MM}]` | Anonymous availability results only (HybridCache cache-aside, [ADR 0013](adr/0013-availability-caching-redis.md)) | No |
| Pricing | PostgreSQL | `pricing` | `RatePlans`, `SeasonRules`, `OccupancyRules`, `OccupancyByNight` (projection), `MemberTiers` (projection), inbox | No |
| Notification | PostgreSQL | `notification` | `Notifications` (send log, **no e-mail addresses**), inbox | No |
| Analytics | PostgreSQL | `analytics` | `BookingFacts`, `RoomInventory`, `OccupancyDaily` (materialised view), inbox | No |
| Loyalty | PostgreSQL | `loyalty` | `Members`, `PointsLedger`, `TierRules`, inbox + outbox | No |
| Gateway | none | - | stateless (rate-limit counters in memory or Redis `gateway:`) | - |

Shared infrastructure (Redis, RabbitMQ) is partitioned by key prefix / exchange
and queue prefix per service; topology and sizing are the cloud architect's.

## 5. Booking service - logical data model

Mandated columns (R-11..R-14) are kept **exactly**; everything else is an
additive column or table, marked with its milestone. `Guests.Id` and
`Bookings.Id` are UUIDv7, rooms and hotels keep integer ids
([ADR 0017](adr/0017-public-identifiers-uuidv7.md)). Other physical details
(indexes, naming) are the DBA team's call in F-10.

```mermaid
erDiagram
  Hotels ||--o{ Rooms : "has (M7)"
  Rooms ||--o{ Bookings : "is booked in"
  Guests ||--o{ Bookings : "makes"
  Guests ||--o| GuestPreferences : "has (M7)"
  Bookings ||--o{ BookingEvents : "stream booking-uuid (M5)"

  Hotels {
    int Id PK "M7 F-72 - seed 1 Grand Hotel, 2 Red Sea Resort"
    string Name UK
    string City
    string TimeZone "IANA id - D-09 hotel today and UI display"
  }
  Rooms {
    int Id PK "R-11"
    string RoomNumber UK "R-11 - unique per hotel from M7"
    string RoomType "R-11 - Standard / Deluxe / Suite"
    string Status "R-11 - Active / Maintenance / OutOfService"
    int HotelId FK "additive M7 - default 1, references Hotels"
  }
  Guests {
    uuid Id PK "R-12 - UUIDv7"
    string FirstName "R-12 - PII"
    string LastName "R-12 - PII"
    string Email UK "R-12 - PII"
    string Phone "R-12 - PII"
    timestamptz ErasedAt "additive M6 - GDPR"
  }
  Bookings {
    uuid Id PK "R-13 - UUIDv7"
    uuid GuestId FK "R-13"
    int RoomId FK "R-13"
    date CheckIn "R-13"
    date CheckOut "R-13 - CHECK CheckOut gt CheckIn"
    string Status "R-13 - Confirmed / Cancelled / CheckedIn / CheckedOut"
    decimal TotalAmount "R-13 - numeric 10,2"
    int HotelId FK "additive M7 - default 1; (RoomId, HotelId) references Rooms"
    string PriceSource "additive M5 - Static / PricingService / Fallback"
    timestamptz CreatedAt "additive"
    timestamptz UpdatedAt "additive"
    xid xmin "concurrency token - system column"
  }
  AuditLog {
    bigint Id PK "R-14"
    string Action "R-14 - Created / Updated / Cancelled"
    string EntityType "R-14"
    string EntityId "R-14 - uuid or int as text"
    string UserId "R-14"
    timestamptz Timestamp "R-14 - UTC"
    jsonb Changes "additive"
    string CorrelationId "additive M4"
    uuid EventId UK "additive M5 - projection source"
  }
  GuestPreferences {
    uuid GuestId PK "M7"
    string PreferredRoomType
    string FloorPreference
    string BedType
    jsonb DietaryRestrictions "sensitive - see security architect"
  }
  BookingEvents {
    bigint GlobalPosition PK "M5"
    string StreamId "booking-uuid"
    int StreamVersion "unique with StreamId"
    uuid EventId UK
    string EventType
    int EventVersion
    jsonb Data
    jsonb Metadata "userId, role, correlationId, traceId"
    timestamptz OccurredAt
  }
  IdempotencyKeys {
    string Key PK "M5 - with UserId"
    string UserId PK
    string RequestHash
    int ResponseStatus
    jsonb ResponseBody
    timestamptz ExpiresAt
  }
```

**Integrity rules (enforced by PostgreSQL):**

| Rule | Mechanism |
|------|-----------|
| No overlapping non-cancelled bookings per room | `EXCLUDE USING gist ("RoomId" WITH =, daterange("CheckIn","CheckOut",'[)') WITH &&) WHERE ("Status" <> 'Cancelled')` (needs `btree_gist`) |
| Valid stay | `CHECK ("CheckOut" > "CheckIn")` |
| Unique room number / guest e-mail | unique indexes (room number unique per hotel from M7) |
| Lost-update protection on `PUT` / `DELETE` | `xmin` concurrency token |
| Audit is append-only | `booking_app` has `INSERT, SELECT` only on `AuditLog` and `BookingEvents` (no `UPDATE`/`DELETE` grants) plus triggers rejecting `UPDATE`, `DELETE` and `TRUNCATE` even for the owner (T-32) |
| Schema changes | Only `booking_migrator` (DDL owner) via the one-shot `migrate` container; `booking_app` has DML only (T-31) |
| Runtime least privilege | Per-table grants for `booking_app` (no `DELETE` on `Bookings`/`Guests`, `SELECT` only on `Rooms`), `EXECUTE` only on named routines, `SECURITY INVOKER` by default; grant matrix asserted by an integration test ([ADR 0018](adr/0018-database-access-via-routines.md)) |
| Availability query | `available_rooms(hotelId, checkIn, checkOut)` SQL function, `NOT EXISTS` with `daterange &&`, served by the exclusion constraint's GiST index; plan verified by the DBA (F-12, ADR 0018) |
| Event stream ordering | unique `(StreamId, StreamVersion)` |

**Time (D-09, decided by Anton at G2 2026-12-06 - "UTC in DB, Hotels timezone in UI").**
Every instant (`timestamptz`: `CreatedAt`, `UpdatedAt`, `AuditLog.Timestamp`,
`OccurredAt`, `ErasedAt`, `ExpiresAt`) is stored and transported in **UTC**. Stay
dates `CheckIn` / `CheckOut` are **calendar dates** (`date`, no time and no zone)
in the hotel's local calendar. The SPA displays and validates dates in the
**hotel's** time zone, and the API applies the same rule: `checkIn >= today`
where "today" is the current date in the hotel's time zone, from `IClock`
(configuration `Hotel__TimeZone` for Hotel 1 until M7, then `Hotels.TimeZone`).
UI and API therefore agree regardless of the browser's or server's zone.

## 6. Service details

### 6.1 Booking (core, M1)

| Aspect | Detail |
|--------|--------|
| APIs (public, via gateway from M5) | `POST /api/auth/token`, `GET /api/rooms/availability`, `POST/GET/PUT/DELETE /api/bookings[/{id}]`, `GET /api/guests/{id}/bookings` (M1); `GET /api/guests/{id}/export`, `DELETE /api/guests/{id}` (M6); `GET/PUT /api/guests/{id}/preferences`, `GET /api/hotels` (M7); SignalR hub `/hubs/bookings` (M6) |
| APIs (internal, not routed by the gateway) | `GET /internal/guests/{id}/contact` (Notification), `GET /internal/rooms` (inventory bootstrap), `GET /internal/events?afterPosition=&limit=` (catch-up feed for rebuilding downstream read models), `GET /.well-known/jwks.json` (M5, token validators) - `/internal/*` requires a client-credentials service token ([ADR 0014](adr/0014-identity-and-access.md) section 6) |
| Publishes | `BookingCreated`, `BookingDatesChanged`, `BookingCancelled`, `GuestErased`, `RoomInventoryChanged` |
| Consumes | its own booking events on `booking.realtime-push` (fan-out to SignalR, M6) |
| Calls (sync) | Pricing quote (M5) through `IPricingProvider` with fallback to static $100 (D-05) - **direct** to `http://pricing-api:8080` on the internal network, never through the gateway; `PricingServiceClient` wraps a Kiota-generated C# client (D-15) ([ADR 0008](adr/0008-pricing-integration.md)) |
| Store | PostgreSQL `booking`, Redis `booking:` (M5) |

Internal structure (Clean Architecture, [ADR 0003](adr/0003-clean-architecture-in-services.md)):

```mermaid
flowchart TB
  subgraph Api["Booking.Api"]
    C["Controllers + ProblemDetails mapping"]
    H["SignalR BookingsHub - M6"]
    AU["JWT auth + policies"]
  end
  subgraph App["Booking.Application"]
    CMD["Command handlers<br/>CreateBooking, ChangeBooking, CancelBooking"]
    QRY["Query handlers<br/>SearchAvailability, GetBooking, GuestHistory"]
    PORTS["Ports<br/>IBookingRepository, IUnitOfWork,<br/>IPricingProvider, IAvailabilityCache,<br/>IClock, ICurrentUser, IMessagePublisher - M5"]
  end
  subgraph Dom["Booking.Domain"]
    AGG["Booking aggregate, Room, Guest"]
    VO["StayPeriod, Money"]
    DE["Domain events"]
  end
  subgraph Inf["Booking.Infrastructure"]
    EF["EF Core DbContext + Npgsql"]
    INT["SaveChanges interceptor<br/>audit, event store, outbox"]
    PRC["StaticPricingProvider - M1<br/>PricingServiceClient - M5"]
    RED["Redis cache - M5"]
    MT["Outbox publisher + RabbitMQ.Client - M5<br/>BuildingBlocks.Messaging"]
  end
  C --> CMD & QRY
  CMD --> AGG
  CMD --> PORTS
  QRY --> PORTS
  Inf -.->|implements| PORTS
  AGG --> VO & DE
```

### 6.2 Pricing (B-06, M5)

| Aspect | Detail |
|--------|--------|
| Responsibility | Quote a stay: per-night rate for a hotel + room type, applying opt-in rules. **Default output is $100/night** so A-02 and all mandatory tests hold. |
| API | `GET /api/prices/quote?hotelId&roomType&checkin&checkout[&guestId]` -> `{ currency, nights[ {date, rate, appliedRules[]} ], total, source }` (F-53). Two callers: **Booking, directly** on the internal network (east-west), and the **SPA via the gateway** route `/api/prices/*` (north-south, anonymous, `pricing-quote` rate limit - ADR 0014 matrix, ADR 0016). `guestId` (tier discount, F-71) is honoured only for booking-api's own token (`aud` `pricing-api`, scope `prices.member`); otherwise it is ignored (the gateway also strips `Authorization` on this route), so the public route cannot reveal a guest's tier. |
| Publishes | none (rates are queried, not broadcast - ADR 0008) |
| Consumes | `BookingCreated`, `BookingDatesChanged`, `BookingCancelled`, `RoomInventoryChanged` -> `OccupancyByNight`; `LoyaltyTierChanged` -> `MemberTiers` (tier discount, F-71); `GuestErased` -> tier forgotten (tombstone row without tier) |
| Store | PostgreSQL `pricing` |
| Failure mode | If Pricing is down, slow or its circuit is open, Booking prices at $100/night and records `PriceSource = Fallback` |

Implementation (F-53 part 2): `src/Pricing.Api`, one project with Domain / Application / Infrastructure / Endpoints
folders and an architecture test (ADR 0003). Rules are configuration (`Pricing:*`; events README: static until an admin
UI exists), all off by default; enabled percentages are summed per night, never compounded, with a floor of 10 % of the
base rate. Occupancy is computed per request from two projections instead of an `OccupancyByNight` table:
`BookedStays` (one row per booking: hotel, room type, dates, cancelled flag, stream version; no guest id or amount),
updated from the three booking events only when the event's stream version is newer, so no inbox table is needed and
reordered queues are harmless; and `RoomInventory`, loaded from booking-api `GET /internal/rooms` at start and every
10 minutes (scope `rooms.read`, Kiota client; booking does not publish `RoomInventoryChanged` yet, rooms are seed data).
Stays are purged a week after check-out (`StayCleanup`, hourly; retention 7 days, no personal data). The broker consumer and the inventory load are on only when configured (P3);
the occupancy rule refuses to start without both. pricing-api joins the `edge` network as the gateway's upstream and
`internal` for booking-api, the database and the broker.

Member price (F-71 part 2):
- **Projection.** `MemberTiers` (guest id, tier, member stream version, erased flag; no other data) is fed by
  `pricing.loyalty-tier-changed.v1` (bound to `loyalty.events`; the `pricing` broker user may read that exchange) and
  `pricing.guest-erased.v1`. A tier change applies only when its version in `member-{guestId}` is newer; an unknown
  tier is stored as none. `GuestErased` turns the row into a tombstone (no tier, `Erased`), also for a guest without a
  row, so a change still in loyalty's outbox cannot bring the tier back. `pricing_app` has no DELETE on the table.
- **Rule.** `Pricing:Loyalty` (off by default; `PRICING_LOYALTY_RULE`, on in `deploy/full.env`): Silver -2 %, Gold
  -5 %, Platinum -10 %, the same benefits loyalty-api publishes, summed with the other rules (`loyalty:{tier}` in
  `appliedRules`). It refuses to start without the broker and `Jwt:JwksUrl`.
- **Who may ask.** Only booking-api, east-west: its token (signed by booking-api itself, audience `pricing-api`, `sub`
  `client:booking-api`, scope `prices.member`, 5 minutes, cached) is validated by pricing-api against booking-api's
  JWKS (pinned ES256, issuer, audience, lifetime), and only when the request has a `guestId`. Everyone else, user
  tokens included (the guest sees their member price on the booking it is charged to), anonymous callers and invalid
  tokens get the public price, the same answer as without `guestId`. A malformed `guestId` is a 400.
- **booking-api.** `IPricingProvider.QuoteAsync` takes the guest: create and change pass the booking's guest, search
  passes none (search prices stay public and cacheable, ADR 0013). The charged `TotalAmount` is the member price; loyalty
  then earns points on what was paid. The static and fallback prices have no discount (RR-37).

Booking side (F-53 part 3): with `PricingService:BaseUrl` set (`PRICING_URL`, full mode) booking-api calls
`GET /api/prices/quote` directly through a Kiota client generated from `pricing-api.yaml`, inside the standard resilience
pipeline (attempt 300 ms, total 1 s, 2 retries with exponential backoff and jitter, circuit breaker at 50 % over 30 s);
`FallbackPricingProvider` turns any failure or implausible quote into the static rate with `PriceSource = Fallback`,
one Warning (event 5231) and `pricing_fallback_total{reason}`. Search asks once per room type in the result (at most
three, in parallel) and caches the result as before (ADR 0013); create and change always ask afresh. `Bookings.PriceSource`
(migration `AddPriceSource`) and the `priceSource` of `booking-created` / `booking-dates-changed` carry the source.

### 6.3 Notification (B-07, M5)

| Aspect | Detail |
|--------|--------|
| Responsibility | Turn booking/loyalty facts into e-mails (templates EN/HE), send via SMTP to Mailpit, keep a send log |
| API | none public; `/health/*` only |
| Publishes | none |
| Consumes | `BookingCreated` (confirmation), `BookingDatesChanged` (change), `BookingCancelled` (cancellation), `LoyaltyTierChanged` (tier upgrade), `GuestErased` (purge log rows for the guest) |
| Calls (sync) | `GET /internal/guests/{id}/contact` on Booking at send time with a service token, through a Kiota-generated C# client from Booking's internal OpenAPI document (D-15) (timeout + retry; on failure the message is redelivered). `404/410` -> guest erased -> notification skipped. Contact data is held in memory only for the send. |
| Store | PostgreSQL `notification` (`Notifications` keyed by `SourceEventId` unique - doubles as idempotency) |

Implementation (F-52): `src/Notification.Worker`, one project with Domain / Application / Infrastructure folders and an
architecture test (ADR 0003). The send log holds ids, kind, outcome and languages only. Every e-mail carries all
configured languages (`Notification:Languages`, default `en,he`): English first, then Hebrew right-to-left, because
booking-api keeps no language preference per guest. The inbox row is claimed first and committed with the log row after
SMTP accepted the message; a crash between the two can repeat one e-mail (at-least-once), never a log row.
`notification.guest-erased.v1` and `notification.loyalty-tier-changed.v1` are declared with F-62 and F-71.
Retention: `ProcessedMessages` rows are purged after 30 days by a background job. `Notifications` rows are kept until
the guest is erased; `notification_app` has `SELECT, INSERT` only on that table today, so F-62 must add the `DELETE`
grant (new migration) together with the `GuestErased` consumer.

> F-52 names the trigger `BookingConfirmed`; in the contract it is
> **`BookingCreated`** (a created booking is `Confirmed` - there is no pending
> state in scope). If a payment/pending step is ever added, `BookingConfirmed`
> becomes a separate event. **Ruled at consolidation:** `BookingCreated` is the
> name in every document; the F-52 wording is a product follow-up.

### 6.4 Analytics (B-15, M6)

| Aspect | Detail |
|--------|--------|
| Responsibility | Staff/Admin dashboard data (F-68): occupancy % per day, bookings and cancellations over time, revenue by room type, date-range filter, per hotel |
| API | `GET /api/analytics/occupancy?hotelId&from&to`, `GET /api/analytics/bookings/trend?from&to&interval=day`, `GET /api/analytics/revenue?from&to&groupBy=roomType` (Staff/Admin) |
| Publishes | none |
| Consumes | `BookingCreated`, `BookingDatesChanged`, `BookingCancelled`, `RoomInventoryChanged` |
| Store | PostgreSQL `analytics` - `BookingFacts` upserted per booking (last applied `streamVersion` stored, older events ignored), `RoomInventory`, `OccupancyDaily` materialised view |
| Rebuild | Truncate and replay from Booking's `/internal/events` feed, then resume the queue |

Implementation (F-68): `src/Analytics.Api`, one project with Domain / Application / Infrastructure / Endpoints folders
and an architecture test (ADR 0003), contract `docs/api/analytics-api.yaml`. As built, it differs from the design above
in four places:

- **No `OccupancyDaily` view.** Occupancy is computed per request from `BookingFacts` (active stays overlapping the
  range, filtered index `IX_BookingFacts_ActiveStays`) and the count of sellable rooms. A range is at most 366 days and
  one hotel has tens of rooms, so this stays in milliseconds; the view is the next step if a range or a hotel grows.
- **No rebuild yet.** Booking has no `/internal/events` feed, so bookings made before the `analytics.*` queues existed
  (seed data included) are not counted. The feed and a replay come with a follow-up; until then the dashboard counts
  from the first event it received.
- **`RoomInventoryChanged` is not consumed** because Booking does not publish it yet. Like Pricing, analytics-api
  reloads the room list every 10 minutes from `GET /internal/rooms` (`rooms.read`, client `analytics`).
- **One-time facts survive reordering.** The three queues are independent, so a cancellation can arrive before the
  creation. The stream version decides the current state (dates, room type, total, cancelled); the booking time and the
  cancellation time are kept from whichever event carries them, so the trend counts both however they arrive.

Days are hotel days (`Analytics:TimeZone`, default `Asia/Jerusalem`). Revenue is the booked total spread evenly over the
nights inside the range, per room type and currency, cancelled bookings excluded. Staff see only the hotels in their
`hotel_ids` claim (none when the claim is missing or malformed, F-72); a report without `hotelId` defaults
to the Staff member's first hotel; Admin sees every hotel. Every response is `Cache-Control: no-store`,
and calls are limited per user (60 a minute). `BookingFacts` hold no guest id or other personal data. analytics-api runs
only in full mode (compose profile `analytics`/`full`, option B); in core mode the dashboard says the service is not
running.

### 6.5 Loyalty (B-09, M7)

| Aspect | Detail |
|--------|--------|
| Responsibility | Points per paid night (10 pts per $1 of `TotalAmount`), pending until the stay ends, reversed on cancellation; tiers Silver / Gold / Platinum with benefits (late checkout flag, discount applied by Pricing) |
| API | `GET /api/loyalty/tiers`, `GET /api/loyalty/members/{guestId}`, `GET /api/loyalty/members/{guestId}/ledger`, `GET /api/loyalty/members/{guestId}/export` (GDPR), `POST /api/loyalty/members/{guestId}/adjustments` (Admin) |
| Publishes | `LoyaltyTierChanged` (own outbox) |
| Consumes | `BookingCreated` (earn, pending), `BookingDatesChanged` (adjust by delta), `BookingCancelled` (reverse), `GuestErased` (pseudonymise member, keep ledger totals) |
| Store | PostgreSQL `loyalty`; `PointsLedger` unique on `(SourceEventId)` -> replays cannot double-credit |

Implementation (F-71): `src/Loyalty.Api`, one project with Domain / Application / Infrastructure / Endpoints folders
and an architecture test (ADR 0003), contract `docs/api/loyalty-api.yaml`, event `LoyaltyTierChanged`
(`docs/architecture/events/loyalty-tier-changed.v1.schema.json`). As built:

- **Earning.** `floor(TotalAmount x 10)` points per booking (the event total; there is no payment flow, RR-33). A
  booking's points are **pending** until its check-out day in the hotel zone (`Loyalty:TimeZone`, default
  `Asia/Jerusalem`) and **posted** from then on. `BookingDatesChanged` moves them by the difference of the totals,
  `BookingCancelled` takes them all back, before or after the stay.
- **Per-booking state** (`BookingAccruals`): the three queues are independent, so events of one booking can arrive out
  of order. The highest stream version wins; an older or duplicate event changes nothing, and a cancelled booking never
  earns again. Each applied event writes one ledger entry with the change of the booking's points (`Earn`, `Adjust`,
  `Reverse`), keyed by the event id (`SourceEventId`, unique).
- **Tiers** (`TierRules`, seeded): Silver from 5,000 posted points (2 %), Gold from 10,000 (5 %, late checkout),
  Platinum from 25,000 (10 %, late checkout). The tier follows the posted balance, up and down. A change is written to
  loyalty's own outbox in the same transaction and relayed to `loyalty.events` as `LoyaltyTierChanged` (stream
  `member-{guestId}`), only when RabbitMQ is configured. notification-worker e-mails promotions (EN + HE); pricing-api
  applies the discount to the member's bookings (section 6.2).
- **Posting job.** Every 5 minutes (`Loyalty:PostingInterval`) loyalty-api recomputes members whose next pending stay
  has ended (`Members.NextPostingOn`, filtered index), so points post and tiers move without a booking event.
- **Admin adjustments** (`POST /api/loyalty/members/{guestId}/adjustments`): signed points with a coded reason
  (`Goodwill`, `Correction`), at most 1,000,000 either way, never below a zero balance (409 `insufficient_points`);
  the ledger stores the role, the security log the actor id (RR-34).
- **Reads.** `GET /api/loyalty/tiers` and the member, ledger (paged, newest first, pending flag per entry) and export
  routes. A Guest reads their own member only (403 otherwise); Staff read any member; the export is the owner's or an
  Admin's (3 per hour). A guest who never earned reads as a member with zero points. Every response is `no-store`.
- **Erasure.** `GuestErased` (`loyalty.guest-erased.v1`) pseudonymises the member: tier and pending gone, later events
  ignored, reads answer 404 `member_erased`. The ledger stays as ids and amounts, like the bookings (RR-11). The
  booking export does not include loyalty yet (RR-35).

loyalty-api runs only in full mode (compose profile `loyalty`/`full`, option B); in core mode the loyalty page says the
service is not running. The SPA's page is `/guest/:id/loyalty`, linked from the guest page.

### 6.6 Guest preferences (B-08, M7) and multi-property (B-10, M7) - Booking modules

| Module | Data | API | Events |
|--------|------|-----|--------|
| Preferences | `GuestPreferences` (1:1 with `Guests`) | `GET/PUT /api/guests/{id}/preferences` (owner or staff) | none - no other service needs them (YAGNI); included in GDPR export/erasure |

*F-70 as built:* folders `Preferences` in Booking.Domain / Application / Infrastructure / Api; the guest writes their own (PUT replaces all, saving nothing deletes the row), Staff read only for a guest with a booking that is not cancelled and checks out at most 30 days before today, Admins read; codes only (room type, floor Low/Middle/High, bed King/Queen/Twin, 8 dietary codes), dietary data only with consent; shown to Staff on `/booking/:id` and pre-filling the `/search` room filter (preferred room type, when the visit starts without filters). `BedType` and `Floor` are guest wishes shown to Staff: rooms have no bed or floor attribute to match yet.
| Multi-property | `Hotels`; `HotelId` (default 1) on `Rooms`, `Bookings` | `GET /api/hotels`; optional `hotelId` query/body field on existing endpoints, default `1` | `hotelId` is in every booking event **from v1**, so consumers need no new version in M7 |

*F-72 as built (part 1):* `Hotels` (Id, Name, City, TimeZone) seeded with the Grand Hotel (1, Tel Aviv) and the Red Sea
Resort (2, Eilat, rooms 13-20 numbered 101-302 like the Grand Hotel's, since numbers are unique per hotel). Both are in
`Asia/Jerusalem`, the zone Analytics and Loyalty use for hotel days (RR-40). `GET /api/hotels` is anonymous and cached
for 5 minutes; booking-api keeps the catalogue in memory for 5 minutes (`HotelDirectory`). `hotelId` is optional on
`GET /api/rooms/availability` and `POST /api/bookings` (the Grand Hotel when absent, so mandatory behaviour is
unchanged), and filters `GET /api/guests/{id}/bookings` (every hotel when absent: a guest's history is theirs). Calls on
a booking by id take the hotel from the booking, and a booking never moves to another hotel (a room of another hotel is
`room_not_found`). An unknown `hotelId` is a 400 `unknown_hotel` on the field. "Today" in the date rules is the
booking's hotel's (`IHotelClock.TodayForAsync`, `Hotels.TimeZone`); `Hotel:TimeZone` stays the default zone for rules
without a hotel and for a hotel whose zone the runtime does not know. The database enforces that a booking's hotel is
its room's (`FK_Bookings_Rooms_RoomId_HotelId` to `AK_Rooms_Id_HotelId`). Availability cache keys and tags were per hotel
from F-60, Pricing quotes and its occupancy per hotel from F-53, and every booking event carries `hotelId` from v1, so
those needed no change.

### 6.7 Gateway (B-02, M5)

Single entry point (`/api/*`, `/hubs/*`). Route table: `/api/auth|rooms|bookings|guests|hotels` and `/hubs` -> Booking;
`/api/analytics` -> Analytics (M6); `/api/loyalty` -> Loyalty (M7); `/api/prices` -> Pricing (anonymous, rate limited).
`/internal/*`, `/.well-known/*`, `/health/*` detail, `/metrics` and `/swagger` are **never** routed. Edge concerns (TLS, headers, rate limiting, identity-header stripping, correlation-id
injection) are in [ADR 0010](adr/0010-api-gateway-yarp.md) and [ADR 0016](adr/0016-edge-protection-rate-limiting-and-headers.md).
**East-west calls (Booking -> Pricing, Notification -> Booking) go service to
service on the internal network, not through the gateway** - ruled at
consolidation (Q2 closed): the gateway is north-south only.

## 7. Key flows

### 7.1 Create booking (target topology, M5+)

In M1 the same use case runs with `StaticPricingProvider`, no cache and no
broker: steps marked *M5* are simply absent, and the outbox/event-store inserts
are not yet there. The application layer does not change.

```mermaid
sequenceDiagram
  autonumber
  actor G as Guest SPA
  participant GW as Gateway YARP
  participant BK as Booking API
  participant PR as Pricing API
  participant DB as Booking DB
  participant OB as Outbox relay
  participant MQ as RabbitMQ
  participant NT as Notification
  participant AN as Analytics
  participant LY as Loyalty
  participant MP as Mailpit

  G->>GW: POST /api/bookings - Bearer JWT, Idempotency-Key, X-Correlation-ID
  GW->>BK: forward
  BK->>BK: validate JWT and body - 400 or 401
  BK->>DB: idempotency lookup by key and user - M5
  opt key already completed - request ends here
    DB-->>BK: stored response
    BK-->>G: replay stored 201
  end
  BK->>DB: load room - 404 if unknown or inactive
  BK->>PR: GET /api/prices/quote direct, not via gateway - 300 ms per attempt, 1 s total, retry with jitter, circuit breaker
  alt quote returned
    PR-->>BK: nightly breakdown and total
  else timeout, error or circuit open
    BK->>BK: fallback total = nights x 100 USD, PriceSource Fallback
  end
  BK->>DB: BEGIN
  BK->>DB: INSERT Bookings - exclusion constraint checks overlap
  BK->>DB: INSERT BookingEvents, AuditLog projection, OutboxMessage, IdempotencyKeys
  alt SQLSTATE 23P01 exclusion violation
    DB-->>BK: error, ROLLBACK
    BK-->>G: 409 ProblemDetails room-unavailable
  else success
    BK->>DB: COMMIT
    BK-->>G: 201 Created, Location /api/bookings/id
    BK->>BK: after commit - HybridCache RemoveByTag for touched month tags, ADR 0013
  end
  OB->>DB: poll undelivered outbox rows
  OB->>MQ: publish BookingCreated v1 to topic exchange booking.events, key booking-created.v1
  MQ-->>OB: publisher confirm
  OB->>DB: set PublishedAt
  par fan-out
    MQ->>NT: notification.booking-created.v1
    NT->>NT: inbox check on eventId
    NT->>BK: GET /internal/guests/id/contact
    NT->>MP: SMTP confirmation email
  and
    MQ->>AN: analytics.booking-created.v1
    AN->>AN: upsert BookingFacts if streamVersion is newer
  and
    MQ->>LY: loyalty.booking-created.v1
    LY->>LY: insert pending points - unique SourceEventId
  end
```

### 7.2 Availability search with cache-aside (M5+, ADR 0013)

Caching follows [ADR 0013](adr/0013-availability-caching-redis.md) (cloud
architect; it supersedes the per-hotel generation counter first assumed here):
`HybridCache` with L1 in-process memory (10 s) and L2 Redis (60 s), +/- 10 %
jitter; key `avail:v1:h{hotelId}:{checkin}:{checkout}:{filterHash}`; tags
`avail:h{hotelId}` and one `avail:h{hotelId}:m{yyyy-MM}` per month the stay
touches. After a create / change / cancel **commits**, Booking removes the month
tags of the old **and** new date ranges in-process (no broker needed). The
generation counter stays only as ADR 0013's fallback design.

```mermaid
sequenceDiagram
  autonumber
  actor G as Guest SPA
  participant GW as Gateway YARP
  participant BK as Booking API
  participant L1 as HybridCache L1 memory
  participant RD as Redis L2
  participant DB as Booking DB read schema
  participant PR as Pricing API

  G->>GW: GET /api/rooms/availability?checkin and checkout - anonymous
  GW->>GW: edge rate limit - 429 with Retry-After
  GW->>BK: forward
  BK->>BK: validate dates - 400 ValidationProblemDetails
  BK->>L1: GetOrCreate avail key
  alt L1 hit, max 10 s old
    L1-->>BK: cached result
  else L1 miss
    L1->>RD: GET key, check tag invalidations
    alt L2 hit, max 60 s old
      RD-->>BK: cached result
    else miss or Redis unavailable - stampede-protected factory
      BK->>DB: rooms Active and not in RoomNightOccupancy for the nights
      DB-->>BK: free rooms
      BK->>PR: quote per distinct room type, max 3 parallel, with fallback
      PR-->>BK: totals or fallback 100 per night
      BK->>RD: SET key with tags - best effort
    end
  end
  BK-->>G: 200 rooms with nightly rate and total

  Note over BK,RD: After a booking create, change or cancel commits, Booking calls RemoveByTag for every month tag of the old and new stay
```

Redis is an optimisation, never a dependency: a Redis failure degrades to the
database query (logged and metered), it never fails the search.

## 8. Consistency strategy

### 8.1 Double-booking prevention, end to end

| Layer | Mechanism | Guarantees |
|-------|-----------|-----------|
| SPA | Shows only rooms returned by search; on `409 room-unavailable` shows "Room no longer available" and refreshes results | UX only |
| Search (read side, cache) | Advisory: may be up to one TTL stale | Nothing - by design |
| Application | `Booking.Create` validates `StayPeriod` (dates, max 30 nights) and pre-checks overlap for a friendly error | Fast failure in the common case |
| **Database** | **Exclusion constraint** on `(RoomId, daterange [CheckIn, CheckOut))` for non-cancelled rows; mapped from SQLSTATE `23P01` to **409** | **The guarantee** - holds under any concurrency, any number of API replicas |
| Updates / cancels | `xmin` optimistic concurrency token -> `DbUpdateConcurrencyException` -> **409 concurrency-conflict** | No lost updates |
| Proof | Integration test fires N parallel creates for the same room/dates on Testcontainers PostgreSQL; asserts exactly one 201 | F-13 acceptance |

Details and rejected alternatives: [ADR 0005](adr/0005-double-booking-prevention.md).

### 8.2 Idempotency

| Where | Key | Mechanism | Milestone |
|-------|-----|-----------|-----------|
| `POST /api/bookings` | `Idempotency-Key` header (UUID) scoped to the user | `IdempotencyKeys` row written in the booking transaction; same key + same body -> stored response replayed; same key + different body -> `422`; TTL 24 h | **Built in F-52** (D-08). Racing retries: the loser's save fails on the key (or on the booking's nights) and it replays the winner's committed response. "Same body" = SHA-256 of room, dates and guest id. The caller is authorised before a replay, and the replay returns the booking as it is now (T-61). Expired keys are deleted hourly (`IdempotencyKeyCleanup`); `booking_app` has SELECT, INSERT, DELETE, no UPDATE |
| `DELETE /api/bookings/{id}` | resource id | Cancelling a cancelled booking -> `204` (F-15) | M1 |
| `PUT /api/bookings/{id}` | full-state replacement | Re-sending the same body yields the same state | M1 |
| Event consumers | `eventId` | In-house inbox (`ProcessedMessage`, PK `EventId` + consumer, same transaction as the effect) + natural unique keys (`SourceEventId`) | M5 |
| Out-of-order events | `streamVersion` | Read models store last applied version per booking and ignore older events | M5 |

### 8.3 Transactional outbox and messaging

Integration events are written to `OutboxMessage` **in the same transaction**
as the booking row, the event-store append and the audit row; an in-house
`OutboxPublisher` background service (official `RabbitMQ.Client`, publisher
confirms, retry with backoff) publishes them to RabbitMQ afterwards - no
MassTransit (Anton, 2026-12-06). Result: no event
without a committed booking, no committed booking without an event, delivery
**at least once** - so every consumer is idempotent. Details: [ADR 0006](adr/0006-async-messaging-with-outbox.md),
event contracts: [`events/README.md`](events/README.md), described for the transport in
[`../api/asyncapi.yaml`](../api/asyncapi.yaml) ([ADR 0019](adr/0019-asyncapi-event-contracts.md)).

### 8.4 Consistency boundaries

| Boundary | Consistency | Typical lag | Notes |
|----------|-------------|-------------|-------|
| `Bookings` + `BookingEvents` + `AuditLog` + `OutboxMessage` + `IdempotencyKeys` | **Strong** (one PostgreSQL transaction) | 0 | R-14 "same transaction" preserved after event sourcing |
| Booking read models (`read.*`) | **Strong** - projected inline in the same transaction | 0 | Async only during a rebuild (ADR 0007) |
| `GET /api/bookings/{id}` | Strong - reads the write model | 0 | Read-your-writes after create / update |
| Availability cache (HybridCache L1 + Redis L2) | Eventual: tag invalidation after commit; another instance's L1 may lag up to 10 s; 60 s TTL is the safety net | <= 10 s | Search is advisory; create is authoritative (409) |
| Notification, Analytics, Loyalty, Pricing occupancy | **Eventual** via outbox + RabbitMQ | sub-second normally; minutes if a consumer is down | Messages wait durably in queues |
| SignalR push (M6) | Eventual, best effort | sub-second | Client re-fetches on reconnect, so missed pushes self-heal |
| Pricing quote vs. booked price | Quote is re-requested at booking time; the booking stores the price actually charged | - | Search price is indicative; no quote locking in scope |

**Sagas:** none needed. No business transaction spans services with a
compensating step: loyalty reversal on cancel is an ordinary reaction to
`BookingCancelled`, and pricing is a synchronous query with a local fallback.
GDPR erasure (`GuestErased`) is fire-and-forget with idempotent handlers; each
service confirms completion in its logs/metrics (a tracking saga is an option
if auditors ever require proof per service - out of scope).

## 9. Open questions (closed at G2)

All questions closed: G2 approved by Anton on 2026-12-06; outcomes are in the
[decisions table](README.md#decisions-requiring-anton-at-g2).

| # | Question | Proposal | Status |
|---|----------|----------|--------|
| Q1 | Implement `Idempotency-Key` in M1 (F-13) or M5? | M5 with the outbox; the header is documented as optional and ignored before | **Decided by Anton at G2 2026-12-06 (D-08):** M5 with the outbox |
| Q2 | F-53 says Booking calls Pricing *via the gateway*. | Direct internal call (gateway is north-south only); avoids a second hop and an edge dependency for internal traffic | **Ruled:** direct call; gateway exposes `/api/prices/*` to the SPA only. F-53 wording is a product follow-up |
| Q3 | Dietary restrictions may reveal health or religion (GDPR special category). | Store as coded values, encrypt at rest or keep free text out; include in export/erasure | Covered by threat model T-20 / RR-14 - **accepted by Anton at G2 2026-12-06 (D-11)**; dietary data stored as coded values, no free text |
| Q4 | Service-to-service auth for `/internal/*`. | Network isolation + a client-credentials JWT from the mock issuer | **Ruled:** client-credentials service token (`aud=booking-internal`) on every `/internal/*` call, because the contact endpoint returns PII ([ADR 0014](adr/0014-identity-and-access.md) section 6) |
| Q5 | "Today" for `checkIn >= today` | Evaluated in the hotel's time zone (`Hotels.TimeZone`, default config value for Hotel 1) | **Decided by Anton at G2 2026-12-06 (D-09):** "UTC in DB, Hotels timezone in UI" - timestamps in UTC, stay dates as calendar dates, UI and API both use the hotel-zone "today" (section 5) |
| Q6 | MassTransit licensing: v9 is commercial; v8 (Apache 2.0) security patches were announced only through 2026. | Superseded by the human decision | **Decided by Anton 2026-12-06 (D-01): no MassTransit** - official `RabbitMQ.Client` + in-house outbox/inbox, Wolverine (MIT) as fallback ([ADR 0006](adr/0006-async-messaging-with-outbox.md)) |
| Q7 | MediatR is moving to a commercial licence. | Hand-written command/query handler interfaces + DI decorators ([ADR 0003](adr/0003-clean-architecture-in-services.md)); no mediator library | **Decided by Anton at G2 2026-12-06 (D-02):** no MediatR; hand-written handlers |

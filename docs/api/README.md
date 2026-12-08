# API contracts

> **Owner:** `arch-software-architect` with `dev-tech-leader` - **Status:** Approved at gate **G2** by Anton, 2026-12-06

| Artifact | Scope |
|----------|-------|
| [`openapi.yaml`](openapi.yaml) | OpenAPI 3.1 **draft** of the Booking service mandatory API (R-05..R-10 + `POST /api/auth/token`). Contract-first: the API serves this file with Swagger UI at `/swagger` in Development (F-31) and, opt-in, in the compose stack with `SWAGGER_UI=true` (F-40), and `ApiDocsTests` fails when a mapped route and the file disagree. |
| [`booking-internal.yaml`](booking-internal.yaml) | OpenAPI 3.1 contract of booking-api's service-to-service endpoints (`/internal/*`, F-52): client-credentials token and guest contact. Never in `openapi.yaml`, never routed by the gateway; `ApiDocsTests` checks it against the mapped `/internal/*` routes; consumers generate Kiota C# clients from it (D-15). |
| [`asyncapi.yaml`](asyncapi.yaml) | AsyncAPI 3.0 **draft** of the integration events (M5+): RabbitMQ server, topic exchanges and routing keys, consumer quorum queues, retry and dead-letter queues, `send` / `receive` operations per service, AMQP bindings, headers (`X-Correlation-ID`, `traceparent`, `x-event-version`, ...) and `correlationId`. Payloads are `$ref`s to the JSON Schemas below ([ADR 0019](../architecture/adr/0019-asyncapi-event-contracts.md)). |
| [`../architecture/events/`](../architecture/events/README.md) | Integration event JSON Schemas (M5+) - single source of payload truth; catalogue, envelope, versioning |

## Tooling (CI)
- `contracts-lint` job: OpenAPI lint of `openapi.yaml` and `booking-internal.yaml` (F-52), and `asyncapi validate asyncapi.yaml`
  (pinned `@asyncapi/cli`); fails the PR. From M5, contract tests validate producer
  samples against the schemas and a topology test compares RabbitMQ with `asyncapi.yaml`.
- HTTP client generation: Orval for the React SPA ([ADR 0009](../architecture/adr/0009-frontend-architecture.md));
  **Kiota C#** for typed .NET service-to-service clients from M5 (**D-15**, approved by Anton
  at G2 2026-12-06, [ADR 0008](../architecture/adr/0008-pricing-integration.md)). Each provider
  publishes its own OpenAPI document that consumers generate from: `pricing-api.yaml`
  (pricing-api, F-53), [`analytics-api.yaml`](analytics-api.yaml) (analytics-api, F-68; the SPA's Orval client), [`loyalty-api.yaml`](loyalty-api.yaml) (loyalty-api, F-71; the SPA's Orval client) and [`booking-internal.yaml`](booking-internal.yaml) (booking `/internal/*`, F-52, present), added next
  to this file when those features land and linted by the same `contracts-lint` job;
  `/internal/*` paths never go into the public `openapi.yaml`.
- Time (D-09): timestamps are UTC; "today" in date rules is the hotel's time zone
  (see the conventions in `openapi.yaml`).

## Contract rules
Event compatibility rules: [`events/README.md` section 3](../architecture/events/README.md#3-versioning-and-compatibility).
The rules below are for HTTP.
- **Backwards compatible by default:** new optional fields, new endpoints and new optional
  query parameters are fine. Removing/renaming fields, tightening validation or changing
  status-code semantics is breaking and needs an ADR plus a versioned path (`/api/v2/...`).
- Clients must tolerate unknown enum values (`status`, `roomType`) and unknown fields.
- Errors are always `application/problem+json` with `traceId` and a stable `code`.
- Status-code decisions in this draft: `409` for every state conflict (overlap
  `room_unavailable`, cancelled/started booking `booking_not_modifiable`, lost update
  `concurrency_conflict`); `422` only for `Idempotency-Key` reuse; unknown room in a body -> `404 room_not_found`.

## Planned endpoints (later milestones, additive - not in the draft yet)

| Milestone | Feature | Endpoint | Service | Notes |
|-----------|---------|----------|---------|-------|
| M4 | F-41 | `GET /health/live`, `GET /health/ready` | every service | Not under `/api`; not routed publicly by the gateway except for probes |
| M5 | F-53 | `GET /api/prices/quote?hotelId&roomType&checkin&checkout[&guestId]` | Pricing | Called by Booking **directly** (internal network) and by the SPA via the gateway (anonymous, rate limited); `guestId` honoured only for the guest themself or a service token; per-night breakdown, `source`; default $100/night |
| M5 | F-54 | `GET /api/bookings/{id}/history` | Booking | Replayed event stream of one booking (owner/staff) |
| M6 | F-61 | `GET /api/rooms/availability?...&roomType&minPrice&maxPrice` | Booking | New optional query params (done: `roomType` repeatable, inclusive bounds on `nightlyRate`) |
| M6 | F-62 | `GET /api/guests/{id}/export`, `DELETE /api/guests/{id}` | Booking (+ `GET /api/loyalty/members/{id}/export` in M7) | Export JSON; erase = anonymise PII, keep bookings/audit, publish `GuestErased` |
| M6 | F-66 | SignalR hub `/hubs/bookings` (message `BookingStatusChanged`) | Booking | Done: any signed-in role, WebSockets only; JWT via `access_token` query string on the hub path only; server-to-client `BookingStatusChanged { bookingId, status, version }` (no client methods); group from the token (`guest:{id}`, `staff:{hotelId}`, `staff:all`); max 5 connections per user (429); closed when the token expires |
| M6 | F-68 | `GET /api/analytics/occupancy`, `/api/analytics/bookings/trend`, `/api/analytics/revenue` | Analytics | Staff/Admin |
| M7 | F-70 | `GET/PUT /api/guests/{id}/preferences` | Booking | Done: guest reads and writes their own; Staff read for a guest with a current or recent stay, Admin read (no consent time for either); coded values only, dietary data needs `dietaryConsent`; `no-store`, 60/min per user |
| M7 | F-71 | `GET /api/loyalty/tiers`, `GET /api/loyalty/members/{guestId}`, `/ledger`, `/export`; `POST /api/loyalty/members/{guestId}/adjustments` | Loyalty | Done: member and ledger owner or staff; export owner or Admin; adjustments Admin (coded reason, no debit below zero) |
| M7 | F-72 | `GET /api/hotels`; optional `hotelId` (default `1`) on availability and create, optional filter on guest bookings | Booking | Part 1 done: anonymous hotel list (cached 5 min), `unknown_hotel` on an unknown id, a room of another hotel is `room_not_found`; `hotelId` in every `Booking`. Mandatory behaviour unchanged |
| M5 | internal | `GET /internal/guests/{id}/contact`, `/internal/rooms`, `/internal/events?afterPosition&limit`, `/.well-known/jwks.json` | Booking | Service-to-service only, never routed by the gateway; `/internal/*` needs a client-credentials service token ([ADR 0014](../architecture/adr/0014-identity-and-access.md)) |

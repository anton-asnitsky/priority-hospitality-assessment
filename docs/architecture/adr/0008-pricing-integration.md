# ADR 0008 - Pricing integration

- **Status:** Accepted (G2, 2026-12-06) - D-05 fallback approved; D-15 (C#) Kiota-generated client behind the port approved
- **Date:** 2026-12-06 (amended at G2 the same day)
- **Deciders:** `arch-architecture-lead` (approver), `arch-software-architect` (author), `arch-cloud-architect` (resilience), `dev-tech-leader`
- **Traces:** A-02, R-05, R-06, R-08, B-06, B-09, B-23; F-12, F-13, F-14, F-53, F-71

## Context and problem statement

Mandatory scope prices every room at $100 per night (A-02). Bonus B-06 adds a
Pricing microservice with dynamic rules (season, occupancy) and F-71 adds
loyalty-tier discounts. Booking needs a price at two moments: when listing
availability (indicative) and when creating/changing a booking (charged amount
stored in `TotalAmount`). Pricing must never make booking unavailable, and all
mandatory tests must keep passing when Pricing is absent or down.

## Decision drivers

- Mandatory scope works with no Pricing service
- Booking availability not coupled to Pricing availability
- The amount stored on the booking is explainable (which source produced it)
- Dynamic prices depend on live occupancy -> need per-request computation
- Simple to operate and to test

## Considered options

1. **Synchronous HTTP quote with timeout, retry with jitter, circuit breaker and fallback to the static $100 rate**
2. Price-as-event: Pricing publishes rate tables (`RatesChanged`); Booking keeps a local copy and prices locally
3. Synchronous call without fallback (fail the booking if Pricing is down)
4. Pricing logic as a library inside Booking

| Option | Pros | Cons |
|--------|------|------|
| 1 | Always the current rule set; Pricing owns all rules; fallback keeps booking available; trivial to swap behind `IPricingProvider` | Network hop on create (and search, mitigated by cache); fallback may undercharge during an outage |
| 2 | No runtime dependency; fast | Occupancy rules need *current* occupancy -> rate tables go stale; duplicates pricing logic in Booking; complex invalidation |
| 3 | Always "correct" price | Pricing outage = booking outage; violates the project rule on sync calls |
| 4 | No network | Not a microservice (fails B-06 intent); couples release cycles |

## Decision outcome

**Chosen: option 1.** Option 2 is kept as a documented evolution if Pricing
latency ever becomes a problem (rates for non-occupancy rules could be pushed
and cached, with the sync call reserved for occupancy surcharges).

- **Port:** `IPricingProvider.QuoteAsync(hotelId, roomType, stay, guestId?, ct)`
  returning `Quote(total, nightly[], currency, source)`.
  - M1-M4: `StaticPricingProvider` - `nights x 100 USD`, `source = Static`.
  - M5+: `PricingServiceClient` (Infrastructure adapter implementing the port)
    wraps a **Kiota-generated C# client** (D-15, decided at G2 2026-12-06) and is
    itself wrapped by a `FallbackPricingProvider` decorator that returns the
    static quote with `source = Fallback` on timeout, 5xx, open circuit or
    invalid response. Generated types never leave Infrastructure; the adapter
    maps them to the domain `Quote`.
- **Generated client (D-15):** `Microsoft.Kiota.Bundle` (MIT); the client is
  generated from the **provider-owned OpenAPI document** of pricing-api
  (`docs/api/pricing-api.yaml`, produced and contract-tested by pricing-api in
  F-53; the same rule applies to booking's `/internal/*` document
  `docs/api/booking-internal.yaml` consumed by notification-worker in F-52), regenerated in CI with a no-diff check. The Kiota request
  adapter is built on an `HttpClient` from `IHttpClientFactory`, so the
  resilience pipeline below stays the only retry layer: **Kiota's `RetryHandler`
  and `RedirectHandler` are not attached** (only header-inspection / user-agent
  handlers if useful). Fallback if Kiota blocks: a hand-written typed `HttpClient`
  behind the same port - no change outside the adapter.
- **Resilience** (`Microsoft.Extensions.Http.Resilience` standard pipeline;
  values owned by the cloud architect in [`../deployment.md`](../deployment.md)
  sections 5.1-5.2, which win over earlier drafts): per-attempt timeout 300 ms,
  total timeout 1 s; 2 retries, exponential backoff (50 ms base) **with full
  jitter**, only for transient failures (timeouts, 5xx, 408, 429); circuit breaker
  opens at >= 50 % failures over 30 s with >= 10 calls, break 15 s. Fallback is
  logged at Warning and counted (`pricing_fallback_total` metric). All values are
  configuration (`Resilience__*`).
- **Call path (ruled at consolidation):** direct service-to-service on the internal
  network (`http://pricing-api:8080`), **not** through the gateway; the gateway
  routes `/api/prices/*` for the SPA only ([ADR 0010](0010-api-gateway-yarp.md)).
  Trust: internal network locally, service token `aud=pricing-api` in the cloud
  ([ADR 0014](0014-identity-and-access.md) section 6). Booking validates the quote
  (schema, bounds, currency) and treats an invalid quote as a failure -> fallback.
  Correlation id and trace context propagated.
- **Search:** one quote per distinct room type in the result (max 3, parallel),
  then cached with the availability result (ADR 0013). Indicative only.
- **Create / change:** a fresh quote is always requested; the booking stores the
  charged `TotalAmount` and `PriceSource` (`Static | PricingService | Fallback`).
  No quote locking: if the price changed since search, the booking response
  shows the charged amount (UX shows it on the confirmation page).
- **Defaults:** Pricing with no rules enabled returns $100/night, so turning the
  service on changes nothing until a rule is enabled (vision risk 9).
- **Loyalty discount:** Pricing consumes `LoyaltyTierChanged` into a local
  `MemberTiers` table and applies the tier rule when `guestId` is supplied -
  no call from Pricing to Loyalty.

```mermaid
sequenceDiagram
  participant BK as Booking - CreateBooking
  participant FB as FallbackPricingProvider
  participant HC as PricingServiceClient with resilience
  participant PR as Pricing API
  BK->>FB: QuoteAsync
  FB->>HC: QuoteAsync
  HC->>PR: GET /api/prices/quote - attempt 1
  PR--xHC: timeout 300 ms
  HC->>PR: retry after backoff with jitter
  alt success
    PR-->>HC: 200 quote
    HC-->>FB: quote, source PricingService
  else still failing or circuit open
    HC-->>FB: failure
    FB-->>BK: nights x 100 USD, source Fallback
  end
```

### Consequences

- Good: Pricing outage degrades price accuracy, never booking availability;
  A-02 is literally the fallback, so mandatory behaviour is the safe default.
- Good: every booking records where its price came from (auditable revenue).
- Bad: during an outage, bookings may be undercharged relative to dynamic rules;
  accepted for the assessment, visible via `PriceSource = Fallback` and the metric.
  A stricter business could choose "reject when surge pricing would apply" later.
- Bad: added latency on create (bounded by the 1 s budget; typically a few ms locally).
- **Decided by Anton at G2, 2026-12-06 (D-05):** while Pricing is unavailable,
  bookings are created at the $100/night fallback, flagged `PriceSource = Fallback`
  and metered (`pricing_fallback_total`); no 503.
- Neutral (D-15): Kiota adds a generated-code step and a runtime bundle to
  booking-api and notification-worker from M5, and requires each provider to
  publish its OpenAPI document; in exchange client models cannot drift from the
  provider contract.

## Implementation notes (F-53)

- Part 1 (PR #96): booking-api `GET /internal/rooms` (scope `rooms.read`) for pricing's inventory.
- Part 2: pricing-api serves `GET /api/prices/quote` from `docs/api/pricing-api.yaml` (the provider-owned contract
  booking-api will generate its Kiota client from). Rule details and projections: [`../services.md`](../services.md)
  section 6.2. The gateway routes `GET /api/prices/quote` only (anonymous, `pricing-quote`). The service-token client
  code (`ServiceTokenProvider`) moved to `src/BuildingBlocks.ServiceClients`, shared by notification-worker and
  pricing-api.
- Part 3: booking-api `PricingServiceClient` (Kiota, `src/Booking.Infrastructure/Pricing/Generated`, generated by
  `scripts/generate-clients.sh`) behind `FallbackPricingProvider`; `PricingService:*` holds the base URL and the
  resilience values above (the `Resilience__*` names of deployment.md became `PricingService__*`, one section per
  client). The port is `QuoteAsync(hotelId, roomType, stay)` returning the average nightly rate, total, currency and
  `PriceSource`; `guestId` joins it with F-71. A quote is accepted only for exactly the asked hotel, room type and
  nights, in USD, with each night between $0 and $10,000 and a total equal to their sum; anything else is a fallback.
  Polly's per-attempt logs are off (`Serilog:MinimumLevel:Override:Polly`), so a fallback is one Warning (event 5231,
  reason and our own detail, never the URL or body) plus the metric; circuit opened / closed are logged by the client
  (5232 / 5233). A search result that includes fallback prices is cached like any other (up to 60 s, ADR 0013). `Bookings.PriceSource` is a new column (migration `AddPriceSource`, existing rows `Static`).

## Implementation notes (F-71 part 2)

- `guestId` joined the port: `QuoteAsync(hotelId, roomType, stay, guestId?, ct)`. Create and change pass the booking's
  guest; search passes none, so search prices stay public and cacheable (ADR 0013) and the booking is charged the
  member price.
- The call stays east-west and anonymous unless a guest is named. Then booking-api adds its own token for pricing-api
  (ADR 0014 section 6 `aud=pricing-api`, here signed by booking-api itself: `sub` `client:booking-api`, scope
  `prices.member`, 5 minutes, cached); pricing-api validates it against the JWKS and applies the tier from its
  `MemberTiers` projection (`LoyaltyTierChanged`, `GuestErased`), still with no call to Loyalty. Details:
  [`../services.md`](../services.md) section 6.2; threats T-67, RR-37, RR-38.
- A fallback or static quote has no discount (RR-37); the tier percentages live in `Pricing:Loyalty:Tiers` and match
  loyalty's published benefits (RR-38).

## Links

- [`../services.md`](../services.md) sections 6.2, 7.1; [ADR 0004](0004-service-decomposition-and-evolution.md)
- Resilience/topology defaults: [`../deployment.md`](../deployment.md) section 5, [ADR 0010](0010-api-gateway-yarp.md), [ADR 0011](0011-deployment-topology-and-cloud-target.md); caching: [ADR 0013](0013-availability-caching-redis.md); quote spoofing: threat model T-21

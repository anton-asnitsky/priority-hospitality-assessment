# ADR 0008 - Pricing integration

- **Status:** Proposed (awaiting gate G2)
- **Date:** 2026-12-06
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
  - M5+: `PricingServiceClient` (typed `HttpClient`) wrapped by a
    `FallbackPricingProvider` decorator that returns the static quote with
    `source = Fallback` on timeout, 5xx, open circuit or invalid response.
- **Resilience** (`Microsoft.Extensions.Http.Resilience` standard pipeline,
  values tuned by the cloud architect): total timeout 2 s; per-attempt timeout
  600 ms; 2 retries, exponential backoff **with jitter**, only for transient
  failures (timeouts, 5xx, 408, 429); circuit breaker opens at 50 % failures over
  10 s with >= 10 calls, half-open after 15 s. Fallback is logged at Warning and
  counted (`pricing_fallback_total` metric).
- **Call path:** direct service-to-service on the internal network
  (`http://pricing-api`), not through the edge gateway (open question Q2 in
  `services.md`). Correlation id and trace context propagated.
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
  PR--xHC: timeout 600 ms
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
- Bad: added latency on create (bounded by the 2 s budget; typically a few ms locally).

## Links

- [`../services.md`](../services.md) sections 6.2, 7.1; [ADR 0004](0004-service-decomposition-and-evolution.md)
- Resilience/topology defaults: cloud architect ADRs; caching: ADR 0013

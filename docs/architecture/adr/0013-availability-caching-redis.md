# ADR-0013: Availability caching with HybridCache and Redis

- **Status:** Accepted (G2, 2026-12-06)
- **Date:** 2026-12-06
- **Deciders:** arch-architecture-lead, arch-cloud-architect (author), dev-tech-leader, dba-tech-leader; approval: Anton (human)
- **Traces:** B-03, B-20, B-06, B-12, R-05, A-04 - F-12, F-51, F-53, F-61, F-63 - [deployment view](../deployment.md) section 6

## Context
`GET /api/rooms/availability` (R-05) is the hottest endpoint. It is anonymous (F-11 decision), rate-limited (B-18) and needs p95 < 200 ms at 50 VUs (vision). Each call runs an overlap query over bookings and, from M5, a price quote from the pricing service (B-06). B-03 asks for Redis caching of these searches. The overriding product principle is **correct first**: a room must never be double-booked, and the cache must not weaken that.

## Decision drivers
1. Correctness: the cache can never cause a double booking or a lost booking.
2. Freshness: a booking change becomes visible in search quickly (seconds, not minutes).
3. Works across multiple booking-api instances (cloud) and with Redis absent (core mode) or down.
4. Protection against cache stampedes on popular date ranges.
5. Minimal custom code, using the stack's standard libraries (`HybridCache`, `IDistributedCache`).

## Considered options

| Option | Pros | Cons |
|--------|------|------|
| **Cache-aside via `HybridCache` (L1 memory + L2 Redis) with tag-based invalidation on booking changes + short TTL** | Built-in stampede protection (request coalescing per key); L1 keeps serving if Redis is down; tags allow precise invalidation; serializer and expiry handled by the library | L1 on other instances can be stale up to its TTL; depends on the tag support of the HybridCache version (fallback below) |
| `IDistributedCache` (Redis only), TTL only | Simplest | No stampede protection; every hit is a network round-trip; staleness = TTL |
| Per-hotel generation counter in the key (`avail:h1:g{n}:...`, `INCR` on change) | O(1) invalidation, trivially correct across instances | Invalidates all dates of the hotel on every booking, so a low hit ratio under write load |
| Precomputed availability read model (CQRS projection, F-55) | Fast queries without a cache | Projection lag must still be handled; it complements caching rather than replacing B-03 |
| HTTP/CDN caching (`Cache-Control`) | No server state | Cannot be invalidated on booking events; stale prices; bypasses rate limiting |
| Write-through / caching inventory used for booking decisions | Fewer DB reads | **Rejected:** puts the cache on the write path and breaks driver 1 |

## Decision outcome
**Chosen: cache-aside through `HybridCache` with L2 Redis, event-driven tag invalidation and a short TTL safety net.**

| Aspect | Decision |
|--------|----------|
| Scope | Only the anonymous availability result (rooms + quoted prices). No guest-specific data, tokens or bookings. |
| Key | `avail:v1:h{hotelId}:{checkin:yyyyMMdd}:{checkout:yyyyMMdd}:{filterHash}`. `hotelId` defaults to 1 (A-01, ready for B-10); `filterHash` = 16 hex chars of SHA-256 over the normalised sorted filters (B-12; as built in F-61 always the empty set, because the filters narrow the cached result in memory, see the deployment view section 6); `v1` = DTO schema version. |
| Tags | `avail:h{hotelId}` and `avail:h{hotelId}:m{yyyy-MM}` for every month the stay touches |
| TTL | L2 (Redis) 60 s, L1 (memory) 10 s, +/- 10 % jitter |
| Invalidation | After the booking transaction **commits** (create, update, cancel), booking-api removes the month tags for both the **old and new** date ranges. This is in-process and independent of the broker. Pricing rules are static configuration in scope, so a rule change is bounded by the 60 s TTL; a later `PriceRulesChanged` event (not in the v1 catalogue) would invalidate `avail:h{hotelId}`. Occupancy-driven price changes are covered because they follow booking changes, which already invalidate the month tags. If an invalidation fails, it is logged and counted, and TTL bounds staleness to 60 s. |
| Stampede | HybridCache coalesces concurrent misses for the same key per instance; TTL jitter avoids synchronised expiry; the rate limit caps any single client. |
| Write path | Create and update **never read the cache**. Availability is re-checked in the DB transaction, and the PostgreSQL exclusion constraint is the final guard (`23P01` -> 409). |
| Failure | Redis timeouts 250 ms, `abortConnect=false`, a circuit breaker bypasses L2 after 5 failures for 30 s; L1 + DB keep serving (deployment view 5.3). Readiness reports Degraded, never Unhealthy. |
| Configuration | Redis is used only when `ConnectionStrings__Redis` is set; otherwise L1 only (core mode). Cloud: ElastiCache for Valkey with TLS + AUTH, by configuration. |
| Fallback design | If tag invalidation in the shipped `Microsoft.Extensions.Caching.Hybrid` version does not meet the cross-instance requirement in tests, switch to the per-hotel generation counter (option 3). Only the cache wrapper changes, and call sites stay the same. |

## Consequences
- **Positive:** expected p95 < 50 ms on warm keys and a measurable hit ratio (k6 `search_load`, cache on vs off); availability search survives a Redis outage; correctness is unaffected by design.
- **Negative:** search can show a room as available for up to about 10 s on another instance (L1) after it was booked. The user then gets a clear 409 "room just taken" and the UI refreshes results (F-21). This trade-off is accepted and documented.
- **Testing:** integration tests (Testcontainers PostgreSQL + Redis) cover: miss -> hit; create booking -> the overlapping month's search reflects it; non-overlapping months stay cached; Redis stopped -> 200 from L1/DB; concurrent bookings still produce exactly one 201 (F-13).
- **Metrics:** `cache_requests_total{result}`, `cache_errors_total`, `cache_invalidations_total`, exported via OpenTelemetry to the telemetry files and shown in the Dependencies section of the telemetry report (and the Datadog Dependencies dashboard when Datadog is enabled - [ADR 0012](0012-observability-opentelemetry.md)).

## Implementation notes (F-51, 2026-12-07)
- **Fallback applied.** A probe with two `HybridCache` instances (`Microsoft.Extensions.Caching.Hybrid` 10.11.1) over one Redis showed that `RemoveByTagAsync` on one instance is ignored by the other until the L2 entry expires (60 s), even after its L1 expired. That fails driver 2, so the generation design (option 3) is used, at **month** granularity instead of per hotel so the hit ratio is kept: one random token per hotel-month (`avail:v1:h{hotelId}:gen:m{yyyy-MM}`), and the entry key ends with `:g{16 hex of SHA-256 over the tokens of the months the stay touches}`. A booking change renews the tokens of the old and new months after the commit. Tokens are random, never counters, so a token lost to LRU eviction or a Redis restart can never match an old entry.
- **Freshness is better than designed:** every search reads its month tokens from Redis (one `MGET`), so all instances, L1 included, see a booking at once; the 10 s L1 window of the "Negative" consequence no longer applies while Redis is up.
- **Redis down:** without current tokens no entry can be trusted, so the search bypasses the cache and reads the database (instead of L1 + DB); `cache_requests_total{result=bypass}`. The circuit breaker (5 failures, 30 s) avoids paying the timeout on every search. Readiness reports Degraded.
- **Core mode** (no `ConnectionStrings__Redis`): the same code with in-process tokens and HybridCache L1 only, exact for one instance.
- **Least privilege (T-36):** compose runs Redis with the default user off and one ACL user `booking` limited to `~avail:*` (plus read on HybridCache's `__MSFT_HCT__*` global tag key) and to read/write/connection commands, `-@dangerous` except `INFO`. The client is configured not to need more (no tie-breaker key, no configuration channel, no `CONFIG` / `CLUSTER`); an integration test asserts an empty `ACL LOG`.
- **Staleness bound** when an invalidation fails (Redis error during the renewal): the L2 TTL with jitter is up to 66 s, and an L1 copy filled from Redis lives up to 11 s more, so about 80 s at most; a successful renewal leaves no stale window. The race "search reads tokens, booking commits and renews, search writes" is safe (the late write lands under the old tokens) and is covered by an integration test.
- **Half-open circuit:** after the 30 s pause one search probes Redis while the others keep reading the database.
- Room status changes (maintenance) are made outside the API today and are bounded by the same TTL.

## Links
- [Deployment view](../deployment.md) sections 5, 6, 8
- [ADR 0011](0011-deployment-topology-and-cloud-target.md) topology, [ADR 0012](0012-observability-opentelemetry.md) observability, [ADR 0005](0005-double-booking-prevention.md) double-booking strategy, [ADR 0007](0007-event-sourced-audit-and-cqrs.md) CQRS read models, [ADR 0008](0008-pricing-integration.md) pricing quotes in search
- Consolidation note: this ADR supersedes the per-hotel generation counter first assumed in [`services.md`](../services.md) section 7.2 (kept as the fallback design above).
- HybridCache: https://learn.microsoft.com/aspnet/core/performance/caching/hybrid

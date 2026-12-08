# Performance: load test results (F-63)

> **Traces:** B-20, S-09 - F-63 - design: [deployment view section 8](../architecture/deployment.md#8-performance-budget-and-k6-design-f-63-b-20-s-09) - scenarios: [tests/load/](../../tests/load)

## At a glance

All eight k6 scenarios pass their budget on a 4-core machine running the whole full stack. The load test also found
two capacity limits (P-1, P-2) and one concurrency bug (P-4, fixed here) that the functional tests could not show.

| Question | Answer | Evidence |
|----------|--------|----------|
| Is availability search fast enough? | **Yes.** p95 **4.0 ms** with the cache warm (budget 50 ms) and **11.1 ms** with ~81 % cache misses (budget 200 ms), at 50 users | `search_load` |
| How much search traffic can it take? | **800 searches/s** with p95 5.4 ms and no errors. The gateway was at ~88 % of its 0.5 CPU limit, so that is close to the knee on this machine | `capacity` |
| Is booking fast enough at 10 journeys/s? | **Yes.** Create p95 **14.3 ms** (budget 300 ms), and every other operation is under 17 ms. 3,001 journeys, 0 errors, 0 dropped | `booking_journey` |
| Can 50 people book the same room at once? | Exactly **1 x 201 and 49 x 409**. Afterwards the API shows exactly one active booking for that room and stay | `contention` |
| Do the rate limits hold? | 30 searches allowed, then **10 x 429** with `Retry-After` and ProblemDetails | `rate_limit` |
| What broke? | **P-1:** with pricing-api's default quote limit, cold searches fall back to the $100 price and take ~1 s. **P-2:** e-mails lag behind 10 bookings/s, because the internal contact lookup is limited to 10/s | [Findings](#findings) |

## How it was run

`bash scripts/load-test.sh` on the full stack (deployment option A, `deploy/full.env`) with
[`deploy/loadtest/compose.loadtest.yaml`](../../deploy/loadtest/compose.loadtest.yaml). The overlay raises only the
per-client limits, because one machine is one IP with two demo guests. `rate_limit` runs with the default limits. k6
runs in a container on the `edge` network and calls the gateway the way a browser does, so every number includes the
gateway hop. Thresholds are the budget of deployment view 8.1. A failed threshold fails the run.

| Item | Value |
|------|-------|
| Run | 2026-12-08, 18:34-19:16 UTC, commit `deb453e` (branch `feature/F-63-load-testing`) |
| Machine | Intel Xeon @ 2.30 GHz, **4 logical cores**, 15.7 GB, Linux 6.18, Docker 29.9.3. k6 and all 12 containers share these cores |
| Container limits | booking-api 1 CPU / 512 MB, gateway 0.5 CPU / 256 MB, others as in `compose.yaml` (unchanged) |
| Tool | k6 v2.4.0 (`grafana/k6`, pinned by digest) |
| Dataset | 12 rooms, ~70 % occupied for the next 180 days: 615 stays from `seed.js`, plus the bookings of earlier runs (all cancelled) |
| Server side | Per scenario, `scripts/telemetry-report.ps1` (F-64) for the k6 window, and `docker stats` sampled every 5 s |

The full report, with every k6 table, the peak CPU and memory per container and the server-side telemetry per
scenario, is in [load-test-report.md](load-test-report.md). CI reproduces it: the
[`load-test` workflow](../../.github/workflows/load-test.yml) runs on pull requests that touch the load tests, and on
demand. It runs on a GitHub-hosted 4-vCPU runner and puts the report in the job summary, with the k6 HTML dashboards
in the `load-test-results` artifact. In CI the p95 budgets gate and p99 is reported only (`GATE_P99=0`): on the shared runner the slowest 1 % depends on neighbours (one CI run had cache-on p99 335 ms with p95 3.7 ms, while the same commit gave p99 6.7 ms locally).

## Results against the budget

All latencies are k6 client-side timings through the gateway, in ms.

| Scenario | Load | Operation | p50 | p95 | p99 | Budget p95 / p99 | Errors | Result |
|----------|------|-----------|----:|----:|----:|------------------|-------:|--------|
| `search_load` cache on | 50 VUs, 4.5 min, 41 req/s | availability | 1.8 | **4.0** | 7.1 | 50 / 150 | 0 % | pass |
| `search_load` cache off | 50 VUs, 4.5 min, 41 req/s, 81 % misses | availability | 4.3 | **11.1** | 37.1 | 200 / 500 | 0 % | pass |
| `booking_journey` | 10 journeys/s, 5 min (60 req/s) | availability | 6.4 | 9.9 | 14.8 | 200 / 500 | 0 % | pass |
| | | create booking | 8.8 | **14.3** | 21.4 | 300 / 800 | | pass |
| | | get booking | 3.0 | 4.9 | 8.1 | 150 / 300 | | pass |
| | | guest history | 3.8 | 6.2 | 9.0 | 150 / 300 | | pass |
| | | change booking | 9.5 | 16.3 | 23.2 | 300 / 800 | | pass |
| | | cancel booking | 7.7 | 14.0 | 20.7 | 300 / 800 | | pass |
| `contention` | 50 VUs, same room and stay | create booking | 319 | 460 | 473 | (exactly 1 x 201) | 1 x 201, 49 x 409 | pass |
| `rate_limit` | 1 client, 40 searches 1.25 s apart, default limits | availability | | | | 30 x 200, 10 x 429 | as expected | pass |
| `smoke` | 1 VU, each operation once | all | | | | 100 % checks | 0 | pass |
| `seed` | 4 VUs, 615 bookings | create (staff) | | | | every 201 or 409 | 0 | pass |

### Capacity: stepped arrival rate (cache on)

| Step | Requests | p50 | p95 | p99 | max | Errors |
|------|---------:|----:|----:|----:|----:|-------:|
| 50/s | 2,999 | 1.6 | 3.3 | 4.9 | 9.9 | 0 |
| 100/s | 5,875 | 1.5 | 2.9 | 4.9 | 16.3 | 0 |
| 200/s | 11,750 | 1.5 | 2.8 | 5.2 | 29.7 | 0 |
| 400/s | 23,500 | 1.5 | 3.3 | 7.1 | 808.8 | 0 |
| 800/s | 46,817 | 1.5 | **5.4** | 11.8 | 733.2 | 0 |

Peak CPU at 800/s, as `docker stats` % of one core: booking-api 86 % (limit 100 %), **gateway 44 % (limit 50 %)**,
k6 46 %. The gateway's 0.5 CPU quota is the first limit, so the next step would show the knee. Scaling options are in
the deployment view (more gateway CPU or replicas). The rare ~0.8 s maxima come from CPU throttling on the shared host.

### Server-side view (same windows, from the telemetry files)

| Scenario | Server p95 booking-api | Server p95 gateway | Gateway overhead (p95) | Cache hit ratio | Pricing fallbacks |
|----------|-----------------------:|-------------------:|-----------------------:|----------------:|------------------:|
| `search_load` cache on | 2.5 | 3.4 | ~0.9 ms | ~82 % | 0 |
| `search_load` cache off | 7.9 | 10.1 | ~2.2 ms | 19 % | 0 |
| `booking_journey`, create | 11.5 | 12.6 | ~1.1 ms | - | 0 |
| `capacity` | 1.9 | 3.3 | ~1.4 ms | ~93 % | 0 |

The gateway overhead is well under the 10 ms budget. Hit ratios come from cumulative counters, so they are
approximate for windows that did not start with a fresh booking-api.

## Findings

| ID | Finding | Evidence | Impact | Follow-up |
|----|---------|----------|--------|-----------|
| **P-1** | **Pricing quota is per caller, and booking-api is one caller.** booking-api asks pricing-api for one quote per room type on each cache miss. pricing-api allows 1,200 quotes a minute per caller address. | With the default quote limit and cold searches at 30/s: **1,975 quotes got 429** and **5,918 prices fell back** to the static $100. Search p95 rose from 11 ms to **1,004 ms**, because booking-api retries a 429 quote until its 1 s total pricing timeout (`PricingService:TotalTimeout`) and only then falls back. (Run on the same stack with only the pricing override removed, 19:24-19:27 UTC.) | Under real search traffic, Suites can be offered and booked at $100 (`PriceSource=Fallback`), and searches slow to ~1 s. It is also a cheap abuse path. | Accepted for the demo as **RR-32** (threat model), with a revisit trigger. The fix is to partition the quote limit by service client, not IP, quote all room types in one call, and re-quote or flag `Fallback` bookings. The load overlay raises the quote limit so the other scenarios measure the booking path. |
| **P-2** | **E-mails lag at 10 bookings/s.** Each booking event makes notification-worker read the guest's contact through `/internal/guests/{id}/contact`, which allows 600 calls a minute per service client (`ServiceAuth:ClientPermitLimit`). `booking_journey` creates 30 events a second (create, change, cancel). | During `booking_journey`: **1,968 of 4,603** contact lookups got 429. After the run, RabbitMQ held **4,625 ready messages**, and it was still draining ~2 min later (3,727). **0 dead-lettered**, so nothing was lost: messages are retried. | The "booking -> e-mail in < 5 s at 10 bookings/s" target (8.1) is **not met**. E-mails arrive minutes late at this rate. Delivery is still at-least-once. | Raise the notification client's limit to its event rate (for example 3,000/min), or cache contacts briefly in the worker. Left at the default here, so the finding stays visible; a follow-up for Anton to schedule, not changed in F-63. |
| **P-4** | **Valid tokens got 401 right after the gateway started** (found by the CI run of this PR). The first request with a new key id starts the JWKS fetch; concurrent requests saw the fetch throttle, did not wait, and were validated against no keys. | CI `seed`: 3 of the first 615 bookings answered 401. Reproduced locally: 5 of 6 concurrent requests with a valid token right after a gateway restart got 401. The same happens after booking-api restarts with a new ephemeral key. The SPA treats a 401 as "signed out". | Users signed out at every gateway start or booking-api deploy under concurrent traffic. | **Fixed in this PR** in the gateway, analytics-api, loyalty-api and pricing-api `SigningKeyCache` (an unknown kid waits for the in-flight fetch; still one fetch per 30 s). Regression test `Concurrent_first_requests_wait_for_the_signing_key_instead_of_failing` fails before the fix and passes after; a second test shows forged key ids during a slow fetch still get 401 and known keys are not delayed; 77/77 gateway tests pass. The k6 scenarios also warm the key once in `setup()`. |
| P-3 | **Warm and cold search differ less than expected.** Turning Redis off does not turn caching off: booking-api's HybridCache keeps a 10 s in-memory layer. | With Redis off and the Zipf pool, 81 % of searches were still hits. The cache-off run therefore uses 4,000 uniform ranges over 18 months (19 % hits). | Measurement only. | Documented in `search_load.js` and deployment view 8.3. |

Nothing else failed. There were no 5xx in any window, no cache errors, and no dead-lettered messages. booking-api memory
stayed under 340 MB of 512 MB.

## Not measured

- **Soak (30 min):** built (`soak.js`, `SOAK=1`, or the workflow's `soak` input), but not part of this recorded run.
- **Booking -> e-mail latency end to end:** not timed by k6. P-2 shows from the broker backlog that the target is missed at 10 bookings/s.
- **Option B (kind):** same images and settings. The load test targets option A only.

## Reproduce

```bash
docker compose --env-file deploy/full.env build
bash scripts/load-test.sh                                  # ~25 min, tests/load/results/report.md
KEEP_RESULTS=1 SCENARIOS="capacity" bash scripts/load-test.sh   # re-run one scenario and rebuild the report
```

Details on each scenario and on the overlay: [tests/load/README.md](../../tests/load/README.md).

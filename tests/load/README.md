# Load tests (k6, F-63)

k6 scenarios for the full stack (deployment option A), designed in
[deployment view section 8](../../docs/architecture/deployment.md#8-performance-budget-and-k6-design-f-63-b-20-s-09).
Results and findings: [docs/quality/performance.md](../../docs/quality/performance.md).

## Run

```bash
docker compose --env-file deploy/full.env build      # once
bash scripts/load-test.sh                             # ~20 min, report in tests/load/results/report.md
SCENARIOS="smoke contention" bash scripts/load-test.sh
SOAK=1 bash scripts/load-test.sh                      # plus the 30-minute soak
```

One scenario against a running full stack (k6 runs in a container on the `edge` network and calls the gateway):

```bash
docker compose --env-file deploy/full.env --profile loadtest run --rm k6 run smoke.js
docker compose --env-file deploy/full.env --profile loadtest run --rm k6 run -e DURATION=30s booking_journey.js
```

On Linux set `K6_USER="$(id -u):$(id -g)"` so k6 can write `tests/load/results/`. In CI: the `load-test` workflow
(pull requests touching these files, or run it by hand), and the k6 smoke in CI's `compose-smoke` job on every pull
request.

## Scenarios

| File | Shape | Pass criteria (k6 thresholds) |
|------|-------|-------------------------------|
| `seed.js` | Books ~615 stays (1-4 nights, 12 rooms, next 180 days, ~70 % occupancy) as staff for the demo guests; repeatable (409 on a re-run) | every request 201 or 409 |
| `smoke.js` | 1 VU, every operation once (guest and staff) | 100 % checks, no failed request |
| `search_load.js` | 0 -> 50 VUs in 1 min, 3 min hold, 30 s ramp-down; anonymous searches, 0.5-1.5 s think time; `CACHE=on`: 200 Zipf-skewed ranges in 180 days; `CACHE=off`: no Redis and 4,000 uniform ranges in 18 months (the 10 s in-memory layer cannot be switched off, so nearly every search misses it) | p95 < 50 ms, p99 < 150 ms (cache on); p95 < 200 ms, p99 < 500 ms (cache off); < 0.1 % failed |
| `booking_journey.js` | 10 journeys/s for 5 min: search -> book -> get -> history -> change -> cancel | create/change/cancel p95 < 300 ms, p99 < 800 ms; get/history p95 < 150 ms, p99 < 300 ms; 409 expected, < 0.5 % failed; no dropped iterations |
| `contention.js` | 50 VUs book the same room and stay at once | exactly 1 x 201 and 49 x 409; afterwards exactly one active booking |
| `rate_limit.js` | 1 client, exactly 40 searches 1.25 s apart, **default** limits | 30 x 200, then 10 x 429 with `Retry-After` |
| `soak.js` | 20 VUs for 30 min, searches and journeys | search p95 < 200 ms, create p95 < 300 ms, < 0.1 % failed |

`lib/` holds the API client (one `name` tag per operation, 409 not counted as a failure), the date pools and the
summary writer (JSON + Markdown per scenario).

## Rate limits during the load

One machine is one IP and the demo has two guests, so the per-client limits (search 30/min per IP, 60/min per user,
gateway 300/min per IP, pricing quotes 1,200/min per caller) would turn a load test into a 429 test. Load scenarios
therefore run with [`deploy/loadtest/compose.loadtest.yaml`](../../deploy/loadtest/compose.loadtest.yaml), which only
raises those numbers by configuration (ADR 0016: limits are configuration). `rate_limit.js` runs without it, against
the defaults. Never use the overlay for a demo or a deployment (threat model RR-31).

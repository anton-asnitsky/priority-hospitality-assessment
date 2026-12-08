> Raw report of the recorded F-63 run, written by `scripts/load-test.sh` (`tests/load/results/report.md`). Summary and findings: [performance.md](performance.md). The environment table shows when the report was rebuilt; the scenarios ran 18:34-19:16 UTC.

# Load test report

| Item | Value |
|------|-------|
| Date (UTC) | 2026-12-08T19:29:28Z |
| Commit | `deb453e` |
| CPU | Intel(R) Xeon(R) Processor @ 2.30GHz, 4 logical cores |
| Memory | 15.7 GB |
| OS | Linux 6.18.44-fc-v1362 |
| Docker | 29.9.3 |
| k6 | k6 v2.4.0 (commit/dd9395906d, go1.27.3, linux/amd64) |
| Container limits | booking-api 1 CPU / 512 MB, gateway 0.5 CPU / 256 MB, others as in compose.yaml |

## k6 results

### seed

Duration 5 s, 618 requests (118.5/s), failed 0.00 %, checks 100.00 %.

| Metric | Count | p50 (ms) | p95 (ms) | p99 (ms) | max (ms) | Threshold |
|--------|-------|----------|----------|----------|----------|-----------|
| `checks` | 615 | rate 100.00 % | | | | pass `rate==1` |
| `http_req_failed` | 618 | rate 0.00 % | | | | pass `rate==0` |
| `seed_already_booked` | 615 | 117.9/s | | | | pass `count>=0` |
| `seed_created` | 0 | 0.0/s | | | | pass `count>=0` |

Thresholds: all passed.
Window 2026-12-08T18:34:23Z - 2026-12-08T18:34:29Z, k6 exit status 0.

Peak CPU and memory per container during the window (docker stats every 5 s):

| Container | Peak CPU % | Peak memory |
|-----------|------------|-------------|
| analytics-api | 0 | 107 MiB |
| booking-api | 95 | 213 MiB |
| db | 33 | 136 MiB |
| frontend | 0 | 5 MiB |
| gateway | 13 | 87 MiB |
| k6-run-5f13863851ff | 8 | 16 MiB |
| mailpit | 2 | 26 MiB |
| notification-worker | 7 | 110 MiB |
| otel-collector | 8 | 89 MiB |
| pedantic_aryabhata | 101 | 4446 MiB |
| pricing-api | 9 | 110 MiB |
| rabbitmq | 1 | 150 MiB |
| redis | 0 | 8 MiB |

### smoke

Duration 0 s, 10 requests (65.2/s), failed 0.00 %, checks 100.00 %.

| Metric | Count | p50 (ms) | p95 (ms) | p99 (ms) | max (ms) | Threshold |
|--------|-------|----------|----------|----------|----------|-----------|
| `checks` | 8 | rate 100.00 % | | | | pass `rate==1` |
| `http_req_duration{name:availability}` | 1 | 7.2 | 7.2 | 7.2 | 7.2 |  |
| `http_req_duration{name:cancel_booking}` | 1 | 9.1 | 9.1 | 9.1 | 9.1 |  |
| `http_req_duration{name:create_booking}` | 1 | 9.9 | 9.9 | 9.9 | 9.9 |  |
| `http_req_duration{name:get_booking}` | 3 | 3.0 | 3.1 | 3.1 | 3.1 |  |
| `http_req_duration{name:guest_bookings}` | 1 | 5.0 | 5.0 | 5.0 | 5.0 |  |
| `http_req_duration{name:token}` | 2 | 48.5 | 49.7 | 49.8 | 49.9 |  |
| `http_req_duration{name:update_booking}` | 1 | 11.3 | 11.3 | 11.3 | 11.3 |  |
| `http_req_failed` | 10 | rate 0.00 % | | | | pass `rate==0` |

Thresholds: all passed.
Window 2026-12-08T18:35:32Z - 2026-12-08T18:35:33Z, k6 exit status 0.

Peak CPU and memory per container during the window (docker stats every 5 s):

| Container | Peak CPU % | Peak memory |
|-----------|------------|-------------|
| analytics-api | 1 | 107 MiB |
| booking-api | 5 | 275 MiB |
| db | 4 | 128 MiB |
| frontend | 0 | 5 MiB |
| gateway | 1 | 82 MiB |
| mailpit | 2 | 27 MiB |
| notification-worker | 7 | 110 MiB |
| otel-collector | 1 | 113 MiB |
| pricing-api | 1 | 110 MiB |
| rabbitmq | 2 | 150 MiB |
| redis | 0 | 8 MiB |

### search_load-cache-on

Duration 271 s, 11161 requests (41.1/s), failed 0.00 %, checks 100.00 %.

| Metric | Count | p50 (ms) | p95 (ms) | p99 (ms) | max (ms) | Threshold |
|--------|-------|----------|----------|----------|----------|-----------|
| `checks` | 11161 | rate 100.00 % | | | | pass `rate>0.999` |
| `http_req_duration{name:availability}` | 11161 | 1.6 | 3.9 | 72.6 | 998.2 | pass `p(95)<50`<br>pass `p(99)<150` |
| `http_req_failed` | 11161 | rate 0.00 % | | | | pass `rate<0.001` |

Thresholds: all passed.
Window 2026-12-08T18:36:38Z - 2026-12-08T18:41:10Z, k6 exit status 0.

Peak CPU and memory per container during the window (docker stats every 5 s):

| Container | Peak CPU % | Peak memory |
|-----------|------------|-------------|
| analytics-api | 3 | 107 MiB |
| booking-api | 24 | 316 MiB |
| db | 5 | 130 MiB |
| frontend | 2 | 5 MiB |
| gateway | 6 | 83 MiB |
| k6-run-54bff4f69513 | 6 | 55 MiB |
| mailpit | 5 | 27 MiB |
| notification-worker | 14 | 116 MiB |
| otel-collector | 4 | 139 MiB |
| pricing-api | 3 | 111 MiB |
| rabbitmq | 52 | 215 MiB |
| redis | 3 | 8 MiB |

### booking_journey

Duration 300 s, 18008 requests (60.0/s), failed 0.00 %, checks 100.00 %.

| Metric | Count | p50 (ms) | p95 (ms) | p99 (ms) | max (ms) | Threshold |
|--------|-------|----------|----------|----------|----------|-----------|
| `checks` | 18006 | rate 100.00 % | | | | pass `rate>0.995` |
| `dropped_iterations` | 0 | 0.0/s | | | | pass `count<1` |
| `expected_conflicts` | 0 | 0.0/s | | | | pass `count>=0` |
| `http_req_duration{name:availability}` | 3001 | 5.3 | 9.7 | 14.7 | 205.3 | pass `p(95)<200`<br>pass `p(99)<500` |
| `http_req_duration{name:cancel_booking}` | 3001 | 7.1 | 12.0 | 18.7 | 80.1 | pass `p(95)<300`<br>pass `p(99)<800` |
| `http_req_duration{name:create_booking}` | 3001 | 8.1 | 14.0 | 19.7 | 197.8 | pass `p(95)<300`<br>pass `p(99)<800` |
| `http_req_duration{name:get_booking}` | 3001 | 2.7 | 4.6 | 6.8 | 278.7 | pass `p(95)<150`<br>pass `p(99)<300` |
| `http_req_duration{name:guest_bookings}` | 3001 | 3.7 | 6.1 | 8.8 | 67.2 | pass `p(95)<150`<br>pass `p(99)<300` |
| `http_req_duration{name:update_booking}` | 3001 | 8.9 | 14.5 | 20.6 | 64.3 | pass `p(95)<300`<br>pass `p(99)<800` |
| `http_req_failed` | 18008 | rate 0.00 % | | | | pass `rate<0.005` |
| `journeys_completed` | 3001 | 10.0/s | | | | pass `count>0` |

Thresholds: all passed.
Window 2026-12-08T18:42:36Z - 2026-12-08T18:47:36Z, k6 exit status 0.

Peak CPU and memory per container during the window (docker stats every 5 s):

| Container | Peak CPU % | Peak memory |
|-----------|------------|-------------|
| analytics-api | 10 | 108 MiB |
| booking-api | 40 | 337 MiB |
| db | 40 | 126 MiB |
| frontend | 2 | 5 MiB |
| gateway | 9 | 85 MiB |
| k6-run-a4c9c3ff6f00 | 6 | 38 MiB |
| mailpit | 8 | 33 MiB |
| notification-worker | 12 | 114 MiB |
| otel-collector | 16 | 148 MiB |
| pricing-api | 12 | 113 MiB |
| rabbitmq | 54 | 238 MiB |
| redis | 3 | 9 MiB |

### contention

Duration 1 s, 63 requests (102.7/s), failed 0.00 %, checks 100.00 %.

| Metric | Count | p50 (ms) | p95 (ms) | p99 (ms) | max (ms) | Threshold |
|--------|-------|----------|----------|----------|----------|-----------|
| `checks` | 2 | rate 100.00 % | | | | pass `rate==1` |
| `contention_conflict` | 49 | 79.8/s | | | | pass `count==49` |
| `contention_created` | 1 | 1.6/s | | | | pass `count==1` |
| `contention_other` | 0 | 0.0/s | | | | pass `count==0` |
| `http_req_duration{name:contended_create}` | 50 | 266.4 | 386.4 | 394.4 | 395.5 |  |

Thresholds: all passed.
Window 2026-12-08T18:49:49Z - 2026-12-08T18:49:50Z, k6 exit status 0.

Peak CPU and memory per container during the window (docker stats every 5 s):

| Container | Peak CPU % | Peak memory |
|-----------|------------|-------------|
| analytics-api | 1 | 107 MiB |
| booking-api | 47 | 213 MiB |
| db | 6 | 168 MiB |
| frontend | 0 | 5 MiB |
| gateway | 2 | 85 MiB |
| mailpit | 2 | 29 MiB |
| notification-worker | 4 | 114 MiB |
| otel-collector | 1 | 92 MiB |
| pricing-api | 4 | 110 MiB |
| rabbitmq | 14 | 169 MiB |
| redis | 0 | 8 MiB |

### capacity

Duration 300 s, 90941 requests (303.1/s), failed 0.00 %, checks 100.00 %.

| Metric | Count | p50 (ms) | p95 (ms) | p99 (ms) | max (ms) | Threshold |
|--------|-------|----------|----------|----------|----------|-----------|
| `http_req_duration{name:availability,step:0050rps}` | 2999 | 1.6 | 3.3 | 4.9 | 9.9 |  |
| `http_req_duration{name:availability,step:0100rps}` | 5875 | 1.5 | 2.9 | 4.9 | 16.3 |  |
| `http_req_duration{name:availability,step:0200rps}` | 11750 | 1.5 | 2.8 | 5.2 | 29.7 |  |
| `http_req_duration{name:availability,step:0400rps}` | 23500 | 1.5 | 3.3 | 7.1 | 808.8 |  |
| `http_req_duration{name:availability,step:0800rps}` | 46817 | 1.5 | 5.4 | 11.8 | 733.2 |  |
| `http_req_duration{name:availability}` | 90941 | 1.5 | 4.3 | 9.4 | 808.8 | pass `p(95)<1000` |
| `http_req_failed` | 90941 | rate 0.00 % | | | | pass `rate<0.01` |

Thresholds: all passed.
Window 2026-12-08T18:50:57Z - 2026-12-08T18:55:58Z, k6 exit status 0.

Peak CPU and memory per container during the window (docker stats every 5 s):

| Container | Peak CPU % | Peak memory |
|-----------|------------|-------------|
| analytics-api | 3 | 109 MiB |
| booking-api | 86 | 215 MiB |
| db | 5 | 160 MiB |
| frontend | 2 | 5 MiB |
| gateway | 44 | 88 MiB |
| k6-run-08b9d0fb5f02 | 46 | 178 MiB |
| mailpit | 5 | 29 MiB |
| notification-worker | 9 | 114 MiB |
| otel-collector | 9 | 201 MiB |
| pricing-api | 12 | 111 MiB |
| rabbitmq | 53 | 235 MiB |
| redis | 5 | 8 MiB |

### rate_limit

Duration 50 s, 40 requests (0.8/s), failed 0.00 %, checks 100.00 %.

| Metric | Count | p50 (ms) | p95 (ms) | p99 (ms) | max (ms) | Threshold |
|--------|-------|----------|----------|----------|----------|-----------|
| `checks` | 60 | rate 100.00 % | | | | pass `rate==1` |
| `rate_limit_allowed` | 30 | 0.6/s | | | | pass `count==30` |
| `rate_limit_rejected` | 10 | 0.2/s | | | | pass `count==10` |

Thresholds: all passed.
Window 2026-12-08T19:08:45Z - 2026-12-08T19:09:35Z, k6 exit status 0.

Peak CPU and memory per container during the window (docker stats every 5 s):

| Container | Peak CPU % | Peak memory |
|-----------|------------|-------------|
| analytics-api | 1 | 111 MiB |
| booking-api | 35 | 116 MiB |
| db | 2 | 114 MiB |
| frontend | 0 | 5 MiB |
| gateway | 5 | 51 MiB |
| k6-run-dde30ff635e7 | 1 | 12 MiB |
| mailpit | 3 | 17 MiB |
| notification-worker | 0 | 114 MiB |
| otel-collector | 1 | 63 MiB |
| pricing-api | 11 | 69 MiB |
| rabbitmq | 53 | 226 MiB |
| redis | 2 | 8 MiB |

### search_load-cache-off

Duration 270 s, 11164 requests (41.3/s), failed 0.00 %, checks 100.00 %.

| Metric | Count | p50 (ms) | p95 (ms) | p99 (ms) | max (ms) | Threshold |
|--------|-------|----------|----------|----------|----------|-----------|
| `checks` | 11164 | rate 100.00 % | | | | pass `rate>0.999` |
| `http_req_duration{name:availability}` | 11164 | 4.3 | 11.1 | 37.1 | 495.7 | pass `p(99)<500`<br>pass `p(95)<200` |
| `http_req_failed` | 11164 | rate 0.00 % | | | | pass `rate<0.001` |

Thresholds: all passed.
Window 2026-12-08T19:11:47Z - 2026-12-08T19:16:19Z, k6 exit status 0.

Peak CPU and memory per container during the window (docker stats every 5 s):

| Container | Peak CPU % | Peak memory |
|-----------|------------|-------------|
| analytics-api | 6 | 117 MiB |
| booking-api | 68 | 165 MiB |
| db | 6 | 122 MiB |
| frontend | 2 | 5 MiB |
| gateway | 24 | 88 MiB |
| k6-run-2c272d01f59d | 8 | 54 MiB |
| k6-run-90f264d41823 | 60 | 273 MiB |
| mailpit | 4 | 26 MiB |
| notification-worker | 3 | 117 MiB |
| otel-collector | 3 | 126 MiB |
| pricing-api | 52 | 110 MiB |
| rabbitmq | 52 | 226 MiB |
| redis | 3 | 9 MiB |

## Server-side telemetry per scenario (scripts/telemetry-report.ps1)

<details><summary>seed</summary>

#### Telemetry report

Source: `/repo/observability/data` - window: 2026-12-08 18:34:23Z .. 2026-12-08 18:34:28Z - 10055 spans, 1832 server requests. Generated by `scripts/telemetry-report.ps1` (F-64).

#### Service RED (server spans per route)

| Service | Route | Requests | 4xx | 409 | 429 | 5xx | p50 ms | p95 ms | p99 ms |
|---------|-------|---------:|----:|----:|----:|----:|-------:|-------:|-------:|
| booking-api | `GET internal/guests/{id:guid}/contact` | 101 | 0 | 0 | 42 | 0 | 1.8 | 6.2 | 8.8 |
| booking-api | `POST api/auth/token` | 3 | 0 | 0 | 0 | 0 | 48.2 | 84.6 | 84.6 |
| booking-api | `POST api/bookings` | 575 | 0 | 575 | 0 | 0 | 25.6 | 66.8 | 86.8 |
| gateway | `POST /api/{**rest}` | 575 | 0 | 575 | 0 | 0 | 27.2 | 68.5 | 88.4 |
| gateway | `POST /api/auth/token` | 3 | 0 | 0 | 0 | 0 | 49.4 | 85.4 | 85.4 |
| pricing-api | `GET /api/prices/quote` | 575 | 0 | 0 | 0 | 0 | 0.3 | 1.1 | 2.0 |

#### Dependencies

| Indicator | Value |
|-----------|------:|
| Availability cache hit ratio (hit / miss / bypass) | 72.6% (10547 / 3977 / 0) |
| Cache errors | 0 |
| Pricing fallbacks (static $100/night) | 0 |
| RabbitMQ messages ready (last scrape) | 3355 |
| RabbitMQ dead-lettered messages (last scrape) | 0 |
| Database operations failed | 1943 |

#### Business

| Indicator | Count |
|-----------|------:|
| Bookings created (201) | 0 |
| Bookings cancelled (204) | 0 |
| Booking conflicts (409) | 575 |
| Booking events handled by notification-worker | 59 |

#### Slowest traces (top 5)

| Trace id | Root | Services | Duration ms |
|----------|------|----------|------------:|
| `f7da42d8ba4539053b941e6ea05b4759` | notification-worker: deliver booking.events:booking-cancelled.v1 | booking-api, notification-worker | 468.1 |
| `93578f3d6c2599b8e554c87a9369b57e` | notification-worker: deliver booking.events:booking-dates-changed.v1 | booking-api, notification-worker | 321.5 |
| `1b1159f2c8e61eb3a9e8cae2364d7652` | notification-worker: deliver booking.events:booking-cancelled.v1 | booking-api, notification-worker | 234.5 |
| `78af9f213974fb00bffb632c59435c96` | notification-worker: deliver booking.events:booking-cancelled.v1 | booking-api, notification-worker | 211.0 |
| `5702058f48bfd14584f14f592a6c52b3` | notification-worker: deliver booking.events:booking-dates-changed.v1 | booking-api, notification-worker | 208.8 |

#### Error spans

| Service | Span | Count |
|---------|------|------:|
| gateway | POST | 575 |
| notification-worker | GET | 42 |
| notification-worker | message.handle | 1 |

Recipes for single traces and correlation ids: [docs/quality/observability.md](observability.md).


</details>

<details><summary>smoke</summary>

#### Telemetry report

Source: `/repo/observability/data` - window: 2026-12-08 18:35:32Z .. 2026-12-08 18:35:32Z - 172 spans, 21 server requests. Generated by `scripts/telemetry-report.ps1` (F-64).

#### Service RED (server spans per route)

| Service | Route | Requests | 4xx | 409 | 429 | 5xx | p50 ms | p95 ms | p99 ms |
|---------|-------|---------:|----:|----:|----:|----:|-------:|-------:|-------:|
| booking-api | `GET internal/guests/{id:guid}/contact` | 21 | 0 | 0 | 10 | 0 | 1.7 | 2.7 | 4.1 |

#### Dependencies

| Indicator | Value |
|-----------|------:|
| Availability cache hit ratio (hit / miss / bypass) | 72.6% (10547 / 3978 / 0) |
| Cache errors | 0 |
| Pricing fallbacks (static $100/night) | 0 |
| RabbitMQ messages ready (last scrape) | 2458 |
| RabbitMQ dead-lettered messages (last scrape) | 0 |
| Database operations failed | 1943 |

#### Business

| Indicator | Count |
|-----------|------:|
| Bookings created (201) | 0 |
| Bookings cancelled (204) | 0 |
| Booking conflicts (409) | 0 |
| Booking events handled by notification-worker | 11 |

#### Slowest traces (top 5)

| Trace id | Root | Services | Duration ms |
|----------|------|----------|------------:|
| `b00e5f632167c815063faea9c631ad74` | notification-worker: deliver booking.events:booking-dates-changed.v1 | booking-api, notification-worker | 197.7 |
| `9100a190e345616bdda0057859bf0bfb` | notification-worker: deliver booking.events:booking-created.v1 | booking-api, notification-worker | 179.7 |
| `60b3aeb4c4a747f565b7ca96ed59ff35` | notification-worker: deliver booking.events:booking-created.v1 | booking-api, notification-worker | 168.0 |
| `5871ed374b55cb73ff03e06bf3b1630c` | notification-worker: deliver booking.events:booking-dates-changed.v1 | booking-api, notification-worker | 134.8 |
| `8f0913fef75ff8bf278759fe0713047a` | notification-worker: deliver booking.events:booking-cancelled.v1 | booking-api, notification-worker | 129.8 |

#### Error spans

| Service | Span | Count |
|---------|------|------:|
| notification-worker | GET | 10 |

Recipes for single traces and correlation ids: [docs/quality/observability.md](observability.md).


</details>

<details><summary>search_load-cache-on</summary>

#### Telemetry report

Source: `/repo/observability/data` - window: 2026-12-08 18:36:38Z .. 2026-12-08 18:41:09Z - 69761 spans, 26772 server requests. Generated by `scripts/telemetry-report.ps1` (F-64).

#### Service RED (server spans per route)

| Service | Route | Requests | 4xx | 409 | 429 | 5xx | p50 ms | p95 ms | p99 ms |
|---------|-------|---------:|----:|----:|----:|----:|-------:|-------:|-------:|
| booking-api | `GET api/rooms/availability` | 11161 | 0 | 0 | 0 | 0 | 0.8 | 2.5 | 5.6 |
| booking-api | `GET internal/guests/{id:guid}/contact` | 4110 | 0 | 0 | 1789 | 0 | 1.3 | 2.0 | 2.9 |
| booking-api | `POST internal/auth/token` | 1 | 0 | 0 | 0 | 0 | 1.1 | 1.1 | 1.1 |
| gateway | `GET /api/rooms/availability` | 11161 | 0 | 0 | 0 | 0 | 1.3 | 3.4 | 74.4 |
| pricing-api | `GET /api/prices/quote` | 339 | 0 | 0 | 0 | 0 | 0.5 | 0.7 | 2.9 |

#### Dependencies

| Indicator | Value |
|-----------|------:|
| Availability cache hit ratio (hit / miss / bypass) | 81.8% (21020 / 4666 / 0) |
| Cache errors | 0 |
| Pricing fallbacks (static $100/night) | 0 |
| RabbitMQ messages ready (last scrape) | 0 |
| RabbitMQ dead-lettered messages (last scrape) | 0 |
| Database operations failed | 1943 |

#### Business

| Indicator | Count |
|-----------|------:|
| Bookings created (201) | 0 |
| Bookings cancelled (204) | 0 |
| Booking conflicts (409) | 0 |
| Booking events handled by notification-worker | 2320 |

#### Slowest traces (top 5)

| Trace id | Root | Services | Duration ms |
|----------|------|----------|------------:|
| `75117f94e129b2b276c5a875e155b6a9` | notification-worker: deliver booking.events:booking-cancelled.v1 | booking-api, notification-worker | 215,642.2 |
| `fa825e352eee2056e8c1bfff72ff873f` | notification-worker: deliver booking.events:booking-dates-changed.v1 | booking-api, notification-worker | 211,154.0 |
| `bb9df0b823949b6cd7e8bcd523b9da2f` | notification-worker: deliver booking.events:booking-cancelled.v1 | booking-api, notification-worker | 204,070.5 |
| `4012de69be2ca8150adff205451e0c56` | notification-worker: deliver booking.events:booking-cancelled.v1 | booking-api, notification-worker | 197,278.1 |
| `b8a569cc454ad2101fcd3b3e220fdeb2` | notification-worker: deliver booking.events:booking-cancelled.v1 | booking-api, notification-worker | 191,661.2 |

#### Error spans

| Service | Span | Count |
|---------|------|------:|
| notification-worker | GET | 1789 |
| notification-worker | message.handle | 26 |

Recipes for single traces and correlation ids: [docs/quality/observability.md](observability.md).


</details>

<details><summary>booking_journey</summary>

#### Telemetry report

Source: `/repo/observability/data` - window: 2026-12-08 18:43:08Z .. 2026-12-08 18:47:35Z - 311704 spans, 49737 server requests. Generated by `scripts/telemetry-report.ps1` (F-64).

#### Service RED (server spans per route)

| Service | Route | Requests | 4xx | 409 | 429 | 5xx | p50 ms | p95 ms | p99 ms |
|---------|-------|---------:|----:|----:|----:|----:|-------:|-------:|-------:|
| booking-api | `DELETE api/bookings/{id:guid}` | 2636 | 0 | 0 | 0 | 0 | 6.1 | 10.1 | 14.9 |
| booking-api | `GET api/bookings/{id:guid}` | 2635 | 0 | 0 | 0 | 0 | 1.7 | 2.7 | 4.5 |
| booking-api | `GET api/guests/{id:guid}/bookings` | 2635 | 0 | 0 | 0 | 0 | 2.7 | 4.1 | 6.3 |
| booking-api | `GET api/rooms/availability` | 2635 | 0 | 0 | 0 | 0 | 4.0 | 7.3 | 11.3 |
| booking-api | `GET internal/guests/{id:guid}/contact` | 4603 | 0 | 0 | 1968 | 0 | 1.1 | 2.0 | 3.5 |
| booking-api | `GET internal/rooms` | 1 | 0 | 0 | 0 | 0 | 2.0 | 2.0 | 2.0 |
| booking-api | `POST api/bookings` | 2635 | 0 | 0 | 0 | 0 | 6.8 | 11.5 | 16.4 |
| booking-api | `POST internal/auth/token` | 2 | 0 | 0 | 0 | 0 | 0.8 | 0.9 | 0.9 |
| booking-api | `PUT api/bookings/{id:guid}` | 2636 | 0 | 0 | 0 | 0 | 7.7 | 12.6 | 17.1 |
| gateway | `DELETE /api/{**rest}` | 2673 | 0 | 0 | 0 | 0 | 6.7 | 11.2 | 16.1 |
| gateway | `GET /api/{**rest}` | 5344 | 0 | 0 | 0 | 0 | 3.0 | 4.8 | 7.0 |
| gateway | `GET /api/rooms/availability` | 2672 | 0 | 0 | 0 | 0 | 4.8 | 8.6 | 13.1 |
| gateway | `POST /api/{**rest}` | 2672 | 0 | 0 | 0 | 0 | 7.6 | 12.6 | 18.4 |
| gateway | `PUT /api/{**rest}` | 2673 | 0 | 0 | 0 | 0 | 8.4 | 13.5 | 18.9 |
| pricing-api | `GET /api/prices/quote` | 13285 | 0 | 0 | 0 | 0 | 0.3 | 0.5 | 1.1 |

#### Dependencies

| Indicator | Value |
|-----------|------:|
| Availability cache hit ratio (hit / miss / bypass) | 73.3% (21020 / 7667 / 0) |
| Cache errors | 0 |
| Pricing fallbacks (static $100/night) | 0 |
| RabbitMQ messages ready (last scrape) | 4625 |
| RabbitMQ dead-lettered messages (last scrape) | 0 |
| Database operations failed | 1943 |

#### Business

| Indicator | Count |
|-----------|------:|
| Bookings created (201) | 2635 |
| Bookings cancelled (204) | 2636 |
| Booking conflicts (409) | 0 |
| Booking events handled by notification-worker | 2659 |

#### Slowest traces (top 5)

| Trace id | Root | Services | Duration ms |
|----------|------|----------|------------:|
| `87be0f5913b008082c069178086f6065` | gateway: POST /api/{**rest} | analytics-api, booking-api, gateway, notification-worker, pricing-api | 179,493.4 |
| `930f96efe5c4b79659591dd794624d0c` | gateway: PUT /api/{**rest} | analytics-api, booking-api, gateway, notification-worker, pricing-api | 179,463.9 |
| `d7e2d205a189277060650d605f1e7a14` | gateway: POST /api/{**rest} | analytics-api, booking-api, gateway, notification-worker, pricing-api | 179,402.3 |
| `d02c0504aa3f7c52df7bd27e419eab51` | gateway: PUT /api/{**rest} | analytics-api, booking-api, gateway, notification-worker, pricing-api | 179,372.1 |
| `ea6a108f125ac4d20a04e9a41ffe0d69` | gateway: POST /api/{**rest} | analytics-api, booking-api, gateway, notification-worker, pricing-api | 179,307.6 |

#### Error spans

| Service | Span | Count |
|---------|------|------:|
| notification-worker | GET | 1985 |
| notification-worker | message.handle | 18 |

Recipes for single traces and correlation ids: [docs/quality/observability.md](observability.md).


</details>

<details><summary>contention</summary>

#### Telemetry report

Source: `/repo/observability/data` - window: 2026-12-08 18:49:49Z .. 2026-12-08 18:49:49Z - 624 spans, 175 server requests. Generated by `scripts/telemetry-report.ps1` (F-64).

#### Service RED (server spans per route)

| Service | Route | Requests | 4xx | 409 | 429 | 5xx | p50 ms | p95 ms | p99 ms |
|---------|-------|---------:|----:|----:|----:|----:|-------:|-------:|-------:|
| booking-api | `GET api/rooms/availability` | 1 | 0 | 0 | 0 | 0 | 7.8 | 7.8 | 7.8 |
| booking-api | `GET internal/guests/{id:guid}/contact` | 16 | 0 | 0 | 7 | 0 | 1.9 | 189.3 | 189.3 |
| booking-api | `POST api/auth/token` | 2 | 0 | 0 | 0 | 0 | 51.2 | 51.3 | 51.3 |
| booking-api | `POST api/bookings` | 50 | 0 | 49 | 0 | 0 | 240.2 | 356.4 | 360.7 |
| gateway | `GET /api/rooms/availability` | 1 | 0 | 0 | 0 | 0 | 9.1 | 9.1 | 9.1 |
| gateway | `POST /api/{**rest}` | 50 | 0 | 49 | 0 | 0 | 257.2 | 370.3 | 381.1 |
| gateway | `POST /api/auth/token` | 2 | 0 | 0 | 0 | 0 | 52.2 | 52.3 | 52.3 |
| pricing-api | `GET /api/prices/quote` | 53 | 0 | 0 | 0 | 0 | 0.3 | 0.9 | 1.1 |

#### Dependencies

| Indicator | Value |
|-----------|------:|
| Availability cache hit ratio (hit / miss / bypass) | 73.3% (21020 / 7669 / 0) |
| Cache errors | 0 |
| Pricing fallbacks (static $100/night) | 0 |
| RabbitMQ messages ready (last scrape) | 3727 |
| RabbitMQ dead-lettered messages (last scrape) | 0 |
| Database operations failed | 1992 |

#### Business

| Indicator | Count |
|-----------|------:|
| Bookings created (201) | 1 |
| Bookings cancelled (204) | 0 |
| Booking conflicts (409) | 49 |
| Booking events handled by notification-worker | 8 |

#### Slowest traces (top 5)

| Trace id | Root | Services | Duration ms |
|----------|------|----------|------------:|
| `c747beac08659363b0f3f0fe67488c95` | gateway: POST /api/{**rest} | booking-api, gateway, pricing-api | 381.1 |
| `60ea545411cd8064b52e686461a0dc17` | gateway: POST /api/{**rest} | booking-api, gateway, pricing-api | 379.3 |
| `f2fb8d38b50cea5833c1224d98b48c87` | gateway: POST /api/{**rest} | booking-api, gateway, pricing-api | 370.3 |
| `702b052247544d2de8f3823bd6323a36` | gateway: POST /api/{**rest} | booking-api, gateway, pricing-api | 369.2 |
| `49e4a71533d8756d1d0ea208611b55d7` | gateway: POST /api/{**rest} | booking-api, gateway, pricing-api | 365.7 |

#### Error spans

| Service | Span | Count |
|---------|------|------:|
| gateway | POST | 49 |
| notification-worker | GET | 7 |
| notification-worker | message.handle | 1 |

Recipes for single traces and correlation ids: [docs/quality/observability.md](observability.md).


</details>

<details><summary>capacity</summary>

#### Telemetry report

Source: `/repo/observability/data` - window: 2026-12-08 18:50:57Z .. 2026-12-08 18:55:57Z - 318788 spans, 186993 server requests. Generated by `scripts/telemetry-report.ps1` (F-64).

#### Service RED (server spans per route)

| Service | Route | Requests | 4xx | 409 | 429 | 5xx | p50 ms | p95 ms | p99 ms |
|---------|-------|---------:|----:|----:|----:|----:|-------:|-------:|-------:|
| booking-api | `GET api/rooms/availability` | 90609 | 0 | 0 | 0 | 0 | 0.7 | 1.9 | 4.4 |
| booking-api | `GET internal/guests/{id:guid}/contact` | 5310 | 0 | 0 | 2301 | 0 | 1.4 | 2.4 | 3.9 |
| booking-api | `GET internal/rooms` | 2 | 0 | 0 | 0 | 0 | 1.6 | 2.9 | 2.9 |
| booking-api | `POST internal/auth/token` | 3 | 0 | 0 | 0 | 0 | 0.9 | 1.0 | 1.0 |
| gateway | `GET /api/rooms/availability` | 90609 | 0 | 0 | 0 | 0 | 1.2 | 3.3 | 6.9 |
| pricing-api | `GET /api/prices/quote` | 460 | 0 | 0 | 0 | 0 | 0.5 | 1.1 | 4.1 |

#### Dependencies

| Indicator | Value |
|-----------|------:|
| Availability cache hit ratio (hit / miss / bypass) | 92.8% (111032 / 8598 / 0) |
| Cache errors | 0 |
| Pricing fallbacks (static $100/night) | 0 |
| RabbitMQ messages ready (last scrape) | 0 |
| RabbitMQ dead-lettered messages (last scrape) | 0 |
| Database operations failed | 1992 |

#### Business

| Indicator | Count |
|-----------|------:|
| Bookings created (201) | 0 |
| Bookings cancelled (204) | 0 |
| Booking conflicts (409) | 0 |
| Booking events handled by notification-worker | 3009 |

#### Slowest traces (top 5)

| Trace id | Root | Services | Duration ms |
|----------|------|----------|------------:|
| `11e68341c9fa617e76cdfa0c32f51a02` | notification-worker: deliver booking.events:booking-created.v1 | booking-api, notification-worker | 913.4 |
| `e50100f737ef68f4dcc7fe45bc7c6fc6` | gateway: GET /api/rooms/availability | booking-api, gateway | 796.3 |
| `1f8439b50de5f6c9850fcb408db46e62` | gateway: GET /api/rooms/availability | booking-api, gateway | 794.2 |
| `b7f1e991ca40b6859d251f0de489833d` | gateway: GET /api/rooms/availability | booking-api, gateway | 790.9 |
| `e90434f930f5135616fd30fd18b573b2` | gateway: GET /api/rooms/availability | booking-api, gateway | 789.9 |

#### Error spans

| Service | Span | Count |
|---------|------|------:|
| notification-worker | GET | 2301 |
| notification-worker | message.handle | 35 |

Recipes for single traces and correlation ids: [docs/quality/observability.md](observability.md).


</details>

<details><summary>rate_limit</summary>

#### Telemetry report

Source: `/repo/observability/data` - window: 2026-12-08 19:08:45Z .. 2026-12-08 19:09:34Z - 167 spans, 70 server requests. Generated by `scripts/telemetry-report.ps1` (F-64).

#### Service RED (server spans per route)

| Service | Route | Requests | 4xx | 409 | 429 | 5xx | p50 ms | p95 ms | p99 ms |
|---------|-------|---------:|----:|----:|----:|----:|-------:|-------:|-------:|
| booking-api | `GET api/rooms/availability` | 30 | 0 | 0 | 0 | 0 | 3.3 | 8.2 | 194.3 |
| gateway | `GET /api/rooms/availability` | 40 | 0 | 0 | 10 | 0 | 5.5 | 48.0 | 257.1 |

#### Dependencies

| Indicator | Value |
|-----------|------:|
| Availability cache hit ratio (hit / miss / bypass) | 96.7% (29 / 1 / 0) |
| Cache errors | 0 |
| Pricing fallbacks (static $100/night) | 0 |
| RabbitMQ messages ready (last scrape) | 0 |
| RabbitMQ dead-lettered messages (last scrape) | 0 |
| Database operations failed | 1992 |

#### Business

| Indicator | Count |
|-----------|------:|
| Bookings created (201) | 0 |
| Bookings cancelled (204) | 0 |
| Booking conflicts (409) | 0 |
| Booking events handled by notification-worker | 0 |

#### Slowest traces (top 5)

| Trace id | Root | Services | Duration ms |
|----------|------|----------|------------:|
| `966421e1c6dc068f0e5729625a727981` | gateway: GET /api/rooms/availability | booking-api, gateway | 257.1 |
| `697e48f7aef34ff2e0605dad73fc8a72` | gateway: GET /api/rooms/availability | booking-api, gateway | 52.0 |
| `11ab1f9ffe5bf339870fe987b25459b1` | gateway: GET /api/rooms/availability | booking-api, gateway | 48.0 |
| `2b53b92a3c95449419c824e4a41256fc` | gateway: GET /api/rooms/availability | gateway | 38.0 |
| `e56c0e6c38a89aff847568c834c27eee` | gateway: GET /api/rooms/availability | booking-api, gateway | 16.1 |

#### Error spans

None.

Recipes for single traces and correlation ids: [docs/quality/observability.md](observability.md).


</details>

<details><summary>search_load-cache-off</summary>

#### Telemetry report

Source: `/repo/observability/data` - window: 2026-12-08 19:11:47Z .. 2026-12-08 19:16:18Z - 81975 spans, 41859 server requests. Generated by `scripts/telemetry-report.ps1` (F-64).

#### Service RED (server spans per route)

| Service | Route | Requests | 4xx | 409 | 429 | 5xx | p50 ms | p95 ms | p99 ms |
|---------|-------|---------:|----:|----:|----:|----:|-------:|-------:|-------:|
| booking-api | `GET api/rooms/availability` | 11164 | 0 | 0 | 0 | 0 | 3.2 | 7.9 | 13.9 |
| gateway | `GET /api/rooms/availability` | 11164 | 0 | 0 | 0 | 0 | 3.9 | 10.1 | 21.2 |
| pricing-api | `GET /api/prices/quote` | 19531 | 0 | 0 | 0 | 0 | 0.3 | 0.8 | 1.6 |

#### Dependencies

| Indicator | Value |
|-----------|------:|
| Availability cache hit ratio (hit / miss / bypass) | 18.8% (2100 / 9064 / 0) |
| Cache errors | 0 |
| Pricing fallbacks (static $100/night) | 0 |
| RabbitMQ messages ready (last scrape) | 0 |
| RabbitMQ dead-lettered messages (last scrape) | 0 |
| Database operations failed | 1992 |

#### Business

| Indicator | Count |
|-----------|------:|
| Bookings created (201) | 0 |
| Bookings cancelled (204) | 0 |
| Booking conflicts (409) | 0 |
| Booking events handled by notification-worker | 0 |

#### Slowest traces (top 5)

| Trace id | Root | Services | Duration ms |
|----------|------|----------|------------:|
| `e63ff52479b6d05c4626aa429a066c71` | gateway: GET /api/rooms/availability | booking-api, gateway | 492.9 |
| `a3361043e1545433ff5a56c75bb52ebb` | booking-api: GET | booking-api, pricing-api | 124.3 |
| `c7bf0e0d4af3b67b45dde70a20f37310` | booking-api: GET | booking-api, pricing-api | 112.1 |
| `7b0ea8eaae4e6d827f6881e476b35c0d` | booking-api: GET | booking-api, pricing-api | 111.9 |
| `caddb865c960499b5b78663764ddf190` | gateway: GET /api/rooms/availability | booking-api, gateway | 72.0 |

#### Error spans

None.

Recipes for single traces and correlation ids: [docs/quality/observability.md](observability.md).


</details>

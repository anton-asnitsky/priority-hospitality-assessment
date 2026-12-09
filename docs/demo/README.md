# Demo video (F-65, S-10)

[![Demo video: Hotel Booking Platform walkthrough](poster.jpg)](demo.mp4)

**[demo.mp4](demo.mp4)** (6 min, 1080p, 8.5 MB, captions burnt in; the same captions as subtitles in
[demo.srt](demo.srt)). It shows every mandatory requirement and all 25 bonuses on the running full-mode stack, in
the order a reviewer would check them. Nothing in it is mocked: each scene drives the real app or runs the command it
shows, against a fresh `docker compose --env-file deploy/full.env up` stack, and it was recorded by a script
([tools/demo](../../tools/demo/README.md)) so it can be recorded again after any change.

## Chapters

| Time | Chapter | What it shows | Requirements |
|------|---------|---------------|--------------|
| 0:00 | Title | Scope and chapter list | |
| 0:07 | 1 · Run it | `docker compose ps` of full mode (13 containers), health endpoints | B-01, B-04 |
| 0:24 | 2 · Architecture | C4 level 2: five services behind the YARP gateway, one database each, RabbitMQ, Redis, OpenTelemetry | R-32, S-07, B-02 |
| 0:32 | 3 · Guest journey | Search with inline validation and loading state, room and price filters, sign in from **Book**, book, change dates, a change by staff arriving live, the confirmation e-mails, summer pricing, the guest dashboard, cancel, the phone layout | R-01..R-10, R-20..R-26, A-02, B-06, B-07, B-12, B-13, B-23 |
| 1:59 | 4 · Guest extras | Stay preferences, loyalty points and tiers, GDPR export and erasure, Hebrew right to left, offline as a PWA | B-08, B-09, B-11, B-14, B-17 |
| 2:54 | 5 · Staff and admin | Analytics dashboard as Staff, the second hotel, the role and hotel matrix (owner, other guest, staff, staff of the other hotel, admin, no token) | B-10, B-15, B-16 |
| 3:36 | 6 · API and platform | Swagger UI, Problem Details (400, 409 double booking), booking history, audit log, the append-only event store and the CQRS read model, Redis keys and a correlated JSON log line, the 429 rate limit, a pricing quote, RabbitMQ queues, one booking traced across six services | R-01..R-14, R-31, S-05, A-04, B-03, B-05, B-06, B-18, B-21, B-22, B-23, B-25 |
| 5:20 | 7 · Quality and delivery | Coverage, k6 load test results, the latest CI runs and jobs (live from the GitHub API), the roadmap with estimate and actual hours | S-06, S-09, B-19, B-20, B-24 |

## Requirement index

| Requirement | At |
|-------------|----|
| R-01..R-04 REST, EF Core + PostgreSQL, validation and errors, authentication | 0:38, 0:53, 3:46 |
| R-05..R-10 the six endpoints | 0:42 (availability), 0:56 (create), 0:59 (get), 1:03 (update), 1:39 (cancel), 3:46 (guest bookings) |
| R-11..R-14 schema and audit log | 4:03 |
| R-20..R-22 `/search`, `/booking/:id`, `/guest/:id` | 0:35, 0:59, 1:34 |
| R-23..R-26 mobile-first, validation, loading states, routing | 1:50, 0:38, 0:42, throughout (URL bar) |
| R-30..R-32 README, Swagger, architecture | 3:38, 0:24 |
| B-01 Docker · B-02 gateway · B-03 cache · B-04 health · B-05 logs | 0:07 · 0:24 · 4:22 · 0:15 · 4:22 |
| B-06 pricing · B-07 e-mail · B-08 preferences · B-09 loyalty · B-10 hotels | 1:22, 4:49 · 1:14 · 2:02 · 2:11 · 3:12 |
| B-11 Hebrew · B-12 filters · B-13 real time · B-14 offline · B-15 analytics | 2:34 · 0:49 · 1:07 · 2:41 · 3:02 |
| B-16 roles · B-17 GDPR · B-18 rate limit · B-19 tests · B-20 load test | 3:22 · 2:17 · 4:37 · 5:22 · 5:29 |
| B-21 event store · B-22 CQRS · B-23 message queue · B-24 CI/CD · B-25 monitoring | 4:03 · 4:03 · 1:14, 4:56 · 5:36 · 5:04 |

## How it was recorded

Full mode with every pricing rule on ([tools/demo/demo.env](../../tools/demo/demo.env)) and the Aspire trace viewer
(`deploy/observability/compose.viewer.yaml`), on a fresh database. Before the recording the script books 43 stays
over the next 30 days through the API as Staff and Admin (for guest2, some cancelled), so the analytics dashboard has
data; analytics-api counts only bookings made after it started. Chromium runs headful at 125 % on a virtual 1080p
display, ffmpeg records the screen, and the captions are burnt into the band under the browser window.

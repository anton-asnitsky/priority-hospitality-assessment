# Roadmap tracker

Live status of the delivery plan. Plan and rationale: [`docs/product/roadmap.md`](docs/product/roadmap.md) -
features: [`docs/product/features-plan.md`](docs/product/features-plan.md) -
GitHub: [project board](https://github.com/users/anton-asnitsky/projects/3), [milestones](https://github.com/anton-asnitsky/priority-hospitality-assessment/milestones), [open issues](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues).

**Time tracking:** *Est.* is the Original Estimate (focused hours, fixed at planning). *Started* / *Ended* / *Actual* mirror the [project board](https://github.com/users/anton-asnitsky/projects/3) fields, filled automatically when an issue is first assigned and when it is closed.

**Status legend:** ⬜ To do · 🟦 In progress · 🟨 In review · ✅ Done · ⏸️ Deferred

## Gates

| Gate | Status | Date |
|------|--------|------|
| G0 Project setup (AI-DLC, teams, .gitignore) | ✅ Done (PR #38) | 2026-12-06 |
| G1 Ideation -> Inception (vision; bonus scope decided: all 25 in) | ✅ Approved | 2026-12-06 |
| G2 Inception -> Construction (features plan, roadmap, architecture D-01..D-24) | ✅ Approved | 2026-12-06 |
| G3 per unit (bolt) | ✅ Every feature PR reviewed and merged by Anton (PRs #51-#140) | 2026-12-06 .. 2026-12-09 |
| G4 Submission | ⬜ Open: see [Open items](#open-items) | |

## Summary

All 47 planned features across M0-M7 are done and merged (last: F-65 demo video, PR #140, 2026-12-09); every issue in milestones M0-M7 is closed.

## Open items

What is still genuinely open after the last feature merged (checked 2026-12-13 against `main`, issues, PRs and the threat model):

| Item | What is left | Owner |
|------|--------------|-------|
| G4 submission gate | Exit criteria per [`docs/aidlc/README.md`](docs/aidlc/README.md): clean-clone `docker compose up` and README check, coverage and architecture diagram (both in place), and the **retro**, which is not written yet (`docs/aidlc/retros/` is empty). Then Anton signs off | Anton |
| Final release | Only `v1.0.0` (M4, 2026-12-07) is tagged; M5-M7 are unreleased. A final `vX.Y.Z` tag publishes the images and a GitHub Release for the submitted state | Anton |
| GitHub milestones | M0-M7 are still open on GitHub with 0 open issues each; close them | Anton |
| Dependabot PRs | [#142](https://github.com/anton-asnitsky/priority-hospitality-assessment/pull/142) base images, [#143](https://github.com/anton-asnitsky/priority-hospitality-assessment/pull/143) `@microsoft/signalr` 11 (major), [#144](https://github.com/anton-asnitsky/priority-hospitality-assessment/pull/144) MailKit 5 (major): merge, or close until after submission | Anton |
| Residual risks proposed, not accepted | In [`docs/security/threat-model.md`](docs/security/threat-model.md): RR-09 extensions from T-21 (pricing fails open, rogue quotes), T-38 (RabbitMQ management UI), T-39 (outbox rows deletable), T-42 (Mailpit without login); T-32 (event store triggers and no hash chain); T-62 (occupancy rows deletable, no scheduled `verify`). Accept or record as known limitations | Anton |


## M0 Foundation

| ID | Feature | Priority | Est. (h) | Started | Ended | Actual (h) | Team | Issue | Status |
|----|---------|----------|----------|---------|-------|------------|------|-------|--------|
| F-01 | Solution scaffold (.NET Clean Architecture + Vite React TS) | Must | 0.5 | 2026-12-06 | 2026-12-06 | 3 | Dev | [#1](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/1) | ✅ |
| F-02 | CI baseline (build, test, lint, coverage artifact) | Must | 0.25 | 2026-12-06 | 2026-12-06 | 0.25 | DevOps | [#2](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/2) | ✅ |
| F-03 | Local PostgreSQL via docker-compose + config/.env.example | Must | 0.25 | 2026-12-06 | 2026-12-07 | 0.25 | DevOps | [#3](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/3) | ✅ |

## M1 Backend core

| ID | Feature | Priority | Est. (h) | Started | Ended | Actual (h) | Team | Issue | Status |
|----|---------|----------|----------|---------|-------|------------|------|-------|--------|
| F-10 | Data model, EF Core configuration, initial migration, seed | Must | 0.5 | 2026-12-07 | 2026-12-07 | 0.25 | DBA | [#4](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/4) | ✅ |
| F-11 | Mock JWT auth: token endpoint, demo users, auth middleware | Must | 0.25 | 2026-12-07 | 2026-12-07 | 0.25 | Security | [#5](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/5) | ✅ |
| F-12 | Room availability search | Must | 0.25 | 2026-12-07 | 2026-12-07 | 0.25 | Dev | [#6](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/6) | ✅ |
| F-13 | Create booking | Must | 0.5 | 2026-12-07 | 2026-12-07 | 0.4 | Dev | [#7](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/7) | ✅ |
| F-14 | Get and update booking | Must | 0.25 | 2026-12-07 | 2026-12-07 | 0.3 | Dev | [#8](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/8) | ✅ |
| F-15 | Cancel booking (soft delete) | Must | 0.1 | 2026-12-07 | 2026-12-07 | 0.35 | Dev | [#9](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/9) | ✅ |
| F-16 | Guest booking history | Must | 0.15 | 2026-12-07 | 2026-12-07 | 0.2 | Dev | [#10](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/10) | ✅ |
| F-17 | Validation & error handling (FluentValidation + ProblemDetails) | Must | 0.25 | 2026-12-07 | 2026-12-07 | 0.25 | Dev | [#11](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/11) | ✅ |
| F-18 | Audit logging (SaveChanges interceptor) | Must | 0.25 | 2026-12-07 | 2026-12-07 | 0.2 | DBA | [#12](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/12) | ✅ |

## M2 Frontend core

| ID | Feature | Priority | Est. (h) | Started | Ended | Actual (h) | Team | Issue | Status |
|----|---------|----------|----------|---------|-------|------------|------|-------|--------|
| F-20 | App shell: routing, layout, API client, demo login | Must | 0.4 | 2026-12-07 | 2026-12-07 | 0.3 | Dev | [#13](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/13) | ✅ |
| F-21 | `/search` page | Must | 0.4 | 2026-12-07 | 2026-12-07 | 0.4 | Dev | [#14](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/14) | ✅ |
| F-22 | `/booking/:id` view / edit / cancel | Must | 0.4 | 2026-12-07 | 2026-12-07 | 0.2 | Dev | [#15](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/15) | ✅ |
| F-23 | `/guest/:id` dashboard | Must | 0.3 | 2026-12-07 | 2026-12-07 | 0.15 | Dev | [#16](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/16) | ✅ |

## M3 Docs & submission

| ID | Feature | Priority | Est. (h) | Started | Ended | Actual (h) | Team | Issue | Status |
|----|---------|----------|----------|---------|-------|------------|------|-------|--------|
| F-30 | README with setup instructions | Must | 0.15 | 2026-12-07 | 2026-12-07 | 0.1 | Dev | [#17](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/17) | ✅ |
| F-31 | OpenAPI / Swagger documentation | Must | 0.15 | 2026-12-07 | 2026-12-07 | 0.25 | Dev | [#18](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/18) | ✅ |
| F-32 | Architecture overview, diagram, ADRs | Must | 0.25 | 2026-12-06 | 2026-12-06 | 2.25 | Architecture | [#19](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/19) | ✅ |
| F-33 | Test coverage report | Must | 0.1 | 2026-12-07 | 2026-12-07 | 0.25 | Dev | [#20](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/20) | ✅ |
| F-34 | Idempotent SQL migration scripts | Must | 0.05 | 2026-12-07 | 2026-12-07 | 0.25 | DBA | [#21](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/21) | ✅ |

## M4 Platform & quality

| ID | Feature | Priority | Est. (h) | Started | Ended | Actual (h) | Team | Issue | Status |
|----|---------|----------|----------|---------|-------|------------|------|-------|--------|
| F-40 | Full-stack Docker containerisation | Should | 1 | 2026-12-07 | 2026-12-07 | 0.35 | DevOps | [#22](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/22) | ✅ |
| F-41 | Health check endpoints (live / ready) | Should | 0.5 | 2026-12-07 | 2026-12-07 | 0.45 | DevOps | [#23](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/23) | ✅ |
| F-42 | Structured logging with correlation IDs | Should | 1 | 2026-12-07 | 2026-12-07 | 0.3 | DevOps | [#24](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/24) | ✅ |
| F-43 | CI/CD: security scans, images to GHCR, release | Should | 1 | 2026-12-07 | 2026-12-07 | 0.5 | DevOps | [#25](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/25) | ✅ |
| F-44 | API integration & E2E test suites | Should | 2 | 2026-12-07 | 2026-12-07 | 0.85 | Dev | [#26](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/26) | ✅ |
| F-45 | Role-based access (Guest / Staff / Admin) | Should | 1 | 2026-12-07 | 2026-12-07 | 0.3 | Security | [#27](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/27) | ✅ |
| F-46 | Rate limiting on availability search | Should | 0.5 | 2026-12-07 | 2026-12-07 | 0.3 | Security | [#28](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/28) | ✅ |

## M5 Distributed architecture

| ID | Feature | Priority | Est. (h) | Started | Ended | Actual (h) | Team | Issue | Status |
|----|---------|----------|----------|---------|-------|------------|------|-------|--------|
| F-50 | API Gateway (YARP) | Could | 1 | 2026-12-07 | 2026-12-07 | 0.67 | DevOps | [#29](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/29) | ✅ |
| F-51 | Redis caching for availability | Could | 1 | 2026-12-07 | 2026-12-07 | 0.57 | Dev | [#30](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/30) | ✅ |
| F-52 | Notification service via RabbitMQ + mock SMTP | Could | 2 | 2026-12-07 | 2026-12-07 | 2.16 | Dev | [#31](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/31) | ✅ |
| F-53 | Pricing microservice (dynamic: occupancy / season) | Could | 2 | 2026-12-07 | 2026-12-07 | 3.13 | Dev | [#39](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/39) | ✅ |
| F-54 | Event-sourced audit trail (event store) | Could | 2 | 2026-12-07 | 2026-12-07 | 0.50 | DBA | [#40](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/40) | ✅ |
| F-55 | CQRS: separate read / write models | Could | 2 | 2026-12-07 | 2026-12-08 | 8.58 | Dev | [#41](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/41) | ✅ |

## M6 Experience & compliance

F-47 is delivered first in M6, after M5 (Anton, D-24).

| ID | Feature | Priority | Est. (h) | Started | Ended | Actual (h) | Team | Issue | Status |
|----|---------|----------|----------|---------|-------|------------|------|-------|--------|
| F-47 | Local Kubernetes deployment with Terragrunt/OpenTofu (option B) | Could | 3.5 | 2026-12-08 | 2026-12-08 | 3.29 | DevOps | [#49](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/49) | ✅ |
| F-60 | English + Hebrew with RTL | Could | 2 | 2026-12-08 | 2026-12-08 | 0.26 | Product | [#32](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/32) | ✅ |
| F-61 | Advanced search filters (room type, price range) | Could | 1 | 2026-12-08 | 2026-12-08 | 0.36 | Dev | [#33](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/33) | ✅ |
| F-62 | GDPR data export & erasure | Could | 1 | 2026-12-08 | 2026-12-08 | 1.54 | Security | [#34](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/34) | ✅ |
| F-63 | Load testing with documented results | Could | 1 | 2026-12-08 | 2026-12-08 | 4.95 | Dev | [#35](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/35) | ✅ |
| F-64 | Monitoring: OpenTelemetry + dashboard | Could | 1 | 2026-12-08 | 2026-12-08 | 2.26 | DevOps | [#36](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/36) | ✅ |
| F-66 | Real-time booking status updates (WebSocket / SignalR) | Could | 1 | 2026-12-08 | 2026-12-08 | 1.13 | Dev | [#42](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/42) | ✅ |
| F-67 | PWA with offline capability | Could | 2 | 2026-12-08 | 2026-12-08 | 0.77 | Dev | [#43](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/43) | ✅ |
| F-68 | Analytics dashboard (booking trends, occupancy) | Could | 2 | 2026-12-08 | 2026-12-08 | 1.16 | Dev | [#44](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/44) | ✅ |

## M7 Guest & business extensions

F-65 (demo video) moved here from M6 as the very last task, so the video shows the finished product (Anton, 2026-12-08).

| ID | Feature | Priority | Est. (h) | Started | Ended | Actual (h) | Team | Issue | Status |
|----|---------|----------|----------|---------|-------|------------|------|-------|--------|
| F-70 | Guest preferences (room, dietary) | Could | 1 | 2026-12-08 | 2026-12-08 | 0.96 | Dev | [#45](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/45) | ✅ |
| F-71 | Loyalty program (points, tiers) | Could | 2 | 2026-12-08 | 2026-12-08 | 2.44 | Dev | [#46](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/46) | ✅ |
| F-72 | Multi-property support | Could | 3 | 2026-12-08 | 2026-12-09 | 7.75 | DBA | [#47](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/47) | ✅ |
| F-65 | Demo video | Could | 0.5 | 2026-12-09 | 2026-12-09 | 1.15 | Product | [#37](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/37) | ✅ |

## Change log

| Date | Change |
|------|--------|
| 2026-12-06 | Roadmap created by the product team; 37 issues across milestones M0-M6 |
| 2026-12-06 | Added time management fields (Original Estimate, Started At, Ended At, Actual) for planned vs actual tracking |
| 2026-12-06 | Anton: all 25 bonuses in scope. Added F-53..F-55 (M5), F-66..F-68 (M6), new milestone M7 with F-70..F-72; 46 issues total |
| 2026-12-06 | F-32 architecture merged (PR #48); **G2 approved by Anton** (D-01..D-24). Added F-47 local Kubernetes option B (M6, after M5 per D-24); re-estimates: F-52 +1-1.5 h (in-house messaging, D-01), F-64 +0.5 h (local viewer, D-19); 47 issues total |
| 2026-12-06 | F-02 CI baseline merged (PR #51); required check `ci-gate`. Fixed `scripts/task.ps1` issue lookup (`[F-xx]` was read as a wildcard class) |
| 2026-12-06 | F-01 solution scaffold merged (PR #55); first real `backend` / `frontend` CI runs. Actual 3 h vs 0.5 h estimate is wall-clock start-to-merge (includes review wait and the SHA-256/SourceLink CI fix). Decisions: Shouldly, xUnit v3 on VSTest, TypeScript 6.0 |
| 2026-12-07 | F-03 local PostgreSQL merged (PR #58); **M0 Foundation complete**. Actual 0.25 h active work (8.75 h wall clock incl. the overnight wait for merge) |
| 2026-12-07 | F-10 data model merged (PR #59): exclusion constraint, ADR 0018 grant matrix, append-only audit log, seed; 40 Testcontainers tests; CI checks migrations vs model and `db/scripts/booking.sql` |
| 2026-12-07 | F-11 mock JWT auth merged (PR #61): HS256 token endpoint, demo users, deny-by-default policies, per-IP and per-username rate limiting. `scripts/task.ps1 end` now fills Started At / Ended At / Actual from the recorded issue comments, so the board can be backfilled for tasks started by an agent |
| 2026-12-07 | Board automation: `task.ps1 end` fills dates from the issue comments (PR #62); board workflows pinned to SHAs, waiting on `PROJECT_URL` + `ADD_TO_PROJECT_PAT` settings (PR #63) |
| 2026-12-07 | F-17 validation & error handling merged (PR #64): ProblemDetails with `code` + `traceId` everywhere, FluentValidation decorators, stay-date rules in the hotel time zone (`Hotel:TimeZone`, D-09), database errors translated (overlap -> 409) |
| 2026-12-07 | F-12 availability search merged (PR #65): `available_rooms` SQL function (inlined, served by the exclusion constraint's GiST index), anonymous `GET /api/rooms/availability`, $100/night; booking horizon 18 months (`checkin_too_far`, Anton's decision) |
| 2026-12-07 | F-13 create booking merged (PR #66): `POST /api/bookings` (guests book for themselves, staff for a named guest), per-room advisory lock + deadlock retry so concurrent requests give one 201 and 409 `room_unavailable` for the rest |
| 2026-12-07 | F-18 audit logging merged (PR #68): `Booking` raises domain events; a SaveChanges interceptor writes AuditLog rows in the same transaction (actor `sub`, trace id, ids/dates/amount only) |
| 2026-12-07 | F-14 get and update booking merged (PR #70): owner/staff `GET`, `PUT` re-checks availability excluding itself and recalculates the total, audit `Updated` with from/to; changes close the day before check-in (Anton's decision) |
| 2026-12-07 | F-15 cancel booking merged (PR #71): `DELETE` is a soft delete that frees the nights, idempotent 204, audit `Cancelled`; cancellation closes the day before check-in, like changes (Anton's decision) |
| 2026-12-07 | F-16 guest booking history merged (PR #72): newest check-in first, status filter, paging; a Guest gets 403 for any other guest id (no existence oracle). **M1 Booking API complete** |
| 2026-12-07 | `/search` initial JS budget raised from 150 to 220 kB gzip (Anton): the F-20 shell alone measures 208 kB with the approved stack |
| 2026-12-07 | F-20 app shell merged (PR #73): React Router with protected routes, Orval client (CI fails on drift), in-memory demo login, global toast for network and server failures, AntD zero-runtime CSS, bundle check in `npm run build` |
| 2026-12-07 | `/search` initial JS budget raised from 220 to 260 kB gzip (Anton): the real F-21 page measures 243 kB with React Hook Form and Zod; the AntD date picker (+71 kB) is replaced by the native date input |
| 2026-12-07 | F-21 `/search` page merged (PR #74): stay in the URL, native date inputs with the API's rules (shared `zod/mini` schema), skeleton / empty / error + Retry states, room cards, Book via login for signed-out visitors, 409 refreshes the list |
| 2026-12-07 | F-22 `/booking/:id` merged (PR #75): details and status, edit dates for the same room (shared stay-dates form), cancel with confirmation, read-only once cancelled or from the check-in day, own pages for 404/403 |
| 2026-12-07 | F-23 `/guest/:id` dashboard merged (PR #76): Upcoming / Past / Cancelled tabs by the hotel's today, rows link to bookings, paging on demand, empty state with search CTA. **M2 Frontend core complete** |
| 2026-12-07 | F-30 README merged (PR #77): verified quick start, test, API and page tables, docs links; dev-only `ConnectionStrings:BookingDb` so `dotnet run` works out of the box |
| 2026-12-07 | F-31 Swagger merged (PR #78): Swagger UI at `/swagger` in Development only, serving the approved `docs/api/openapi.yaml` unchanged; a test fails if the API's routes and the contract differ, another proves Production serves nothing there |
| 2026-12-07 | F-33 coverage merged (PR #79): ReportGenerator HTML + job summaries for backend and frontend; CI fails if Domain or Application drops under 80 % lines or the frontend under its floors; baseline in `docs/quality/coverage.md` (backend 97.3 %, frontend 95.7 % lines) |
| 2026-12-07 | F-34 SQL script merged (PR #80): tests prove a database built from `db/scripts/booking.sql` equals the migrated one and re-applying changes nothing; `/health/ready` checks the database (503 when down or unmigrated). **M3 complete: all mandatory scope delivered** |
| 2026-12-07 | F-40 containers merged (PR #81): `docker compose up -d --build --wait` runs db, migrate (`db/scripts/booking.sql`), booking-api and frontend with health checks, non-root read-only containers and loopback ports; no committed signing key (ephemeral per start); opt-in Swagger UI (`SWAGGER_UI=true`, Anton); CI `compose-smoke` drives the stack end to end |
| 2026-12-07 | F-41 health checks merged (PR #82): `/health/live` stays 200 while `/health/ready` turns 503 when the database stops and recovers when it returns; CI `compose-smoke` proves it on the real stack |
| 2026-12-07 | F-42 logging merged (PR #83): compact JSON logs on stdout with `correlation.id` and `service.name`; `X-Correlation-ID` validated or generated (UUIDv7), echoed on every response and stored on audit rows; compose-smoke checks the log line and scans the logs for tokens and e-mail addresses |
| 2026-12-07 | F-43 CI/CD merged (PR #84): gitleaks, Trivy (config, lock files, images), CodeQL and dependency review gate every PR, plus a weekly run; `vX.Y.Z` tags publish multi-arch images to GHCR with SBOM, provenance and signed attestations, and a GitHub Release with coverage; base images pinned by digest. v1.0.0 released |
| 2026-12-07 | F-44 test suites merged (PR #86): Playwright journeys (search and book, edit and cancel, guest history) run against the compose stack in CI with axe-core accessibility and CSP checks; the CSP nonce fallback (D-14) replaces runtime inline styles, so `'unsafe-inline'` stays out of the policy; endpoint-to-test map in `docs/quality/test-suites.md` |
| 2026-12-07 | F-45 RBAC merged (PR #87): Admin-only `GET /api/audit-log` (entity and time filters, newest first, `no-store`, reads logged); `RoleMatrixTests` checks every route against the ADR 0014 matrix and walks Guest / Staff / Admin through the booking endpoints. Follow-up: a `(Timestamp, Id)` index for unfiltered audit reads |
| 2026-12-07 | F-46 search rate limit merged (PR #88): 30 searches/min per IP or 60 per user, 429 + `Retry-After`; booking-api trusts `X-Forwarded-For` only from the frontend's fixed address, so per-IP limits (search and sign-in) count browsers; Retry countdown in the SPA. **M4 complete** |
| 2026-12-07 | F-50 API gateway merged (PR #89): YARP as the single entry point in full mode (`deploy/full.env`), ES256 tokens with an internal JWKS, edge CORS, rate limits and token pre-check; security review findings fixed, RR-18 accepted by Anton |
| 2026-12-07 | F-51 availability cache merged (PR #90): HybridCache + Redis with per-month generation tokens (tag invalidation is not cross-instance, ADR 0013 fallback), invalidated after each booking commit; Redis outage = search from the database, readiness Degraded |
| 2026-12-07 | F-52 notifications merged in four parts (PRs #91-#94): transactional outbox to RabbitMQ, `Idempotency-Key` on booking creation, internal guest-contact API with client-credentials service tokens, and the notification-worker (quorum queues, 10s/1m/5m retry tiers, dead-letter queue, inbox idempotency) sending EN+HE e-mails to Mailpit; RR-19 accepted by Anton, T-42 Mailpit residual proposed |
| 2026-12-07 | F-53 pricing merged in three parts (PRs #96-#98): booking-api `/internal/rooms` for the inventory; pricing-api with its own database, opt-in summer, holiday and occupancy rules (occupancy from booking events, optimistic concurrency on the projection) and an anonymous gateway route; booking-api prices search, create and change through it (Kiota client, 1 s budget, retries, circuit breaker) with a $100 `Fallback`, storing `PriceSource`; RR-19 extended to the pricing demo secret by Anton, fail-open and rogue-quote residuals proposed for RR-09 |
| 2026-12-07 | F-54 event store merged (PR #100): booking changes appended to the append-only `BookingEvents` table in the same transaction (grants plus UPDATE/DELETE/TRUNCATE triggers, T-32), AuditLog projected from the stored events by `EventId`, outbox sharing event id and stream version, `BookingReplayer` replay-equals-state tests, `BookingImported` baseline continuing published stream versions (ADR 0007 note); hash chain and T-32 residual proposed, not accepted |
| 2026-12-08 | F-55 CQRS merged (PR #102): inline read models `read.RoomNightOccupancy` and `read.GuestBookingHistory` in the booking transaction (foreign keys, least-privilege grants), availability and guest history read them, `projections verify|rebuild` replays `BookingEvents`, architecture tests pin the command/query split; scheduled verify and occupancy retention proposed, not accepted (T-62). Actual includes the overnight wait for the merge |
| 2026-12-08 | F-47 local Kubernetes option B merged (PR #106): `pwsh scripts/k8s.ps1 up [-Profile full]` on kind via Terragrunt/OpenTofu, default-deny NetworkPolicies with CI negative tests, generated secrets in encrypted state, `iac-lint` + `k8s-smoke` CI; Windows spike passed on Anton's PC (Norton HTTPS Scanning must be paused). RR-16 accepted by Anton |
| 2026-12-08 | F-60 English + Hebrew merged (PR #108): header language switch, Hebrew right to left with AntD `he_IL` (one lazy chunk, `/search` 247.7 of 260 kB), choice remembered and Hebrew browsers open in Hebrew, Hebrew plurals, logical-CSS check, Hebrew RTL E2E journey; security and UX reviews approved |
| 2026-12-08 | F-61 search filters merged (PR #110): optional `roomType` (repeatable), `minPrice`, `maxPrice` on `GET /api/rooms/availability` (inclusive on the nightly rate), applied in memory to the cached result so filters share one cache entry per stay; `/search` filter panel kept in the URL, English and Hebrew, filter E2E journey; security review approved |
| 2026-12-08 | F-66 real-time updates merged (PR #114): SignalR hub `/hubs/bookings` with groups from the token only, WebSockets only, 5 connections per user, closed on token expiry; push after the commit (in process in the core stack, from `booking.realtime-push` with messaging on); `/booking/:id` and `/guest/:id` update live with a live-status line, English and Hebrew; nginx and gateway `/hubs` routes; live-updates E2E journey; security and UX reviews approved with follow-ups done. RR-26 (no backplane while booking-api runs one replica) proposed, accepted by Anton later the same day (PR #117) |
| 2026-12-08 | F-62 GDPR export and erasure merged (PR #113): `GET /api/guests/{id}/export` (self or Admin, 3 per hour, no-store attachment) and `POST /api/guests/{id}/erase` (typed `ERASE`, 409 with active bookings) anonymising the guest in place with an `ErasedGuests` tombstone, `GuestErased` event to event store, audit and outbox; per-guest advisory lock against concurrent bookings; erased guests' tokens refused; contact lookup 410 and the notification worker purges the send log; "Your data" section on `/guest/:id`, English and Hebrew; security and DBA reviews approved. RR-22..RR-25 accepted by Anton |
| 2026-12-08 | F-64 monitoring merged (PR #115): OpenTelemetry traces, metrics and logs from gateway, booking-api, pricing-api and notification-worker through an OTel collector into rotating OTLP JSON files; one trace from the gateway through the outbox and RabbitMQ to the worker; gateway distrusts inbound trace context; PII redaction in Serilog and the collector with a CI scan of files and stdout; Datadog overlay with dashboard and monitors as code; opt-in Aspire dashboard viewer; telemetry report script; option B `hotel-observability` chart and NetworkPolicy flows (D-24). RR-20 and RR-21 accepted by Anton |
| 2026-12-08 | F-67 PWA merged (PR #120): installable (manifest, own Workbox service worker, network-first `index.html` for a fresh CSP nonce, never `/api` or `/hubs`), update prompt; a guest's own history and last 5 opened bookings saved in IndexedDB for 7 days (never staff, never a token; deleted on sign-out, erasure, user switch); offline banner, read-only pages, every change disabled with no replay; after a reload offline the owner's bookings of the last 24 h shown read-only; offline E2E journey; security and UX reviews approved with follow-ups done. **RR-27 accepted by Anton** |
| 2026-12-08 | F-68 analytics dashboard merged (PR #121): `analytics-api` read side fed by booking events (D-10) into `BookingFacts` (no personal data; stream version for state, booking and cancellation times kept across reordered queues), room inventory from booking-api (`rooms.read`); occupancy per night, bookings and cancellations per day and revenue by room type for a date range, Staff (own hotels) and Admin only, ES256 tokens checked against booking-api's JWKS, `no-store`, 60/min per user; `/analytics` page with SVG charts and tables, English and Hebrew; gateway route, compose `analytics`/`full` profiles, option B values and NetworkPolicy flows; analytics smoke and E2E in CI; security and DBA reviews approved with conditions fixed. RR-28, RR-29 and the RR-19 `analytics` client extension accepted by Anton. Gitleaks allowlist landed separately in PR #123 |
| 2026-12-08 | F-70 guest preferences merged (PR #126): `GET/PUT /api/guests/{id}/preferences` in the Booking preferences module (room type, floor, bed, 8 coded dietary restrictions); codes only in the API and database CHECKs, dietary data only with explicit consent; the guest writes their own, Staff read for a guest with a current or recent stay, Admin read (no consent time for either); `no-store`, 60/min per user, Staff/Admin reads in the security log; in the GDPR export and deleted on erasure under the guest lock; `/guest/:id/preferences` page, Staff card on `/booking/:id` and `/search` room-filter pre-fill, English and Hebrew; security, DBA and UX reviews approved with conditions fixed. **RR-30 accepted by Anton** |
| 2026-12-08 | F-71 loyalty program part 1 merged (PR #128): `loyalty-api` (D-10) fed by booking events: 10 points per $1, pending until the check-out day in the hotel zone, adjusted by the difference on a date change and reversed on cancellation (per-booking stream version, one ledger entry per event); tiers Silver 5,000 / Gold 10,000 / Platinum 25,000 with discount and late-checkout flags; append-only `PointsLedger` (`loyalty_app` SELECT/INSERT only); Admin adjustments with a coded reason and no debit below zero; GDPR export and erasure (`member_erased` 404); `LoyaltyTierChanged` through loyalty's own outbox to `loyalty.events`, tier-upgrade e-mail in English and Hebrew; `/guest/:id/loyalty` page in English and Hebrew; gateway route, compose `loyalty`/`full` profiles, option B values and NetworkPolicy flows; loyalty smoke in CI; security, DBA and UX reviews approved with conditions fixed. **RR-33, RR-34 and RR-35 accepted by Anton.** Part 2 (tier discount in Pricing) in progress; #46 stays open until it merges |
| 2026-12-08 | F-71 loyalty program part 2 merged (PR #130), F-71 done: members' bookings are charged with their tier discount (Silver -2 %, Gold -5 %, Platinum -10 %, `loyalty:{tier}` in `appliedRules`); pricing-api keeps a `MemberTiers` projection of `LoyaltyTierChanged` and `GuestErased` (versioned, erasure tombstone, no DELETE grant) and applies the tier only for booking-api's own short-lived token (`aud` `pricing-api`, scope `prices.member`); search stays public, everyone else gets the public price; ADR 0014 matrix narrowed; security and DBA reviews' findings fixed. **RR-37, RR-38 and RR-39 accepted by Anton.** #46 closed |
| 2026-12-08 | F-63 load testing merged (PR #125), **M6 complete**: k6 scenarios (smoke, search with cache on/off, booking journey, contention, capacity, rate limit, soak) against the full compose stack with a load-test overlay that raises only per-client limits; per-scenario telemetry and `docker stats` in `docs/quality/performance.md`; k6 smoke on every PR and push to main, full run on PRs touching load-test files or on manual dispatch (p95 gated, p99 report-only on CI runners). Findings P-1..P-4; P-4 (gateway/API JWKS first-request race) fixed with regression tests. **RR-31, RR-32 and RR-36 accepted by Anton** |
| 2026-12-09 | F-72 multi-property support merged in three parts, F-72 done. Part 1 (PR #132): `Hotels` catalogue (name, city, IANA time zone), second hotel Red Sea Resort (rooms 13-20), composite FK so a booking's hotel is its room's, optional `hotelId` on search, booking and guest history (default 1, mandatory behaviour unchanged), anonymous `GET /api/hotels`, dates checked against each hotel's own zone. Part 2 (PR #133): Staff scoped to their hotels by a `hotel_ids` claim (bookings, guest history, preferences, SignalR groups, analytics without a hotel-1 default), demo user `staff2` for the Red Sea Resort. Part 3 (PR #134): hotel selector on `/search` (lazy, inside the 260 kB budget), hotel named in results, booking and guest pages, English and Hebrew. Security, DBA and UX reviews approved with conditions fixed. RR-28 and RR-41 closed, **RR-40 and RR-42 accepted by Anton.** #47 closed |
| 2026-12-09 | F-30 README follow-up merged (PR #138, issue #137, requested by Anton after F-63 and F-72): the README now opens with the assessment alignment (evaluation emphasis, R-xx, S-xx, all 25 B-xx and A-xx mapped to the delivering feature and where to see it, plus the Team Leader view: SDLC, planning, task management, DevOps), then quick start, a core/full-mode feature tour, deployment options, tests, API, frontend, docs, process, CI/CD and a developer reference; adds F-54/F-55, F-66 and F-70, which it did not describe before |
| 2026-12-09 | F-65 demo video merged (PR #140): 6-minute walkthrough of every requirement and all 25 bonuses in `docs/demo/`, recorded by `tools/demo/record.cjs`; **M7 complete**, every planned feature done |
| 2026-12-13 | Roadmap reviewed against merged PRs and git history: all features confirmed done; G3 row added; summary and open items (G4 gate and retro, final release, open milestones, Dependabot PRs, unaccepted residual risks) added; F-66 entry updated for RR-26's acceptance |

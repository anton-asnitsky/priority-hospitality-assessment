# Roadmap tracker

Live status of the delivery plan. Plan and rationale: [`docs/product/roadmap.md`](docs/product/roadmap.md) -
features: [`docs/product/features-plan.md`](docs/product/features-plan.md) -
GitHub: [project board](https://github.com/users/anton-asnitsky/projects/3), [milestones](https://github.com/anton-asnitsky/priority-hospitality-assessment/milestones), [open issues](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues).

**Status legend:** ⬜ To do · 🟦 In progress · 🟨 In review · ✅ Done · ⏸️ Deferred

## Gates

| Gate | Status | Date |
|------|--------|------|
| G0 Project setup (AI-DLC, teams, .gitignore) | 🟨 In review (setup PR) | 2026-12-06 |
| G1 Ideation -> Inception (vision; bonus scope decided: all 25 in) | 🟨 Awaiting vision approval | |
| G2 Inception -> Construction (features plan, roadmap) | ⬜ | |
| G4 Submission | ⬜ | |


## M0 Foundation

| ID | Feature | Priority | Size | Team | Issue | Status |
|----|---------|----------|------|------|-------|--------|
| F-01 | Solution scaffold (.NET Clean Architecture + Vite React TS) | Must | S (0.5) | Dev | [#1](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/1) | ⬜ |
| F-02 | CI baseline (build, test, lint, coverage artifact) | Must | S (0.25) | DevOps | [#2](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/2) | ⬜ |
| F-03 | Local PostgreSQL via docker-compose + config/.env.example | Must | XS (0.25) | DevOps | [#3](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/3) | ⬜ |

## M1 Backend core

| ID | Feature | Priority | Size | Team | Issue | Status |
|----|---------|----------|------|------|-------|--------|
| F-10 | Data model, EF Core configuration, initial migration, seed | Must | M (0.5) | DBA | [#4](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/4) | ⬜ |
| F-11 | Mock JWT auth: token endpoint, demo users, auth middleware | Must | S (0.25) | Security | [#5](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/5) | ⬜ |
| F-12 | Room availability search | Must | S (0.25) | Dev | [#6](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/6) | ⬜ |
| F-13 | Create booking | Must | M (0.5) | Dev | [#7](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/7) | ⬜ |
| F-14 | Get and update booking | Must | S (0.25) | Dev | [#8](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/8) | ⬜ |
| F-15 | Cancel booking (soft delete) | Must | XS (0.1) | Dev | [#9](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/9) | ⬜ |
| F-16 | Guest booking history | Must | XS (0.15) | Dev | [#10](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/10) | ⬜ |
| F-17 | Validation & error handling (FluentValidation + ProblemDetails) | Must | S (0.25) | Dev | [#11](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/11) | ⬜ |
| F-18 | Audit logging (SaveChanges interceptor) | Must | S (0.25) | DBA | [#12](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/12) | ⬜ |

## M2 Frontend core

| ID | Feature | Priority | Size | Team | Issue | Status |
|----|---------|----------|------|------|-------|--------|
| F-20 | App shell: routing, layout, API client, demo login | Must | S (0.4) | Dev | [#13](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/13) | ⬜ |
| F-21 | `/search` page | Must | S (0.4) | Dev | [#14](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/14) | ⬜ |
| F-22 | `/booking/:id` view / edit / cancel | Must | S (0.4) | Dev | [#15](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/15) | ⬜ |
| F-23 | `/guest/:id` dashboard | Must | S (0.3) | Dev | [#16](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/16) | ⬜ |

## M3 Docs & submission

| ID | Feature | Priority | Size | Team | Issue | Status |
|----|---------|----------|------|------|-------|--------|
| F-30 | README with setup instructions | Must | XS (0.15) | Dev | [#17](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/17) | ⬜ |
| F-31 | OpenAPI / Swagger documentation | Must | XS (0.15) | Dev | [#18](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/18) | ⬜ |
| F-32 | Architecture overview, diagram, ADRs | Must | S (0.25) | Dev | [#19](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/19) | ⬜ |
| F-33 | Test coverage report | Must | XS (0.1) | Dev | [#20](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/20) | ⬜ |
| F-34 | Idempotent SQL migration scripts | Must | XS (0.05) | DBA | [#21](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/21) | ⬜ |

## M4 Platform & quality

| ID | Feature | Priority | Size | Team | Issue | Status |
|----|---------|----------|------|------|-------|--------|
| F-40 | Full-stack Docker containerisation | Should | S | DevOps | [#22](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/22) | ⬜ |
| F-41 | Health check endpoints (live / ready) | Should | XS | DevOps | [#23](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/23) | ⬜ |
| F-42 | Structured logging with correlation IDs | Should | S | DevOps | [#24](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/24) | ⬜ |
| F-43 | CI/CD: security scans, images to GHCR, release | Should | S | DevOps | [#25](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/25) | ⬜ |
| F-44 | API integration & E2E test suites | Should | M | Dev | [#26](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/26) | ⬜ |
| F-45 | Role-based access (Guest / Staff / Admin) | Should | S | Security | [#27](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/27) | ⬜ |
| F-46 | Rate limiting on availability search | Should | XS | Security | [#28](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/28) | ⬜ |

## M5 Distributed architecture

| ID | Feature | Priority | Size | Team | Issue | Status |
|----|---------|----------|------|------|-------|--------|
| F-50 | API Gateway (YARP) | Could | S | DevOps | [#29](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/29) | ⬜ |
| F-51 | Redis caching for availability | Could | S | Dev | [#30](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/30) | ⬜ |
| F-52 | Notification service via RabbitMQ + mock SMTP | Could | M | Dev | [#31](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/31) | ⬜ |
| F-53 | Pricing microservice (dynamic: occupancy / season) | Could | M | Dev | [#39](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/39) | ⬜ |
| F-54 | Event-sourced audit trail (event store) | Could | M | DBA | [#40](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/40) | ⬜ |
| F-55 | CQRS: separate read / write models | Could | M | Dev | [#41](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/41) | ⬜ |

## M6 Experience & compliance

| ID | Feature | Priority | Size | Team | Issue | Status |
|----|---------|----------|------|------|-------|--------|
| F-60 | English + Hebrew with RTL | Could | M | Product | [#32](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/32) | ⬜ |
| F-61 | Advanced search filters (room type, price range) | Could | S | Dev | [#33](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/33) | ⬜ |
| F-62 | GDPR data export & erasure | Could | S | Security | [#34](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/34) | ⬜ |
| F-63 | Load testing with documented results | Could | S | Dev | [#35](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/35) | ⬜ |
| F-64 | Monitoring: OpenTelemetry + dashboard | Could | S | DevOps | [#36](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/36) | ⬜ |
| F-65 | Demo video | Could | XS | Product | [#37](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/37) | ⬜ |
| F-66 | Real-time booking status updates (WebSocket / SignalR) | Could | S | Dev | [#42](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/42) | ⬜ |
| F-67 | PWA with offline capability | Could | M | Dev | [#43](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/43) | ⬜ |
| F-68 | Analytics dashboard (booking trends, occupancy) | Could | M | Dev | [#44](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/44) | ⬜ |

## M7 Guest & business extensions

| ID | Feature | Priority | Size | Team | Issue | Status |
|----|---------|----------|------|------|-------|--------|
| F-70 | Guest preferences (room, dietary) | Could | S | Dev | [#45](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/45) | ⬜ |
| F-71 | Loyalty program (points, tiers) | Could | M | Dev | [#46](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/46) | ⬜ |
| F-72 | Multi-property support | Could | L | DBA | [#47](https://github.com/anton-asnitsky/priority-hospitality-assessment/issues/47) | ⬜ |

## Change log

| Date | Change |
|------|--------|
| 2026-12-06 | Roadmap created by the product team; 37 issues across milestones M0-M6 |
| 2026-12-06 | Anton: all 25 bonuses in scope. Added F-53..F-55 (M5), F-66..F-68 (M6), new milestone M7 with F-70..F-72; 46 issues total |

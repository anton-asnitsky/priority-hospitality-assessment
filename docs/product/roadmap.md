# Roadmap

> **Owner:** `product-owner` with `dev-team-leader`, `devops-team-leader`
> **AI-DLC:** Inception 2.9 Delivery Planning - **Status:** Proposed (gate G2)
> **Live status:** [`ROADMAP.md`](../../ROADMAP.md) and GitHub
> [milestones](https://github.com/anton-asnitsky/priority-hospitality-assessment/milestones)

## Now / Next / Later
| Horizon | Milestones | Outcome |
|---------|-----------|---------|
| **Now** - mandatory | M0 Foundation -> M1 Backend core -> M2 Frontend core -> M3 Docs & submission | A complete, reviewable submission meeting every mandatory requirement |
| **Next** - should-have bonuses | M4 Platform & quality | DevOps, security and test evidence for the Team Leader profile |
| **Later** - could-have bonuses | M5 Distributed architecture, M6 Experience & compliance | Real microservices topology, localisation, compliance, performance |
| **Future (not this submission)** | Dynamic pricing, loyalty, multi-property, preferences, WebSockets, PWA, analytics, event sourcing, CQRS | Documented as evolution paths in the architecture doc |

## Timeline
```mermaid
gantt
  title Hotel booking platform - delivery plan (focused hours)
  dateFormat  HH:mm
  axisFormat  %H:%M
  section Mandatory
  M0 Foundation              :m0, 00:00, 60m
  M1 Backend core            :m1, after m0, 120m
  M2 Frontend core           :m2, after m1, 90m
  M3 Docs & submission       :m3, after m2, 30m
  section Bonuses
  M4 Platform & quality      :m4, after m3, 120m
  M5 Distributed architecture:m5, after m4, 120m
  M6 Experience & compliance :m6, after m5, 120m
```
Elapsed calendar time is set by Anton's availability; the plan is expressed in
focused hours so progress is measurable per milestone. Bonus milestones are
optional and each is independently shippable.

## Time management strategy
The brief leaves "Hour X" blanks for the candidate to plan; this is our plan.

| Hour | Phase | Work (issues) | Exit check |
|------|-------|---------------|------------|
| **Hour 1 - Foundation** | M0 | F-01 scaffold, F-03 PostgreSQL in compose, F-02 CI baseline; F-10 data model + first migration started | `dotnet build`, `npm run build`, CI green, DB up |
| **Hours 2-3 - Backend core** | M1 | F-10 finish, F-17 errors, F-11 auth, F-18 audit, F-12 availability, F-13 create (+ concurrency test), F-14/F-15/F-16 | All 6 endpoints pass integration tests in CI; Swagger lists them |
| **Hour 4 (+30 min) - Frontend core** | M2 | F-20 shell, F-21 search, F-22 booking, F-23 guest | 3 journeys work at 360 px; loading + validation everywhere |
| **Hour 5 - Polish & bonuses** | M3 (+M4 start) | F-30 README, F-31 OpenAPI export, F-32 architecture + diagram, F-33 coverage, F-34 SQL script; then F-40/F-41/F-42 | Clean-clone run verified; gate G4 |

## Milestones
| Milestone | Issues | Exit criteria (gate) |
|-----------|--------|----------------------|
| **M0 Foundation** | F-01, F-02, F-03 | Walking skeleton; CI required check on `main` |
| **M1 Backend core** | F-10 .. F-18 | R-01..R-14 met; integration tests green; DBA + Security sign-off |
| **M2 Frontend core** | F-20 .. F-23 | R-20..R-26 met; component tests green |
| **M3 Docs & submission** | F-30 .. F-34 | S-01..S-07 met; G4 submission review; retro written |
| **M4 Platform & quality** | F-40 .. F-46 | One-command `docker compose up`; scanners in CI; RBAC + rate-limit tests |
| **M5 Distributed architecture** | F-50 .. F-52 | Gateway is the single entry point; notification flow demoable via Mailpit |
| **M6 Experience & compliance** | F-60 .. F-65 | Hebrew RTL toggle; GDPR endpoints; k6 + monitoring results documented |

## Dependencies & critical path
F-01 -> F-03 -> F-10 -> F-12 -> F-13 -> F-14 -> F-22 -> F-30..F-34.
Frontend work (F-20) can start in parallel once F-01 lands, against MSW mocks
generated from the OpenAPI draft.

## Risks to the plan
| Risk | Trigger | Response |
|------|---------|----------|
| Backend overrun | M1 > 2.5 h | Defer F-16 paging and `status` filter; keep AC core |
| Testcontainers / Docker issues on Windows | CI or local failures | Run integration tests in CI (Linux) as source of truth |
| Bonus creep | Any M4+ work before M3 closes | Steward blocks; PO re-plans |

## How the roadmap is managed
- Each feature is a GitHub issue `[F-xx]` in its milestone, labelled by team,
  priority and AI-DLC phase. Issue = unit of work; PR closes it.
- `ROADMAP.md` is the human-readable dashboard, updated on every merge.
- Changes in scope go through the product team and are recorded under
  `## Decided` in `aidlc/spaces/default/memory/project.md`.
- After each milestone the steward writes a retro (`docs/aidlc/retros/`).

# Roadmap

> **Owner:** `product-owner` with `dev-team-leader`, `devops-team-leader`
> **AI-DLC:** Inception 2.9 Delivery Planning - **Status:** Approved at gate G2 by Anton on 2026-12-06
> **Live status:** [`ROADMAP.md`](../../ROADMAP.md) and GitHub
> [milestones](https://github.com/anton-asnitsky/priority-hospitality-assessment/milestones)

## Now / Next / Later
| Horizon | Milestones | Outcome |
|---------|-----------|---------|
| **Now** - mandatory | M0 Foundation -> M1 Backend core -> M2 Frontend core -> M3 Docs & submission | A complete, reviewable submission meeting every mandatory requirement |
| **Next** - should-have bonuses | M4 Platform & quality | DevOps, security and test evidence for the Team Leader profile |
| **Later** - could-have bonuses | M5 Distributed architecture, M6 Experience & compliance (starting with F-47 local Kubernetes), M7 Guest & business extensions | Full microservices topology (gateway, pricing, notification, event sourcing, CQRS), a second deployment option (local Kubernetes with Terragrunt/OpenTofu), localisation, real-time, PWA, analytics, compliance, performance, preferences, loyalty, multi-property |

**Scope decision (2026-12-06, Anton):** all 25 bonuses in the brief are in the product scope. Order is mandatory first, then M4 -> M5 -> M6 -> M7.
**G2 (2026-12-06, Anton):** features plan, roadmap and architecture approved; F-47
(deployment option B, local Kubernetes) added and scheduled **after M5** as the first
item of M6 (D-24); M5 and F-64 re-estimated (see below).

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
  M5 Distributed architecture:m5, after m4, 330m
  F-47 Local Kubernetes (M6) :f47, after m5, 210m
  M6 Experience & compliance :m6, after f47, 240m
  M7 Guest & business ext.   :m7, after m6, 210m
```
Elapsed calendar time is set by Anton's availability; the plan is expressed in
focused hours so progress is measurable per milestone. Bonus milestones are
optional and each is independently shippable.

M5 is shown at its G2 re-estimate (240 -> ~300-330 min: +1-1.5 h on F-52 for the
in-house outbox/inbox, D-01); M6 includes F-64's +0.5 h viewer profile (D-19) and
is drawn as F-47 (210 min) followed by the rest of M6. F-65 (demo video, 30 min)
moved from M6 to the end of M7 (Anton, 2026-12-08). Original Estimates on the
issues are unchanged; see "Re-estimates after G2" in the
[features plan](features-plan.md).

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
| **M5 Distributed architecture** | F-50 .. F-55 | Gateway is the single entry point; notification flow demoable via Mailpit; pricing service quoted; event store replays a booking; read/write models separated |
| **M6 Experience & compliance** | F-47 (first, after M5 per D-24), F-60 .. F-64, F-66 .. F-68 | `pwsh scripts/k8s.ps1 up` runs core and full stacks on kind with NetworkPolicies enforced (option B, Compose stays default); Hebrew RTL toggle; GDPR endpoints; k6 + monitoring results; live status updates; installable PWA; analytics dashboard |
| **M7 Guest & business extensions** | F-70 .. F-72, then F-65 (last task) | Preferences saved and used; loyalty points and tiers; second hotel bookable with Hotel 1 unchanged; 3-5 minute demo video of the finished product linked from README |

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
| M5 overrun from in-house messaging (D-01) | F-52 > 3.5 h | Wolverine (MIT) as documented fallback; keep outbox minimal (publish + inbox dedupe) |
| Option B (F-47) tooling on Windows | kind `extraMounts` / CRLF issues in the spike | Spike first; option B is a Could and never blocks Compose or mandatory scope; defer to after M7 if > 3.5 h |
| Second deployment path drifts | Later services ship without chart values | F-64, F-68, F-71 DoD includes chart values + NetworkPolicy rules; `k8s-smoke` nightly (D-23) |
| Full bonus scope vs. deadline | Submission date approaches with M5-M7 open | Each milestone is releasable on its own; submit at the last green milestone and list the remaining items as roadmap in README |

## How the roadmap is managed
- Each feature is a GitHub issue `[F-xx]` in its milestone, labelled by team,
  priority and AI-DLC phase. Issue = unit of work; PR closes it.
- A [**GitHub Project**](https://github.com/users/anton-asnitsky/projects/3) ("Priority Hospitality - Hotel Booking Platform") is the
  task board: every issue and PR is an item with Status, Team, Priority, Phase,
  Feature ID and Milestone fields; views Board (by Status), Roadmap (by
  Milestone) and Table (by Team). Created by `scripts/setup-github-project.ps1`;
  new issues/PRs are added automatically by `.github/workflows/project-sync.yml`.
- **Planned vs actual.** Each item carries *Original Estimate (h)* (from the
  features plan, set once and never edited), *Started At*, *Ended At* and
  *Actual (h)*. `.github/workflows/project-time-tracking.yml` sets *Started At*
  when an issue is first assigned (= work starts) and *Ended At* + *Actual (h)*
  when it is closed; reopening clears them. Variance per milestone is reviewed
  in each retro (`docs/aidlc/retros/`) and feeds the next estimates.
- `ROADMAP.md` is the human-readable dashboard, updated on every merge.
- Changes in scope go through the product team and are recorded under
  `## Decided` in `aidlc/spaces/default/memory/project.md`.
- After each milestone the steward writes a retro (`docs/aidlc/retros/`).

# Business intent & product vision

> **Owner:** `product-leader` - **Contributors:** `product-owner`, `product-ux-specialist`
> **AI-DLC:** Ideation 1.1 Intent Capture, 1.3 Feasibility, 1.4 Scope Definition
> **Status:** Proposed - awaiting human approval at gate **G1** (Ideation -> Inception)
> **Date:** 2026-12-06

## 1. Intent (one sentence)
Give guests of the Grand Hotel a fast, trustworthy way to find a free room,
book it, and manage their stay online - built as a clean, observable,
secure Booking microservice that a team can extend to more services and hotels.

## 2. Two layers of "customer"
| Layer | Who | What success means to them |
|-------|-----|----------------------------|
| **Product** | Hotel guests, front-desk staff, hotel admin | Book in under a minute, never double-booked, clear errors, works on a phone |
| **Assessment** | Priority Hospitality reviewers | Evidence of senior engineering + team leadership: architecture, clean code, SDLC discipline, planning, task management, DevOps, security, documentation |

The brief says it plainly: **code quality and architectural decisions over
feature completeness.** Every scope decision below optimises for that.

## 3. Problem statement
Independent hotels lose direct bookings to clumsy flows (no real-time
availability, unclear errors, desktop-only forms) and lose trust to operational
failures (double bookings, no audit trail of who changed what). They need a
booking core that is correct under concurrency, auditable, and easy to evolve
into pricing, notifications and multi-property without a rewrite.

## 4. Personas
| Persona | Need | Primary journeys |
|---------|------|------------------|
| **Guest** (demo users) | Find an available room for my dates, book, change or cancel, see my history | Search -> Book; View/Edit booking; My bookings |
| **Front-desk staff** (bonus RBAC) | See and fix any booking on behalf of a guest | View/Edit any booking |
| **Hotel admin** (bonus RBAC) | Oversight, audit trail, (later) analytics | Audit log, reports |
| **Reviewer / assessor** | Clone, run, understand and judge quickly | `docker compose up`, README, Swagger, diagrams, tests, PR history |

## 5. Value proposition & product principles
1. **Correct first** - a room can never be booked twice for overlapping nights
   (enforced in the domain *and* the database).
2. **Honest API** - REST semantics, precise status codes, RFC 7807 errors,
   OpenAPI as the contract.
3. **Mobile-first, accessible UX** with explicit loading / empty / error states.
4. **Auditable** - every create/update/cancel writes an AuditLog entry with the
   acting user and correlation id.
5. **Evolvable** - Clean Architecture service boundaries so Pricing,
   Notification and Multi-property are additions, not rewrites.
6. **Runs anywhere in one command** - `docker compose up` from a clean clone.

## 6. Business rules (from the brief's fixed assumptions)
- Single hotel: Hotel ID 1, "Grand Hotel". Room types Standard / Deluxe / Suite.
- Static price $100/night: `TotalAmount = nights x 100`.
- Available = no non-cancelled booking overlapping `[checkIn, checkOut)`
  (checkout day is free for the next guest).
- Dates: `checkIn >= today`, `checkOut > checkIn`, max stay 30 nights (product
  guardrail - adjustable).
- Booking statuses: `Confirmed` -> `Cancelled` (bonus: `CheckedIn`,
  `CheckedOut` for staff). Past or cancelled bookings are read-only.
- `DELETE /api/bookings/{id}` = **soft cancel** (status `Cancelled`, audit
  entry), preserving history and financial records.
- Auth: mock JWT with hard-coded demo users; a guest only sees their own bookings.

## 7. Scope
### In scope - mandatory (must ship)
Booking service with the 6 endpoints, EF Core + PostgreSQL with migrations,
validation & error handling, JWT auth middleware, audit log; React app with
`/search`, `/booking/:id`, `/guest/:id`, responsive, validated forms, loading
states; README, Swagger, architecture explanation + diagram, test coverage report,
migration scripts.

### Recommended bonus selection (product team proposal)
Chosen to evidence the **Team Leader** criteria (SDLC, DevOps, security,
quality) and the brief's "microservices architecture" theme, ranked by
value / effort:

| Priority | Bonus | Why |
|----------|-------|-----|
| Should | Docker + compose (B-01), Health checks (B-04), Structured logging + correlation IDs (B-05), CI/CD GitHub Actions (B-24) | Core DevOps evidence; cheap with a good skeleton |
| Should | Integration tests (B-19), RBAC (B-16), Rate limiting (B-18) | Quality + security evidence, protects the main endpoint |
| Could | API Gateway with YARP (B-02), Redis cache for availability (B-03), Notification service over RabbitMQ + mock SMTP (B-07, B-23) | Shows real *microservices*: gateway, async messaging, a second service |
| Could | Hebrew + RTL (B-11), Advanced search filters (B-12), GDPR export/erase (B-17), Load testing (B-20), Monitoring with OpenTelemetry (B-25) | Local market fit (Israel), compliance, performance evidence |
| Won't (this submission) | Dynamic pricing (B-06), Preferences (B-08), Loyalty (B-09), Multi-property (B-10, *design-ready only*), WebSockets (B-13), PWA (B-14), Analytics (B-15), Event sourcing (B-21), CQRS (B-22) | Low assessment signal per hour or high risk to core quality; documented as future roadmap |

### Out of scope
Payments, real email delivery, real identity provider, cloud hosting costs,
channel managers / OTAs, housekeeping.

## 8. Success metrics
| Metric | Target |
|--------|--------|
| Mandatory requirements `R-01..R-32` and checklist `S-01..S-07` | 100 % met, each traced to a test or doc |
| Double-booking under concurrent requests | 0 (proved by an integration test) |
| Backend domain + application coverage | >= 80 % lines; report published by CI |
| Clean clone to running stack | 1 command (`docker compose up`), < 5 min |
| Availability search p95 (local, k6, 50 VUs) | < 200 ms (bonus B-20) |
| Lighthouse mobile accessibility on the 3 pages | >= 90 |
| Every merged PR linked to an `[F-xx]` issue | 100 % |

## 9. Assumptions & risks
| # | Risk / assumption | Mitigation |
|---|-------------------|------------|
| 1 | Time budget (~5 h of mandatory-equivalent work) vs. bonus appetite | Strict milestone order M0-M3 before bonuses; steward guards the timebox |
| 2 | Double-booking race conditions | DB exclusion constraint + transaction + integration test with parallel requests |
| 3 | Mock auth looks "insecure" to reviewers | Documented as a fixed assumption; real JWT validation, policies, IDOR tests |
| 4 | Microservices overhead hurts clarity | One well-built service first; gateway / notification only after M3 |
| 5 | Public repository | No secrets; brief paraphrased, not copied |
| 6 | Stack choice (PostgreSQL vs SQL Server) | PostgreSQL chosen (range/exclusion constraints, free container); EF Core keeps the switch cheap |

## 10. Decision requested at G1
Approve this vision, the business rules in section 6 and the **bonus selection**
in section 7 (or adjust it). On approval the Product Owner's features plan and
roadmap become the Inception baseline.

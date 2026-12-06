# ADR 0009 - Frontend architecture

- **Status:** Proposed (awaiting gate G2)
- **Date:** 2026-12-06
- **Deciders:** `arch-architecture-lead` (approver), `arch-software-architect` (author), `dev-tech-leader`, `product-ux-specialist`, `arch-security-architect` (token storage, offline data)
- **Traces:** R-20..R-26, R-31, B-11, B-13, B-14, B-15; F-20..F-23, F-60, F-66, F-67, F-68

## Context and problem statement

M2 must deliver three pages (`/search`, `/booking/:id`, `/guest/:id`) in about
1.5 hours with routing, validation with visible errors, loading states and a
mobile-first layout. M6 adds Hebrew/RTL, real-time updates, offline PWA and an
analytics dashboard. The roadmap wants frontend work to start before the API
exists (against mocks from the OpenAPI draft). How do we structure the SPA so
M2 is fast and M6 is additive?

## Decision drivers

- Type safety end to end; no hand-maintained DTOs drifting from the API
- Explicit loading / empty / error states with little code (R-25, UX state matrix)
- Client validation identical to server validation (R-24)
- Security: JWT never in `localStorage` (prohibited)
- M6 features (RTL, SignalR, PWA) pluggable without restructuring
- Small bundle, fast on mobile; testable with MSW

## Considered options

**API client**

| Option | Pros | Cons |
|--------|------|------|
| **Orval from `openapi.yaml`** (fetch client + TanStack Query hooks + Zod + MSW handlers) | One generator covers types, hooks, runtime validation and mocks; matches "MSW mocks generated from the OpenAPI draft" | Generated volume; needs a custom fetch mutator for auth/errors |
| `openapi-typescript` + `openapi-fetch` | Tiny, types only | Hooks and mocks hand-written |
| Hand-written client | No tooling | Drift from the contract; most code to review |

**Server state**

| Option | Pros | Cons |
|--------|------|------|
| **TanStack Query** | Cache, dedupe, retries, invalidation, persistence for offline, devtools | Another library to learn (team knows it) |
| React Router loaders/actions only | Fewer libraries | Weaker caching/invalidation; no offline persistence; real-time invalidation awkward |
| Redux Toolkit + RTK Query | Mature | Heavier; global store unnecessary |

**Token storage**

| Option | Pros | Cons |
|--------|------|------|
| **In memory** | Not readable by persisted-storage XSS; meets prohibition | Lost on reload (acceptable for mock auth) |
| `localStorage` / `sessionStorage` | Survives reload | **Prohibited** - XSS token theft |
| `HttpOnly` cookie set by the API | Best XSS posture | CSRF handling and a BFF; out of A-05 scope - rejected for now by the security architect ([ADR 0014](0014-identity-and-access.md), RR-05) |

## Decision outcome

**Chosen:** React Router data router with lazy routes; **Orval-generated**
typed client, TanStack Query hooks, Zod schemas and MSW handlers from
`docs/api/openapi.yaml`; **TanStack Query** for all server state; React Hook
Form + Zod (schemas mirror API rules, errors mapped from `ValidationProblemDetails.errorCodes`);
token **in memory**; feature-folder structure; CSS Modules with **logical
properties from day one**; and for M6: SignalR as an *invalidation signal*,
PWA via `vite-plugin-pwa` with **no service-worker caching of API responses**
(offline data only from the user-scoped, logout-wiped TanStack persister),
i18next with `<html dir>` switching.

Full design: [`../frontend.md`](../frontend.md).

Key rules:
1. Generated code is never edited; CI regenerates and fails on diff.
2. Only `src/api/http.ts` talks to the network (auth header, correlation id,
   timeout, ProblemDetails -> `ApiProblem`).
3. Server push never writes data into the cache; it invalidates queries.
4. Mutations are disabled offline; bookings must hit the live constraint (ADR 0005).
5. Every string goes through `t()` from M2; RTL in M6 is configuration.
6. Features do not import each other; shared code lives in `shared/`.

### Consequences

- Good: contract drift becomes a CI failure; frontend can run fully on MSW
  before the API exists and in component tests.
- Good: loading, error, retry and refresh behaviour is uniform across pages.
- Good: M6 adds providers (`RealtimeProvider`, `I18nProvider`, PWA plugin) and
  feature folders; no page rewrite.
- Bad: page reload signs the user out (in-memory token) - documented and accepted
  as RR-05 in [ADR 0014](0014-identity-and-access.md); a BFF with an `HttpOnly`
  cookie is the upgrade path with a real IdP.
- Neutral: the SPA always calls a relative `/api` base URL (same origin through
  nginx or the gateway), so no CORS is needed outside the Vite dev server
  ([ADR 0016](0016-edge-protection-rate-limiting-and-headers.md)).
- Bad: offline mode shows only bookings the user already opened; search is
  unavailable offline (by design - availability must be live).
- Neutral: Orval could be replaced by `openapi-typescript` without touching
  feature code, because features consume wrapped hooks.

## Links

- [`../frontend.md`](../frontend.md), [`../../api/openapi.yaml`](../../api/openapi.yaml), [`../../product/ux/README.md`](../../product/ux/README.md)
- [ADR 0005](0005-double-booking-prevention.md) (409 handling), [ADR 0006](0006-async-messaging-with-outbox.md) (realtime fan-out), [ADR 0014](0014-identity-and-access.md) (token, hub groups), [ADR 0016](0016-edge-protection-rate-limiting-and-headers.md) (CSP)

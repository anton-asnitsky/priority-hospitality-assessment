# Frontend architecture (React SPA)

> **Owner:** `arch-software-architect` - **Reviewers:** `dev-tech-leader`,
> `product-ux-specialist`, `arch-security-architect`
> **AI-DLC:** Inception 2.6 Domain Design / Construction 3.1 Functional Design (FE)
> **Issue:** F-32 - **Status:** Proposed - awaiting gate **G2** - **Date:** 2026-12-06
> **Decision record:** [ADR 0009](adr/0009-frontend-architecture.md)

React 19 + TypeScript (strict) + Vite single-page app. M2 delivers the three
mandatory pages (R-20..R-26); M6 adds real-time, PWA, i18n/RTL and analytics
**without restructuring** - each is a provider or a feature folder plugged into
the same shell.

## 1. Building blocks

| Concern | Choice | Milestone | Why |
|---------|--------|-----------|-----|
| Routing | React Router (data router, `createBrowserRouter`), lazy route modules | M2 | R-26; code-splitting per page |
| API client | **Generated from `docs/api/openapi.yaml`** with Orval: typed fetch functions, TanStack Query hooks, Zod response schemas and MSW mock handlers | M2 | One source of truth; frontend can start against mocks before the API exists |
| Server state | **TanStack Query** | M2 | Caching, retries, loading/error states, invalidation, offline persistence later |
| Client state | React state + context only (auth session, UI language) | M2 | No global store needed |
| Forms | React Hook Form + **Zod** schemas mirroring API validation | M2 | R-24; same rules and copy as the API |
| Auth token | **In memory only** (never `localStorage` - prohibited) | M2 | XSS token theft |
| Styling | CSS Modules + design tokens (CSS custom properties), **logical properties only** | M2 | Mobile-first (R-23); RTL is configuration, not a rewrite |
| Real-time | `@microsoft/signalr` client, invalidates queries | M6 (F-66) | B-13 |
| Offline / PWA | `vite-plugin-pwa` (Workbox) + TanStack Query persister (IndexedDB) | M6 (F-67) | B-14 |
| i18n / RTL | i18next + react-i18next, `Intl` formatting, `dir` on `<html>` | M6 (F-60) | B-11 |
| Tests | Vitest + React Testing Library + MSW; Playwright E2E | M2 / M4 | Testing posture |

## 2. Routing

| Route | Page | Access | Data (query keys) | Milestone |
|-------|------|--------|-------------------|-----------|
| `/` | redirect to `/search` | public | - | M2 |
| `/login` | Demo login, `?returnTo=` | public | - | M2 |
| `/search` | Availability search + Book (R-20) | public; **Book** requires login | `['availability', checkIn, checkOut]` | M2 |
| `/booking/:id` | View / edit / cancel (R-21) | owner, staff | `['booking', id]` | M2 |
| `/guest/:id` | Guest dashboard (R-22) | owner, staff | `['guest', id, 'bookings', filters]` | M2 |
| `/me` | redirect to `/guest/{guestId}` (the `guest_id` claim, a UUIDv7) | Guest | - | M2 |
| `/guest/:id/preferences` | Preferences (F-70) | owner, staff | `['guest', id, 'preferences']` | M7 |
| `/guest/:id/loyalty` | Points and tier (F-71) | owner, staff | `['loyalty', guestId]` | M7 |
| `/staff/analytics` | Analytics dashboard (F-68) | Staff, Admin | `['analytics', kind, range]` | M6 |
| `*` | Not found | public | - | M2 |

- Search state lives **in the URL** (`/search?checkin=...&checkout=...`), so
  results are shareable, survive refresh and back/forward works.
- `RequireAuth` route wrapper redirects to `/login?returnTo=<path>`; role-gated
  routes use `RequireRole`. The API remains the real authority (403 is handled).
- Each page has a route-level error boundary: `404` -> "Booking not found",
  `403` -> "Not your booking", other errors -> banner with Retry (UX state matrix).

## 3. API layer

```mermaid
flowchart LR
  OA["docs/api/openapi.yaml"] -->|orval codegen in CI| GEN["src/api/generated<br/>types, fetchers, query hooks,<br/>zod schemas, msw handlers"]
  GEN --> MUT["src/api/http.ts<br/>custom fetch mutator"]
  MUT -->|Bearer token from memory<br/>X-Correlation-ID<br/>ProblemDetails parsing| API["Gateway or Booking API"]
  GEN --> FEAT["features/* hooks"]
  GEN -.->|dev and tests| MSW["MSW mock server"]
```

- **Generated code is never edited**; a CI step regenerates and fails on diff,
  so the client cannot drift from the contract.
- The custom fetch mutator (`http.ts`) is the only place that knows about the
  network: base URL (relative `/api` by default - same origin through nginx or the gateway, so no CORS; `VITE_API_BASE_URL` only overrides it for special dev setups), `Authorization`, a per-request
  `X-Correlation-ID` (shown in error banners for support), timeouts via
  `AbortSignal.timeout`, and conversion of `application/problem+json` into a
  typed `ApiProblem` (`status`, `code`, `errors`, `errorCodes`, `traceId`).
- `401` from any call clears the session and redirects to `/login?returnTo=`.
- Feature hooks wrap generated hooks to add query keys and invalidation, e.g.
  `useCreateBooking` invalidates `['availability']` and `['guest', id, 'bookings']`
  and primes `['booking', newId]` from the 201 body.

**TanStack Query defaults:** `staleTime` 30 s for bookings and history, 15 s for
availability; `retry` 2 for network/5xx only (never for 4xx); mutations never
retried automatically (create is not idempotent before M5's `Idempotency-Key`);
`refetchOnWindowFocus` on. Loading states come from `isPending` (skeletons) and
`isFetching` (subtle refresh indicator) - R-25.

## 4. Forms and validation (R-24)

- One Zod schema per form in `features/<x>/schemas.ts`, mirroring the API rules
  (check-in >= today, check-out > check-in, <= 30 nights) and using i18n keys for
  messages (copy from the UX validation table).
- React Hook Form with `zodResolver`, `mode: 'onTouched'`; submit disabled while
  invalid or pending; errors linked via `aria-describedby`.
- **Server errors are merged into the form:** `ValidationProblemDetails.errorCodes`
  -> `setError(field, { message: t('errors.' + code) })`; `409 room_unavailable`
  -> inline message on the form + refresh availability; `409 concurrency_conflict`
  -> "Booking changed elsewhere - reloaded" and refetch.
- Contract drift guard: a unit test feeds the boundary cases through both the
  Zod schema and the generated request schema.

## 5. Authentication in the browser

- `POST /api/auth/token` -> token kept in an `AuthSession` context backed by a
  module-scoped variable (readable by the fetch mutator and SignalR factory).
- Page reload = signed out (acceptable for the mock-auth demo, A-05). Decided in
  [ADR 0014](adr/0014-identity-and-access.md): in-memory token, no refresh token
  (residual risk RR-05); a BFF with an `HttpOnly` cookie is the upgrade path with a real IdP.
- Logout clears the token, the TanStack Query cache **and** the persisted
  offline cache, then disconnects SignalR.
- Role and guest id are read from the token response for UI decisions only.

## 6. Real-time updates (F-66, M6)

```mermaid
sequenceDiagram
  participant UI as SPA page
  participant RT as RealtimeProvider
  participant HUB as Booking hub /hubs/bookings
  participant QC as QueryClient

  UI->>RT: mount with session
  RT->>HUB: connect - accessTokenFactory returns in-memory token
  HUB-->>RT: server-assigned group guest-guestId or staff-hotelId
  HUB-->>RT: BookingStatusChanged bookingId status version
  RT->>QC: invalidate booking id and guest bookings
  QC->>UI: refetch and re-render
  Note over RT,HUB: automatic reconnect 0, 2, 10, 30 s then on reconnect invalidate all booking queries
```

- **Push is a signal, not data:** messages carry ids and status only; the client
  invalidates queries and refetches through the normal authorised API. No
  second data path, no cache-patching bugs, missed messages self-heal on reconnect.
- One connection per session (`RealtimeProvider` in the app shell), created only
  when signed in, stopped on logout. A small connection-state indicator is shown.
- The server assigns group membership from the JWT on connect (guest joins only
  `guest:{guest_id}`; Staff join `staff:{hotelId}` for their `hotel_ids`, Admin
  all hotels) - [ADR 0014](adr/0014-identity-and-access.md) section 5, threat T-23.

## 7. PWA and offline (F-67, M6)

| Layer | Strategy |
|-------|----------|
| App shell (HTML, JS, CSS, fonts, icons, translations) | Precached by the service worker (Workbox `generateSW`); update prompt "New version available - reload" |
| API responses | **Not cached by the service worker** (responses are per user and carry `Authorization`). Data offline = TanStack Query cache persisted to IndexedDB |
| Persisted queries | Only `['booking', id]` and `['guest', id, 'bookings']`, `maxAge` 7 days, keyed by user, **wiped on logout** |
| Mutations offline | Disabled (TanStack `onlineManager`); buttons show "Unavailable offline"; no background sync - a booking must hit the database constraint live |
| Offline UX | Global banner "You are offline - showing data from <time>"; search page shows a cached-results notice or an empty state |

Privacy note for the security architect: persisted booking data on a shared
device is mitigated by user-keyed storage, wipe on logout and a 7-day max age.

## 8. Internationalisation and RTL (F-60, M6)

- i18next with namespaces per feature (`search`, `booking`, `guest`, `common`,
  `errors`), JSON resources `src/i18n/locales/{en,he}/*.json`, lazy-loaded.
- Language switch sets `<html lang dir>` (`he` -> `rtl`); choice persisted in
  `localStorage` (not sensitive).
- **Logical CSS only** from M2 (`margin-inline-start`, `inset-inline-end`,
  `text-align: start`); a lint rule (stylelint) rejects physical properties, so
  RTL needs no CSS rework later. Direction-sensitive icons are mirrored via a
  `[dir='rtl']` utility.
- Dates, numbers and currency through `Intl.DateTimeFormat` / `Intl.NumberFormat`
  with the active locale; stay dates stay as calendar dates (no time-zone shift).
- **Server messages are never shown raw:** the SPA maps ProblemDetails `code` and
  `errorCodes` to i18n keys, falling back to a generic localised message.
- From M2 every string goes through `t()` (English only) so M6 only adds `he`.

## 9. Folder structure

```text
frontend/
  src/
    app/                 # bootstrap: providers, router, QueryClient, error boundaries, layout
      providers/         # AuthProvider, QueryProvider, I18nProvider (M6), RealtimeProvider (M6)
      router.tsx
    api/
      generated/         # Orval output - do not edit (types, fetchers, hooks, zod, msw)
      http.ts            # fetch mutator: auth, correlation id, ProblemDetails -> ApiProblem
      problem.ts         # ApiProblem type + helpers (isConflict, fieldErrors)
    features/
      auth/              # LoginPage, useLogin, RequireAuth, RequireRole
      search/            # SearchPage, SearchForm, RoomCard, schemas.ts, hooks.ts
      booking/           # BookingPage, EditDatesForm, CancelDialog, schemas.ts, hooks.ts
      guest/             # GuestDashboardPage, BookingList, hooks.ts
      preferences/       # M7
      loyalty/           # M7
      analytics/         # M6 - staff dashboard (charts lazy-loaded)
    realtime/            # M6 - SignalR connection + query invalidation
    pwa/                 # M6 - SW registration, offline banner, persister config
    i18n/                # i18next setup, locales/en, locales/he (M6)
    shared/
      ui/                # Button, Field, DateRangeInput, Skeleton, Banner, Toast, EmptyState
      lib/               # dates (StayPeriod helpers), money, format
      styles/            # tokens.css, global.css (logical properties)
    test/                # MSW server setup, render helpers, fixtures
  e2e/                   # Playwright journeys (search-book, edit-cancel, history)
  orval.config.ts
  vite.config.ts
```

Rules: features import from `shared` and `api`, never from each other (shared
pieces move down to `shared`); pages are thin and compose feature components;
only `api/http.ts` talks to the network.

## 10. Quality budgets

| Budget | Target |
|--------|--------|
| Initial JS (gzip) for `/search` | <= 150 kB; charts and SignalR lazy-loaded |
| Lighthouse mobile accessibility | >= 90 on the three pages |
| Usable at | 360 px width, keyboard only |
| Component test coverage | features/* and api/http.ts covered with MSW-backed tests |

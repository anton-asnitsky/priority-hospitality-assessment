# Frontend architecture (React SPA)

> **Owner:** `arch-software-architect` - **Reviewers:** `dev-tech-leader`,
> `product-ux-specialist`, `arch-security-architect`
> **AI-DLC:** Inception 2.6 Domain Design / Construction 3.1 Functional Design (FE)
> **Issue:** F-32 - **Status:** Approved at gate **G2** by Anton, 2026-12-06 - **Date:** 2026-12-06
> **Decision record:** [ADR 0009](adr/0009-frontend-architecture.md)

React 19 + TypeScript (strict) + Vite single-page app with **Ant Design 6** as
the component library (Anton's decision, 2026-12-06). M2 delivers the three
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
| UI components | **Ant Design 6** (`antd`, React 19 native) + `@ant-design/icons` - **human decision 2026-12-06** | M2 | Complete, accessible-by-default widget set incl. date range picking; built-in RTL and `he_IL` locale |
| Theming | AntD **design tokens** in `src/app/theme.ts` via one `ConfigProvider` (`cssVar` on, **`zeroRuntime`**, wave disabled); CSS extracted at build time with `@ant-design/static-style-extract` | M2 | Brand and contrast by tokens; no runtime `<style>` injection, so the strict CSP of ADR 0016 is unchanged |
| Forms | React Hook Form + **Zod** schemas mirroring API validation; AntD inputs via `Controller`, AntD `Form.Item` for label/help/status only (no AntD `rules`) | M2 | R-24; one rule set, same rules and copy as the API |
| Dates | Native `<input type="date">` (`shared/ui/DateField`; the AntD picker costs 71 kB gzip, ADR 0009 rule 5); stay dates as `YYYY-MM-DD` calendar dates; validated in the **hotel's** time zone (D-09) with `Intl` (`shared/lib/hotelTime.ts`), no dayjs time-zone plugins | M2 | Check-in/out ranges; no time-zone shift; UI and API share the hotel-zone "today" |
| Auth token | **In memory only** (never `localStorage` - prohibited) | M2 | XSS token theft |
| Layout styling | AntD `Grid` / `Flex` / `Space` + CSS Modules for page layout using `var(--ant-*)` tokens, **logical properties only** | M2 | Mobile-first (R-23); RTL is configuration, not a rewrite |
| Real-time | `@microsoft/signalr` client, invalidates queries | M6 (F-66) | B-13 |
| Offline / PWA | `vite-plugin-pwa` (Workbox, `injectManifest`) + own IndexedDB snapshot of a guest's bookings (section 7) | M6 (F-67) | B-14 |
| i18n / RTL | i18next + react-i18next, `Intl` formatting, `dir` on `<html>`, AntD `ConfigProvider` `direction` + `locale` (`en_US` / `he_IL`), dayjs locale | M6 (F-60) | B-11 |
| Tests | Vitest + React Testing Library + MSW; Playwright E2E | M2 / M4 | Testing posture |
| Telemetry | Baseline: no browser SDK - `X-Correlation-ID` per request, shown in error banners. Optional, off by default: `@opentelemetry/browser-instrumentation` (experimental) web vitals + errors as OTLP logs, lazy-loaded after `load`, posted to same-origin `/otlp/v1/logs`, enabled by the frontend container's `BROWSER_TELEMETRY=on` | M2 / M6 stretch | B-25; CSP `connect-src 'self'` unchanged; outside the `/search` JS budget ([ADR 0012](adr/0012-observability-opentelemetry.md) section 7) |

## 2. Routing

| Route | Page | Access | Data (query keys) | Milestone |
|-------|------|--------|-------------------|-----------|
| `/` | redirect to `/search` | public | - | M2 |
| `/login` | Demo login, `?returnTo=` | public | - | M2 |
| `/search` | Availability search + Book (R-20) | public; **Book** requires login | `['availability', checkIn, checkOut]` | M2 |
| `/booking/:id` | View / edit / cancel (R-21) | owner, staff | `['booking', id]` | M2 |
| `/guest/:id` | Guest dashboard (R-22) | owner, staff | `['guest', id, 'bookings', filters]` | M2 |
| `/me` | redirect to `/guest/{guestId}` (the `guest_id` claim, a UUIDv7) | Guest | - | M2 |
| `/guest/:id/preferences` | Preferences (F-70): owner edits (radio groups, dietary checkboxes with a consent box), Staff/Admin read-only; also a Staff/Admin card on `/booking/:id` and the `/search` room-filter pre-fill; online only, never in the offline snapshot | owner, staff | `['guest', id, 'preferences']` | M7 |
| `/guest/:id/loyalty` | Points and tier (F-71): tier, posted and pending points, progress to the next tier, benefits, tiers, paged ledger; linked from `/guest/:id`; says the service is unavailable in core mode | owner, staff | `['loyalty', 'member', guestId]`, `['loyalty', 'ledger', guestId, page]`, `['loyalty', 'tiers']` | M7 |
| `/analytics` | Analytics dashboard (F-68): occupancy, bookings and cancellations, revenue; range in the URL (`?from&to`) | Staff, Admin | `['analytics', kind, range]` | M6 |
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

- One Zod schema per form (`zod/mini`), mirroring the API rules; rules shared by several forms live in
  `shared/forms/` (stay dates: `shared/forms/stayDates.ts`, used by `/search` and, from F-22, edit dates)
  (check-in >= today in the hotel's time zone, check-out > check-in, <= 30 nights) and using i18n keys for
  messages (copy from the UX validation table).
- React Hook Form with `zodResolver`, `mode: 'onTouched'`; submit disabled while
  invalid or pending; errors linked via `aria-describedby`.
- **AntD is the presentation layer only** ([ADR 0009](adr/0009-frontend-architecture.md)):
  `shared/ui/FormField` renders AntD `Form.Item` (label, `validateStatus`,
  `help`) around an RHF `Controller` and sets `id`, `aria-invalid` and
  `aria-describedby` explicitly. AntD `Form` `rules`/`name` binding is not used,
  so there is one validation rule set (Zod).
- **Stay dates:** `shared/ui/DateField` is a native `<input type="date">` with
  label, hint and error wired like `FormField` (amended at F-21: the AntD picker
  would add 71 kB gzip to `/search`); values are `YYYY-MM-DD` strings in the form,
  the Zod output and the API request; `min` / `max` grey out impossible days. **Time rule (D-09, decided by Anton at G2 2026-12-06 - "UTC in DB,
  Hotels timezone in UI"):** "today" is the current date in the **hotel's** time
  zone (IANA id from `HOTEL_TIME_ZONE`, rendered by the frontend nginx into a
  `<meta>` flag from the same compose value as booking-api's `Hotel__TimeZone`;
  from M7 `Hotels.TimeZone` via `GET /api/hotels`), never the browser's zone, so
  the SPA and the API (`checkin_in_past`) agree. `min` / `max` block days before
  that "today" and dates beyond 18 months; the 30-night rule is enforced by Zod and shown as a hint.
  Typed input is allowed (keyboard and screen readers). Until the frontend container renders the
  `<meta name="hotel-time-zone">` flag (F-40), `VITE_HOTEL_TIME_ZONE` or the default `Asia/Jerusalem` applies.
- **Hotels (F-72 part 3):** `GET /api/hotels` (`features/hotels/useHotels`, 5-minute `staleTime`, silent on error)
  feeds a native `<select>` on `/search` that is a lazy chunk (`HotelSelect`) behind a same-size placeholder, so the
  `/search` initial bundle stays inside the 260 kB budget. The hotel lives in the URL as `?hotelId=` (written only
  for hotels other than 1); a malformed id falls back to 1 at once, an id missing from the list once it loads, with a
  `role="status"` notice when a named hotel could not be used. Availability, the booking body and "today" use the
  selected hotel (`hotelId`, its `timeZone`); the results summary names the hotel, so the live region announces a
  switch. `/booking/:id` and `/guest/:id` show the hotel name ("Hotel {id}" when the list is unavailable), and the
  booking page uses the booking's hotel zone. Limitation: `/guest/:id` splits upcoming and past with one default-zone
  "today", which matters only once hotels are in different zones (RR-40).
- **Server errors are merged into the form:** `ValidationProblemDetails.errorCodes`
  -> `setError(field, { message: t('errors.' + code) })`; `409 room_unavailable`
  -> inline message on the form + refresh availability; `409 concurrency_conflict`
  -> "Booking changed elsewhere - reloaded" and refetch.
- Contract drift guard: `shared/forms/stayDates.test.ts` runs the API's boundary
  cases (today, 30 nights, the 18-month horizon and one past each) through the
  schema. Orval is not configured to emit Zod request schemas, so the cases are
  mirrored from `StayDatesValidator` rather than compared with generated code.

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

As built (F-66):

- `src/realtime/`: `connection.ts` imports `@microsoft/signalr` on demand (not in
  the `/search` initial bundle), WebSockets only, validates every message;
  `RealtimeProvider` (app shell) connects once signed in, stops on sign-out or
  expiry, invalidates `['booking', id]` and every `['guest', ...]` query on a push
  and all booking queries after a reconnect; if the client gives up it starts
  again every 30 s.
- `LiveStatus` under the title of `/booking/:id` and `/guest/:id`: "Live updates
  on / Connecting / Reconnecting / paused, retrying" (text carries the meaning,
  not a live region). The pages' polite live regions say "This booking was
  updated (cancelled) elsewhere" for 8 s; a push within 10 s of the page's own
  change is that change coming back and is not announced. English and Hebrew.
- Server side: with messaging off (core stack) booking-api pushes in process
  after the transaction commits; with messaging on, from its own
  `booking.realtime-push` queue. Staff join `staff:{hotelId}` for each hotel in `hotel_ids` (F-72; none closes
  the connection);
  Admin joins `staff:all`. nginx and the gateway route `/hubs/*` with WebSocket
  upgrade and 60 s idle timeouts (the hub pings every 15 s).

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

**As built (F-67, 2026-12-08).** Where the build differs from the design above:

| Design | As built | Why |
|--------|----------|-----|
| `generateSW` | **`injectManifest`** with our own `src/sw/sw.ts` (Workbox precaching + routing, own `tsconfig.sw.json`) | Every rule of the worker is explicit and reviewable (T-29): precache the hashed shell (JS, CSS, lazy page and Hebrew chunks, icons, manifest), `index.html` **network-first** under one cache key (`grand-hotel-shell`, 4 s timeout), `/api/`, `/hubs/`, `/healthz` never handled. The install step saves the shell once, so a reload offline works right after the first visit |
| TanStack Query persister (IndexedDB) | **Own snapshot** in one IndexedDB record (`grand-hotel-offline`), no `persist-client` package: `src/pwa/OfflineProvider.tsx`, rules in `src/pwa/persistence.ts` | Saves only on a successful read, per query, so an expiry `clear()` never overwrites the device's copy; validated on read (`parseSnapshot`) |
| Persisted for every user | **Guests only** (`role === 'Guest'`): the guest's own history and the **last 5** of their bookings they opened, 7 days each. Staff and Admin pages are never saved | Staff pages show other guests' bookings; matches T-28 "last 5 viewed" |
| Wiped on logout / user switch | Deleted on sign-out, after an erasure (F-62), and when a **different** user signs in; **kept** when the session only expires; a 404/403 on re-read drops that entry. Signing in again as the same guest shows the saved copy at once and re-reads it | An expired session is not the user leaving; the copy is what offline needs |
| Offline data needs a session | **Offline view without a session**: the token is in memory only (RR-05), so a reload offline has no session. While the browser is offline, `RequireAuth` lets the **owner of the saved bookings** see what was saved in the **last 24 hours** read-only (`useViewer()`); back online the saved queries leave the cache and sign-in is required again. The banner names the owner and offers **Remove saved bookings** | Otherwise "available offline" would end at the first reload; residual risk **RR-27** |
| Mutations disabled via `onlineManager` | Offline, the booking page shows "Editing and cancelling are unavailable" instead of the forms; Book buttons read "Unavailable offline"; data export / erasure and sign-in are disabled. Mutations use `networkMode: 'always'`, so nothing is paused and replayed later (T-30) | No offline queue |
| Banner "showing data from <time>" | Global banner (`OfflineBanner`) + "Saved <time>" next to the page title (`SavedAt`); pages that were never saved say so instead of loading forever; search says it needs a connection, or keeps loaded results with a notice and no booking | Time belongs to the page's data, not the app |
| Update prompt | `registerType: 'prompt'`: "A new version of the site is available. Reload" (`UpdatePrompt`); the waiting worker takes over only on Reload (`SKIP_WAITING`). Registration (`src/pwa/register.ts`, workbox-window) is a dynamic import after the first render: `/search` initial JS 252.9 of 260 kB | Budget (ADR 0009 rule 7) |
| - | Manifest `/manifest.webmanifest` (standalone, `start_url /search`, 192/512 and maskable icons, theme `#1f3a5f`); nginx serves it and `/sw.js` with `Cache-Control: no-cache` and their own MIME types; CSP adds `worker-src 'self'; manifest-src 'self'` | Installable; T-29 |
| - | Offline (or when the network takes longer than 4 s), the shell's CSP nonce is the one saved with that response (header and meta tag together), so styles still load; otherwise every navigation gets a fresh nonce. Only a 200 HTML answer with the nginx CSP and a style nonce can become the saved shell | D-14 nonce stays per response whenever the network answers in time |

## 8. Internationalisation and RTL (F-60, M6)

- i18next with namespaces per feature (`search`, `booking`, `guest`, `common`,
  `errors`), JSON resources `src/i18n/locales/{en,he}/*.json`, lazy-loaded.
- Language switch sets `<html lang dir>` (`he` -> `rtl`) **and** the AntD
  `ConfigProvider` in `AntdProvider`: `direction={i18n.dir()}`,
  `locale={lang === 'he' ? he_IL : en_US}` (from `antd/locale`), plus
  `dayjs.locale('he')` for the pickers. Locale packs are lazy-loaded with the
  language. Choice persisted in `localStorage` (not sensitive).
- **Logical CSS only** from M2 (`margin-inline-start`, `inset-inline-end`,
  `text-align: start`); a lint rule (stylelint) rejects physical properties, so
  RTL needs no CSS rework later. AntD 6 components already use logical
  `start`/`end` positions and ship RTL styles in the extracted CSS.
  Direction-sensitive icons (arrows, chevrons) are mirrored via a small
  `DirIcon` helper.
- Dates, numbers and currency through `Intl.DateTimeFormat` / `Intl.NumberFormat`
  with the active locale; stay dates stay as calendar dates (no time-zone shift);
  UTC instants from the API (`createdAt`, `updatedAt`, audit times) are formatted
  with `timeZone` = the hotel's zone (D-09).
- **Server messages are never shown raw:** the SPA maps ProblemDetails `code` and
  `errorCodes` to i18n keys, falling back to a generic localised message.
- From M2 every string goes through `t()` (English only) so M6 only adds `he`.

**As built (F-60, 2026-12-08).** Where the build differs from the design above:

| Design | As built | Why |
|--------|----------|-----|
| JSON per namespace, lazy-loaded | English is bundled; all Hebrew namespaces are one lazy chunk (`src/i18n/locales/he/index.ts`, ~4 kB gzip), loaded with AntD's `he_IL` before the switch renders | One request per language; `/search` initial JS 247.7 kB of the 260 kB budget |
| Language switch | One header button offering the other language in that language (`lang` on the label, WCAG 3.1.2); `<html lang dir>`, `ConfigProvider direction` and `locale` change in the same render | Two languages need no menu |
| First visit | The stored choice, else Hebrew for a `he`/`iw` browser, else English; loaded before the first render (no English flash) | - |
| Storage | `localStorage["grand-hotel.language"]` holds `en` or `he` only; any other value is ignored | Not sensitive; T-27 unchanged (no `<Trans>`, React escaping) |
| `dayjs.locale('he')` | Not needed | The stay dates use the native date input (F-21), so no AntD picker uses dayjs |
| stylelint rule against physical properties | A Vitest check (`src/i18n/i18n.test.ts`) fails on physical properties and `left`/`right` values in every CSS file | No new dev dependency for one rule |
| `DirIcon` helper | Not needed yet | The pages have no direction-sensitive icons |
| - | Hebrew plurals have `_one`, `_two`, `_other` (`Intl.PluralRules('he')`); a test checks key and placeholder parity with English | - |
| - | Fields that show a validation error are validated again after a switch, so the message changes language too (`useRevalidateOnLanguageChange`) | Messages are text produced at validation time |

Tests: unit tests for the switch through the real app (AntD `-rtl` classes), the resources and the CSS check; E2E
`e2e/hebrew-rtl.e2e.ts` searches in Hebrew right to left, reloads, switches back, and opens a `he-IL` browser in
Hebrew, with axe and the CSP guard on every page.

## 9. Folder structure

```text
frontend/
  src/
    app/                 # bootstrap: providers, router, QueryClient, error boundaries, layout
      providers/         # AntdProvider (ConfigProvider + AntD App), AuthProvider, QueryProvider, I18nProvider (M6), RealtimeProvider (M6)
      theme.ts           # AntD design tokens - single source for runtime config and CSS extraction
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
      loyalty/           # M7 - LoyaltyPage (route chunk) over the Orval loyalty client (src/api/generated-loyalty)
      analytics/         # M6 - staff dashboard: AnalyticsPage (route chunk), BarChart (plain SVG, no chart library), range.ts
    realtime/            # M6 - SignalR connection + query invalidation
    pwa/                 # M6 - SW registration, offline banner, persister config
    i18n/                # i18next setup, locales/en, locales/he (M6)
    shared/
      ui/                # thin wrappers over AntD: FormField (RHF Controller + Form.Item), DateField (native date input), StayDatesForm (search + edit dates),
                         # PageState (Skeleton / Empty / Alert + Retry), LiveRegion, DirIcon
      lib/               # dates (StayPeriod helpers, dayjs setup), money, format
      styles/            # global.css (logical properties, uses var(--ant-*) tokens); generated/antd.css (build output, git-ignored)
    test/                # MSW server setup, render helpers (AntdProvider), matchMedia stub, fixtures
  e2e/                   # Playwright journeys (search-book, edit-cancel, history) + axe + CSP-violation check
  scripts/
    extract-antd-css.ts  # @ant-design/static-style-extract with app/theme.ts, runs before vite build
  orval.config.ts
  vite.config.ts
```

Rules: features import from `shared` and `api`, never from each other (shared
pieces move down to `shared`); pages are thin and compose feature components;
only `api/http.ts` talks to the network. Features use AntD components directly
for display (`Card`, `Typography`, `Button`, `Tag`, `Descriptions`, `Modal`);
form fields and page states go through the `shared/ui` wrappers so validation,
ARIA wiring and RTL behaviour live in one place. No static `message.*` /
`Modal.confirm` calls - use the hooks from AntD `App` (theme, locale and
direction aware). No runtime CSS-in-JS of our own and no global `.ant-*`
overrides; customisation is by tokens.

## 10. Quality budgets

| Budget | Target |
|--------|--------|
| Initial JS (gzip) for `/search` | <= **260 kB**, raised from 150 kB to 220 kB (F-20) and to 260 kB (F-21) by Anton on 2026-12-07; the F-20 shell measures about 208 kB and the F-21 page about 243 kB. Charts, SignalR and heavy AntD components (`Table`, `Upload`) are lazy-loaded, and AntD is imported per component and icon. `npm run build` checks the budget with `scripts/check-bundle.ts`; see ADR 0009 rule 7 |
| Initial CSS (gzip) | <= 50 kB (themed AntD subset + global CSS), checked with JS; the components to extract are listed in `scripts/extract-antd-css.ts` |
| CSP | Zero `securitypolicyviolation` events and no runtime-inserted `<style>` in the production build (Playwright) |
| Lighthouse mobile accessibility | >= 90 on the three pages; axe in Playwright; primary colour token >= 4.5:1 with white text |
| Usable at | 360 px width, keyboard only; touch targets 44 px (`controlHeight` token) |
| Component test coverage | features/* and api/http.ts covered with MSW-backed tests |

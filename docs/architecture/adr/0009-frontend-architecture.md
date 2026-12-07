# ADR 0009 - Frontend architecture

- **Status:** Accepted (G2, 2026-12-06) - Ant Design (D-13), Orval for the SPA (D-15), CSS nonce fallback pre-approved (D-14), hotel time zone for dates (D-09)
- **Date:** 2026-12-06 (revised the same day after the human decision below)
- **Deciders:** Anton (human, component library), `arch-architecture-lead` (approver), `arch-software-architect` (author), `dev-tech-leader`, `product-ux-specialist`, `arch-security-architect` (token storage, offline data, CSP)
- **Traces:** R-20..R-26, R-31, B-11, B-13, B-14, B-15; F-20..F-23, F-60, F-66, F-67, F-68
- **Decision driver:** human decision 2026-12-06 - **"We're going to use the AntD components library for UI/UX."** Recorded as D-13 in the [architecture overview](../README.md#decisions-requiring-anton-at-g2).

## Context and problem statement

M2 must deliver three pages (`/search`, `/booking/:id`, `/guest/:id`) in about
1.5 hours with routing, validation with visible errors, loading states and a
mobile-first layout. M6 adds Hebrew/RTL, real-time updates, offline PWA and an
analytics dashboard. The roadmap wants frontend work to start before the API
exists (against mocks from the OpenAPI draft). How do we structure the SPA so
M2 is fast and M6 is additive?

Anton chose **Ant Design (AntD)** as the component library. This revision
records how AntD fits the rest of the design: theming, forms, dates, RTL,
bundle size, accessibility and - most important for security - the strict
Content-Security-Policy of [ADR 0016](0016-edge-protection-rate-limiting-and-headers.md),
because AntD styles components with CSS-in-JS.

## Decision drivers

- **Human decision: Ant Design** as the component library (2026-12-06)
- Type safety end to end; no hand-maintained DTOs drifting from the API
- Explicit loading / empty / error states with little code (R-25, UX state matrix)
- Client validation identical to server validation (R-24)
- Security: JWT never in `localStorage` (prohibited); **CSP stays strict** (no `'unsafe-inline'`)
- M6 features (RTL, SignalR, PWA) pluggable without restructuring
- Small bundle, fast on mobile (`/search` initial JS <= 260 kB gzip, raised from 150 kB to 220 kB at F-20 and to 260 kB at F-21 by Anton on 2026-12-07); testable with MSW
- WCAG 2.2 AA (UX: labels, `aria-describedby`, 44 px targets, 4.5:1 contrast)

## Ant Design facts this ADR relies on (verified 2026-12-06)

| Fact | Source |
|------|--------|
| Current major is **v6** (6.0 released 24 Nov 2025; latest 6.7.2 on 2026-11-23). v6 requires React >= 18 and supports **React 19 natively** - the v5 `@ant-design/v5-patch-for-react-19` package is no longer needed | [v6 migration guide](https://ant.design/docs/react/migration-v6), [changelog](https://ant.design/changelog), [6.0 release note](https://dev.to/zombiej/ant-design-60-is-released-bfa) |
| v6 uses **CSS variables by default** and offers a **`zeroRuntime`** theme mode: AntD stops generating component styles at runtime and the app imports pre-built CSS (`antd/dist/antd.css`, or a themed subset generated with `@ant-design/static-style-extract`) | [Customize theme](https://ant.design/docs/react/customize-theme), [SSR / static extraction](https://ant.design/docs/react/server-side-rendering) |
| Design tokens: Seed -> Map -> Alias tokens, algorithms (`defaultAlgorithm`, `darkAlgorithm`, `compactAlgorithm`) and per-component tokens, all through `ConfigProvider theme` | [Customize theme](https://ant.design/docs/react/customize-theme) |
| `ConfigProvider` props: `direction: 'ltr' \| 'rtl'`, `locale` (packages in `antd/locale`, e.g. `he_IL`), `theme`, and `csp: { nonce }` ("some components use dynamic style to support wave effect") | [ConfigProvider](https://ant.design/components/config-provider) |
| v6 components use logical positions (`start` / `end`) for RTL; IE dropped, modern browsers only | [6.0 release note](https://dev.to/zombiej/ant-design-60-is-released-bfa), [v6 migration guide](https://ant.design/docs/react/migration-v6) |
| Date components use **dayjs** (default date library since v5) | [DatePicker](https://ant.design/components/date-picker) |

## Considered options

**Component library / styling** (decided by Anton; options kept for the record)

| Option | Pros | Cons |
|--------|------|------|
| **Ant Design 6** | Complete component set (forms, DatePicker/RangePicker, Grid, Skeleton, Alert, Result, Modal, Table for analytics); built-in RTL and Hebrew locale; token-based theming; React 19 native | Larger than headless kits; CSS-in-JS by default (CSP impact - solved below); default primary colour fails 4.5:1 with white text (fixed by tokens) |
| CSS Modules + own components (previous draft) | Smallest bundle; no CSP question | Every component (date range picker, dialogs, toasts) hand-built and a11y-tested |
| Headless (Radix / React Aria) + CSS Modules | Strong a11y, small | More assembly work; no ready date range picker |

**Forms with AntD**

| Option | Pros | Cons |
|--------|------|------|
| AntD `Form` (rc-field-form store + `rules`) | Native to the library; label / help / status wiring automatic | Second validation language next to Zod (async-validator rules); cross-field rules (`checkOut > checkIn`, <= 30 nights) and server-error merge are clumsier; cannot reuse the Orval-generated Zod schemas directly |
| **React Hook Form + Zod, AntD as presentation** (`Controller` + `Form.Item` for layout only) | **One** rule set: Zod schemas mirroring the API (and checked against Orval's generated request schemas); `setError` maps `ValidationProblemDetails.errorCodes`; uncontrolled-by-default, few re-renders; framework-agnostic tests | A thin wrapper (`FormField`) must wire `id`, `aria-describedby`, `aria-invalid`, `validateStatus` and `help` itself |

**CSP with AntD CSS-in-JS**

| Option | Pros | Cons |
|--------|------|------|
| **`zeroRuntime` + build-time static CSS** (themed via `@ant-design/static-style-extract`), wave effect disabled | `style-src 'self'` unchanged; no runtime style work (faster); CSS cacheable and immutable | Theme changes need a rebuild (dark mode via CSS variables still possible); v6-era feature - must be proven in the M2 spike |
| Runtime CSS-in-JS + per-response nonce (`ConfigProvider csp={{ nonce }}`) | Supported by AntD | A static SPA has no per-request HTML: needs nginx to inject a fresh nonce into `index.html` and emit the matching CSP header for `/`; S3/CloudFront hosting would need edge compute |
| Runtime CSS-in-JS + `style-src 'unsafe-inline'` | Zero effort | Weakens CSP (CSS injection / exfiltration); contradicts ADR 0016 and threat T-27 - **rejected** |

**API client generation** (Kiota row added 2026-12-06 after Anton's question - **D-15 decided by Anton 2026-12-06: Orval stays for the SPA**)

| Option | Pros | Cons |
|--------|------|------|
| **Orval 8** (chosen) | One config generates the typed `fetch` client, **TanStack Query hooks**, **Zod schemas** and **MSW handlers + faker data** from `openapi.yaml` - exactly our stack; v8 defaults to `fetch` (no axios) so it adds no runtime library beyond TanStack Query and Zod, which we use anyway; targets OpenAPI 3.1 | Community project (MIT), not vendor-backed; v8 needs Node >= 22.18 for generation; generated hook style must be wrapped (features use wrapped hooks) |
| `openapi-typescript` + `openapi-fetch` | Types only, tiny runtime | Hooks, Zod schemas and MSW handlers hand-written |
| Hand-written client | Full control | DTO drift - violates the type-safety driver |
| **Kiota (TypeScript)** - Microsoft, MIT | Vendor-maintained, one generator for many languages (same tool could produce the .NET clients - see below); fluent request builders that mirror the URL (`client.api.bookings.byBookingId(id).put(body)`); reads OpenAPI 3.1 (v1.35.0, Sep 2026, handles ASP.NET Core's 3.1 output); middleware pipeline (retry, redirect, headers inspection) | **TypeScript generation, abstractions and HTTP library are still Preview** (C# is Stable); runtime `@microsoft/kiota-bundle` is still `1.0.0-preview.100` with 6 `@microsoft/kiota-*` packages, about **20 kB gzip** - on a `/search` budget already at risk (rule 7); generates **no TanStack Query hooks, no Zod schemas (no runtime validation) and no MSW mocks** - we would hand-write all three, losing the "frontend before the API exists" workflow; its built-in retry handler (429/503) would overlap TanStack Query retries |

Server state and token storage options are unchanged from the first draft:
TanStack Query vs router loaders vs RTK Query (TanStack chosen); in-memory vs
web storage (prohibited) vs `HttpOnly` cookie + BFF (rejected for now in
[ADR 0014](0014-identity-and-access.md), RR-05).

### Kiota evaluation (D-15 - SPA part decided 2026-12-06: keep Orval)

Anton asked (2026-12-06): *"OpenAPI: won't Kiota be a better choice for
generating the API client?"* Facts checked 2026-12-06 (sources in Links):

| Question | Kiota | Orval |
|----------|-------|-------|
| Maturity | C# Stable; **TypeScript Preview** (generation, abstractions, HTTP); latest Kiota v1.35.0 (4 Sep 2026) | v8 (fetch default, OpenAPI 3.1); widely used with TanStack Query |
| Runtime in the browser | `@microsoft/kiota-bundle` 1.0.0-preview.100, 6 deps, ~86.7 kB min / ~20.4 kB gzip | None beyond `fetch` + TanStack Query + Zod (already in the stack) |
| Output style | Fluent request builders per path segment, models + serializer functions, request adapter | Plain functions + `useXxx` query/mutation hooks |
| TanStack Query hooks / Zod / MSW | No / No / No | Yes / Yes / Yes |
| OpenAPI 3.1 | Yes | Yes (v8 targets 3.1) |
| .NET clients | **Yes, Stable** - integrates with `IHttpClientFactory` (`AddKiotaHandlers` / `AttachKiotaHandlers`) | No |

**Recommendation.** For the **React SPA keep Orval**: Kiota TypeScript is
Preview, adds ~20 kB gzip of runtime to a tight budget and generates none of the
TanStack Query hooks, Zod schemas and MSW handlers that our M2 plan (frontend
first, against mocks) depends on. Kiota's strength is elsewhere: a **Stable C#
generator** for typed **service-to-service clients** - booking-api -> pricing-api
(`GET /api/prices/quote`, behind `IPricingProvider`, [ADR 0008](0008-pricing-integration.md))
and notification-worker -> booking `/internal/guests/{id}/contact`. We recommend
Kiota C# for those from M5, under three rules: (1) each provider publishes its
OpenAPI document (pricing-api needs one; booking's `/internal/*` paths go into a
separate internal document, not the public `openapi.yaml`); (2) the generated
client sits in the consumer's Infrastructure behind the existing port, so
handlers never see Kiota types; (3) resilience stays with
`Microsoft.Extensions.Http.Resilience` (ADR 0008) - Kiota's default retry and
redirect handlers are **not** attached, otherwise retries multiply and break the
1 s budget. Fallback: a hand-written typed `HttpClient` (only 2-4 endpoints), which
is the documented fallback in ADR 0008. Anton confirmed Orval for the SPA on 2026-12-06 (D-15) and **approved Kiota C# for service-to-service clients from M5 at G2 (2026-12-06)**, recorded in [ADR 0008](0008-pricing-integration.md).

## Decision outcome

**Chosen:** React Router data router with lazy routes; **Orval-generated**
typed client, TanStack Query hooks, Zod schemas and MSW handlers from
`docs/api/openapi.yaml`; **TanStack Query** for all server state; **Ant Design 6**
as the component library, themed by tokens through one `ConfigProvider`, in
**`zeroRuntime` mode with build-time static CSS**; **React Hook Form + Zod**
for form state and validation with AntD components as the presentation layer;
token **in memory**; feature-folder structure; CSS Modules only for page
layout, using AntD CSS variables and **logical properties**; and for M6:
SignalR as an *invalidation signal*, PWA via `vite-plugin-pwa` with **no
service-worker caching of API responses**, i18next + AntD `direction`/`locale`
for Hebrew/RTL.

Full design: [`../frontend.md`](../frontend.md).

### Ant Design rules

1. **One `AntdProvider`** (`src/app/providers/AntdProvider.tsx`) wraps the app:
   `theme` from `src/app/theme.ts` (`zeroRuntime: true`, `cssVar` on, brand
   tokens), `locale` and `direction` from the active i18next language, `wave={{ disabled: true }}`
   (the wave effect is the one documented dynamic-style user), `componentSize` default.
   AntD's `App` component supplies context-aware `message` / `notification` / `modal`
   (static `message.success()` calls are banned by lint - they bypass theme, locale and direction).
2. **Static CSS:** `scripts/extract-antd-css.ts` runs `@ant-design/static-style-extract`
   with the same `theme.ts` before `vite build` and emits a hashed CSS file
   imported once. A Playwright check fails on any `securitypolicyviolation`
   event or any runtime-inserted `<style>` element in the production build. **ADR 0016's
   `style-src 'self'` is unchanged.** Contingency (D-14, **pre-approved by Anton
   at G2 2026-12-06**): if the M2 spike shows AntD or `@ant-design/icons` still
   injecting styles, use a per-response nonce from the frontend nginx
   (`ConfigProvider csp={{ nonce }}`, CSP `style-src 'self' 'nonce-...'`) without
   a further decision; `'unsafe-inline'` stays forbidden.
3. **Tokens, not overrides:** brand colours, radius, font and sizes are tokens
   (`colorPrimary` must give >= 4.5:1 with white text - AntD's default
   `#1677ff` is ~4.1:1, so we use e.g. `#0958d9` ~6.2:1; `controlHeight: 44`
   for touch targets). Page CSS uses `var(--ant-*)` variables; no global
   `.ant-*` selector overrides, no runtime CSS-in-JS of our own (no `antd-style`,
   no `styled-components`).
4. **Forms:** React Hook Form + `zodResolver`; a shared `FormField` component
   renders AntD `Form.Item` (label, `validateStatus`, `help`) around a `Controller`
   and sets `id`, `aria-invalid`, `aria-describedby`. AntD `Form` is used with
   `component={false}` or as a layout container only - **no AntD `rules` and no
   `name` binding**. Zod schemas mirror the API and are checked against Orval's
   generated request schemas in a unit test. Schemas import **`zod/mini`** (the tree-shakable Zod 4 build, same
   rules and `zodResolver` support): classic `zod` cost about 8 kB gzip more on `/search` (measured at F-21).
5. **Dates:** *Amended at F-21 (2026-12-07):* the stay-date fields use the **native
   `<input type="date">`** (`shared/ui/DateField`, styled with `var(--ant-*)` tokens) instead of
   `DatePicker` / `RangePicker`. Measured cost of the AntD picker on `/search`: **+71 kB gzip JS**,
   more than the whole budget headroom. The native input gives the platform picker on phones (360 px
   fits by design), typed input for keyboards and screen readers, and `min` / `max` from the same
   hotel-zone rules; the display format follows the browser's locale. The text below is the original
   design, kept for the rules that still apply (calendar dates, hotel time zone, 18-month horizon):
   AntD `DatePicker` / `RangePicker` with dayjs (`customParseFormat`, AntD `DatePicker` / `RangePicker` with dayjs (`customParseFormat`,
   locale `he` loaded with the language). Stay dates are **calendar dates**
   serialised as `YYYY-MM-DD`, never `Date`/ISO instants. Time (D-09, decided by
   Anton at G2 2026-12-06 - "UTC in DB, Hotels timezone in UI"): the UI displays
   and validates dates in the **hotel's** time zone (not the browser's), using the
   dayjs `utc` + `timezone` plugins and the hotel's IANA zone (until M7: the
   frontend container's `HOTEL_TIME_ZONE`, rendered by nginx into a `<meta>`
   flag from the same compose value as booking-api's `Hotel__TimeZone`, so no
   rebuild and no new endpoint; from M7: `Hotels.TimeZone` via `GET /api/hotels`); timestamps from the API
   (`createdAt`, audit times) are UTC instants rendered in the hotel zone.
   `disabledDate` blocks days before "today" in the hotel time zone - the same
   rule the API applies - and beyond 18 months; the
   30-night limit is enforced by Zod and hinted in the picker. Phones (`xs`, `sm`)
   use **two `DatePicker`s** (the two-month range panel does not fit 360 px - also
   matches the UX wireframe); `md` and up use `RangePicker`.
6. **Icons:** `@ant-design/icons`, imported per icon (named imports, tree-shaken);
   direction-sensitive icons (arrows, chevrons) flipped in RTL by a small `DirIcon` helper.
7. **Bundle:** AntD ships ES modules and tree-shakes under Vite without a
   babel import plugin. Routes are lazy; heavy components (`Table`, charts,
   `Upload`) are allowed only in lazy M6/M7 routes; no `@ant-design/pro-components`.
   `scripts/check-bundle.ts` runs in CI after `vite build` and fails above the `/search` budget
   (**260 kB gzip JS**, checked from the first M2 build). AntD plus React is the largest share,
   so the budget is **at risk** - if exceeded the response is to trim imports
   or lazy-load the picker, and a budget change needs the Architecture Lead.
   **Measured at F-20 (2026-12-07):** the app shell alone is about 208 kB gzip:
   React DOM about 63 kB, AntD core about 65 kB, React Router about 30 kB and
   i18next about 15 kB. Even an empty AntD app cannot meet 150 kB, so **Anton
   raised the budget to 220 kB** on 2026-12-07 and kept the stack. To stay
   inside it: no AntD `App` in the shell (the notification hook is used instead),
   `Result` pages and route pages are lazy, and `Typography` stays out of the
   `/search` route.
   **Measured at F-21 (2026-12-07):** the real `/search` page (form, validation, results, Book) adds
   React Hook Form (about 14 kB), Zod core (about 12 kB even with `zod/mini`) and a few AntD
   components, for **243 kB**; without React Hook Form and Zod it would still be about 225 kB. Anton
   raised the budget to **260 kB** on 2026-12-07 and kept the form stack.
   Initial CSS is tracked separately (target <= 50 kB gzip, themed subset).
8. **Mobile-first layout:** AntD `Grid` (`Row`/`Col`, breakpoints `xs` < 576,
   `sm` >= 576, `md` >= 768, `lg` >= 992, `xl` >= 1200, `xxl` >= 1600),
   `Flex`, `Space` and `Grid.useBreakpoint()`; designs start at `xs`/360 px (R-23).
9. **Accessibility:** AntD gives keyboard support and ARIA for most components,
   but we do not assume it: every input has a visible label; status messages use
   our own `aria-live="polite"` region (not only `message` toasts); route-level
   errors use `Result`/`Alert` with focus moved to the heading; axe checks in
   Playwright plus Lighthouse >= 90. The DatePicker accepts typed input in the
   displayed format so keyboard and screen-reader users are not forced into the calendar grid.

### General rules (unchanged)

1. Generated code is never edited; CI regenerates and fails on diff.
2. Only `src/api/http.ts` talks to the network (auth header, correlation id,
   timeout, ProblemDetails -> `ApiProblem`).
3. Server push never writes data into the cache; it invalidates queries.
4. Mutations are disabled offline; bookings must hit the live constraint (ADR 0005).
5. Every string goes through `t()` from M2; RTL in M6 is configuration
   (`<html dir lang>` + AntD `direction` + `he_IL` + dayjs `he`).
6. Features do not import each other; shared code lives in `shared/`.

### Consequences

- Good: contract drift becomes a CI failure; frontend can run fully on MSW
  before the API exists and in component tests.
- Good: AntD supplies date range picking, skeletons, alerts, results, modals
  and grid out of the box - M2 spends its 1.5 h on behaviour, not widgets;
  M6 RTL and Hebrew are mostly `ConfigProvider` configuration.
- Good: CSP stays strict; no runtime style injection also removes CSS-in-JS
  work from the main thread.
- Bad: bigger dependency and bundle than hand-built components; the `/search`
  budget is tight (rule 7). Static CSS extraction is an extra build step and
  must be kept in sync with `theme.ts` (same file feeds both, CI rebuilds).
- Bad: two libraries meet in forms (RHF state, AntD presentation); the
  `FormField` wrapper is the single integration point and is unit-tested.
- Bad: AntD's default look and colours need token work for brand and contrast.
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
- Test setup: Vitest/jsdom needs a `window.matchMedia` stub for AntD Grid
  and responsive components (shared `test/setup.ts`).
- Effort: AntD setup (provider, tokens, CSS extraction, `FormField`) costs
  about 20-30 minutes of M2 and is repaid by not building widgets; net neutral
  against the 90-minute M2 plan.

## Links

- [`../frontend.md`](../frontend.md), [`../../api/openapi.yaml`](../../api/openapi.yaml), [`../../product/ux/README.md`](../../product/ux/README.md)
- [ADR 0005](0005-double-booking-prevention.md) (409 handling), [ADR 0006](0006-async-messaging-with-outbox.md) (realtime fan-out), [ADR 0014](0014-identity-and-access.md) (token, hub groups), [ADR 0016](0016-edge-protection-rate-limiting-and-headers.md) (CSP)
- API client (checked 2026-12-06, D-15): [Kiota repository and language support table](https://github.com/microsoft/kiota), [Kiota releases](https://github.com/microsoft/kiota/releases) (v1.35.0), [Kiota runtime dependencies](https://learn.microsoft.com/hu-hu/openapi/kiota/dependencies), [`@microsoft/kiota-bundle` size](https://depscope.dev/pkg/npm/@microsoft/kiota-bundle), [Kiota middleware](https://learn.microsoft.com/openapi/kiota/middleware), [Kiota .NET dependency injection](https://learn.microsoft.com/en-us/openapi/kiota/tutorials/dotnet-dependency-injection), [Orval README](https://cdn.jsdelivr.net/gh/orval-labs/orval@master/README.md), [Orval v8 upgrade guide](https://www.orval.dev/versions/v8)
- Ant Design: [migration to v6](https://ant.design/docs/react/migration-v6), [ConfigProvider](https://ant.design/components/config-provider), [customize theme](https://ant.design/docs/react/customize-theme), [server-side rendering / static extraction](https://ant.design/docs/react/server-side-rendering), [style compatibility](https://ant.design/docs/react/compatible-style), [changelog](https://ant.design/changelog)

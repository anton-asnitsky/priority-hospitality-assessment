# ADR 0009 - Frontend architecture

- **Status:** Proposed (awaiting gate G2)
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
- Small bundle, fast on mobile (`/search` initial JS <= 150 kB gzip); testable with MSW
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

API client, server state and token storage options are unchanged from the
first draft: Orval vs `openapi-typescript` vs hand-written (Orval chosen);
TanStack Query vs router loaders vs RTK Query (TanStack chosen); in-memory vs
web storage (prohibited) vs `HttpOnly` cookie + BFF (rejected for now in
[ADR 0014](0014-identity-and-access.md), RR-05).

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
   `style-src 'self'` is unchanged.** Contingency (D-14): if the M2 spike shows
   AntD or `@ant-design/icons` still injecting styles, use a per-response
   nonce from the frontend nginx (`ConfigProvider csp={{ nonce }}`), never `'unsafe-inline'`.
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
   generated request schemas in a unit test.
5. **Dates:** AntD `DatePicker` / `RangePicker` with dayjs (`customParseFormat`,
   locale `he` loaded with the language). Stay dates are **calendar dates**
   serialised as `YYYY-MM-DD`, never `Date`/ISO instants. `disabledDate` blocks
   days before "today" in the hotel time zone (D-09) and beyond 18 months; the
   30-night limit is enforced by Zod and hinted in the picker. Phones (`xs`, `sm`)
   use **two `DatePicker`s** (the two-month range panel does not fit 360 px - also
   matches the UX wireframe); `md` and up use `RangePicker`.
6. **Icons:** `@ant-design/icons`, imported per icon (named imports, tree-shaken);
   direction-sensitive icons (arrows, chevrons) flipped in RTL by a small `DirIcon` helper.
7. **Bundle:** AntD ships ES modules and tree-shakes under Vite without a
   babel import plugin. Routes are lazy; heavy components (`Table`, charts,
   `Upload`) are allowed only in lazy M6/M7 routes; no `@ant-design/pro-components`.
   `rollup-plugin-visualizer` runs in CI; the `/search` budget (150 kB gzip JS)
   is checked from the first M2 build. AntD plus React is the largest share,
   so the budget is **at risk** - if exceeded the response is to trim imports
   or lazy-load the picker, and a budget change needs the Architecture Lead.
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
- Ant Design: [migration to v6](https://ant.design/docs/react/migration-v6), [ConfigProvider](https://ant.design/components/config-provider), [customize theme](https://ant.design/docs/react/customize-theme), [server-side rendering / static extraction](https://ant.design/docs/react/server-side-rendering), [style compatibility](https://ant.design/docs/react/compatible-style), [changelog](https://ant.design/changelog)

# ADR 0016: Edge protection - rate limiting, security headers, CORS and request limits

- **Status:** Accepted (G2, 2026-12-06) - CSS nonce contingency pre-approved (D-14)
- **Date:** 2026-12-06
- **Deciders:** Anton (approver), `arch-architecture-lead`
- **Author:** `arch-security-architect` - **Consulted:** `arch-cloud-architect`, `devops-tech-leader`, `security-tech-leader`
- **Issue:** F-32

## Context and problem statement
Availability search is anonymous (F-11 decision) and must be rate limited (B-18,
F-46: e.g. 30 req/min per IP -> 429 + `Retry-After`). The YARP gateway (B-02,
F-50) becomes the single entry point, but F-46 (M4) ships before the gateway
(M5) and services must not rely on the gateway alone. We also need a consistent
policy for security headers, CORS and request size so that every service and the
SPA are protected the same way.

## Decision drivers
- OWASP API4 (resource consumption) and API6 (sensitive business flows: login, booking).
- Defence in depth: protection survives gateway bypass or misconfiguration.
- Built-in, allow-listed libraries only (`Microsoft.AspNetCore.RateLimiting`, YARP).
- Honest client errors: RFC 7807 + `Retry-After`.
- Local single-instance today, multi-instance cloud later.

## Considered options
| Option | Pros | Cons |
|--------|------|------|
| Rate limit in booking-api only | Ships in M4 without gateway | No protection for other services; DoS reaches the service |
| Rate limit at gateway only | One place, protects all services | Bypass if service reachable directly; F-46 blocked until M5 |
| **Both: gateway (coarse, per IP / per user) + service (endpoint-specific)** | Defence in depth; F-46 ships in M4; gateway adds global protection in M5 | Two configurations (shared policy names, tested) |
| Redis-backed distributed limiter now | Correct across instances | Extra dependency for a single-instance local stack |

## Decision outcome
Chosen: **rate limiting at both gateway and service**, in-memory partitions now,
Redis-backed limiter when running more than one instance (RR-10). Headers and
CORS are set **at the gateway** for everything it serves; services add
`no-store` and their own size limits.

### 1. Rate-limit policies
Partition key: authenticated `sub` when a valid token is present, otherwise client
IP. Client IP is taken from `X-Forwarded-For` **only** when the request comes from
the gateway (`ForwardedHeaders` with `KnownProxies`); the gateway overwrites the header.
In deployment option B (local Kubernetes, [ADR 0020](0020-local-kubernetes-with-terragrunt.md))
the gateway is reached through a NodePort, so it still trusts no inbound forwarding
header; only when the optional Envoy Gateway edge unit is enabled is the Envoy pod
CIDR added to the gateway's `ForwardedHeaders__KnownNetworks` (configuration only,
same pattern as the ALB in the cloud). In-cluster pod IPs are shared NAT-like
sources locally, so per-IP limits there are demonstrative (RR-10 unchanged).
*Security re-confirmation 2026-12-06 (clarification, decision unchanged):* kind
has a single pod CIDR, so the "Envoy pod CIDR" is the whole pod network; when the
Envoy unit is enabled, the gateway's NodePort ingress rule is therefore replaced
by ingress from `envoy-gateway-system` only, so Envoy is the only pod that can
present a trusted header. Services behind the gateway trust the pod CIDR (pod IPs
are not stable), narrowed by NetworkPolicy to the callers allowed to reach them.
`ForwardLimit = 1` everywhere. A spoofed header can only move the sender's own
rate-limit partition; identity never comes from headers ([threat model](../../security/threat-model.md) T-06, T-07).

| Policy | Applies to | Limit (proposed) | Algorithm | Layer |
|--------|------------|------------------|-----------|-------|
| `auth-token` | `POST /api/auth/token` | 5/min per IP **and** 5/min per username | Fixed window | Service + gateway |
| `availability-search` | `GET /api/rooms/availability` | 30/min per IP (anonymous), 60/min per user | Sliding window (6 segments) | Service (F-46) + gateway |
| `pricing-quote` | `GET /api/prices/quote` | 60/min per IP/user | Sliding window | Gateway + pricing-api |
| `booking-mutations` | `POST/PUT/DELETE /api/bookings*` | 10/min per user | Token bucket | Service |
| `gdpr-export` | `GET /api/guests/{id}/export` | 3/hour per user | Fixed window | Service |
| `global` | All gateway routes | 300/min per IP; 100 concurrent requests per instance | Sliding window + concurrency | Gateway |
| (none beyond `global`) | `GET /api/hotels` (F-72, anonymous) | `global` only: the list is public reference data served from booking-api's memory, the same for every caller | - | Gateway |
| `hub-connections` | `/hubs/*` | 5 concurrent connections per user | Concurrency | Service |
| `internal` (F-52: `internal-client`) | booking-api `/internal/*` (never routed by the gateway) | 600/min per service client (`client_id` of the service token; `sub` is `client:{id}`) | Token bucket (burst 600, one token every 100 ms) | Service |
| `internal-token` (F-52) | `POST /internal/auth/token` (anonymous, client credentials) | 30/min per caller address | Fixed window | Service |
| `browser-telemetry` | `POST /otlp/v1/logs` - only if the optional browser telemetry is switched on ([ADR 0012](0012-observability-opentelemetry.md) section 7); `POST` with `Content-Type: application/json` only, `Authorization` and cookies stripped before forwarding | 30/min per IP, 8 KB body | Fixed window | Gateway |

Business cap (not a rate limit): max **5 active future bookings per guest** (API6, inventory hoarding).

Rejection: **429** `ProblemDetails` (`type`, `title: "Too many requests"`, `traceId`) +
`Retry-After: <seconds>`; the SPA shows a countdown and disables the search button.
Rejections are logged as security events (partition key as a keyed hash) and counted as an OTel metric.

### 2. Security headers (gateway, all responses)
| Header | Value |
|--------|-------|
| `Content-Security-Policy` | `default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; connect-src 'self'; worker-src 'self'; manifest-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'` |
| `Strict-Transport-Security` | `max-age=31536000; includeSubDomains` - **cloud / TLS only** (not sent on local HTTP) |
| `X-Content-Type-Options` | `nosniff` |
| `Referrer-Policy` | `no-referrer` |
| `Permissions-Policy` | `camera=(), microphone=(), geolocation=(), payment=()` |
| `Cross-Origin-Opener-Policy` | `same-origin` |
| `Cross-Origin-Resource-Policy` | `same-origin` |
| `Cache-Control` | `no-store` on all `/api/*` responses except anonymous availability/quote (`private, max-age=0`), the hotel list `GET /api/hotels` (`public, max-age=300`: non-personal, identical for every caller; F-72, the gateway strips `Authorization` and cookies on that route) and static assets (hashed, immutable) |
| Removed | `Server`, `X-Powered-By`, `X-AspNet-Version` |

Swagger UI (Development only) gets a route-specific relaxed CSP; production CSP is never weakened globally.

*Security re-confirmation 2026-12-06 (clarification, decision unchanged):* in
core mode (M2 onwards, no gateway) the **frontend nginx sends the same header set**
for what it serves (one shared nginx snippet, HSTS only with TLS); behind the
gateway the gateway sets them and, for `/`, keeps the frontend's CSP instead of
adding a second one. The Playwright CSP check first asserts that a CSP header is
present on `/`, so a missing header cannot pass as "zero violations" (T-27).

**CSP and Ant Design (2026-12-06, after Anton chose AntD - [ADR 0009](0009-frontend-architecture.md)).**
AntD styles components with CSS-in-JS, which by default inserts `<style>`
elements at runtime and would be blocked by `style-src 'self'`. Chosen: **no
change to the policy.** The SPA runs AntD 6 in `zeroRuntime` mode and loads a
build-time CSS file extracted from the same theme tokens
(`@ant-design/static-style-extract`), with the wave effect disabled, so
nothing is injected at runtime. React `style` props are applied through the
CSSOM, which CSP does not block. Verification: Playwright fails on any
`securitypolicyviolation` event or runtime `<style>` element on the three
pages (ASVS V3). Rejected: `style-src 'unsafe-inline'` (CSS injection /
exfiltration, weakens T-27). **Contingency (D-14):** if the M2 spike shows
injection that cannot be switched off, the frontend nginx emits a per-response
nonce in `index.html` and in `style-src 'self' 'nonce-<value>'` for the HTML
document (passed to `ConfigProvider csp={{ nonce }}`); the gateway passes that
header through for `/` only. **Pre-approved by Anton at G2, 2026-12-06 (D-14):**
it may be applied without a further decision if the spike triggers it;
`arch-security-architect` reviews the implementation (nonce >= 128 bit from a
CSPRNG, e.g. nginx `$request_id`, fresh per response, `style-src` only -
`script-src 'self'` unchanged, `index.html` served `no-store` and fetched
network-first by the F-67 service worker so a precached shell never freezes the
nonce). `'unsafe-inline'` stays rejected.

**Contingency applied (F-44, 2026-12-07).** The Playwright journeys showed AntD 6 still injecting its
theme CSS variables as `<style>` elements under `zeroRuntime`, and the F-40 nginx header had fallen back to
`'unsafe-inline'`. D-14 is now in place as specified: `location /` sets `'nonce-$request_id'` (128 random
bits per response) in `style-src` and renders the same value into `<meta name="csp-nonce">`; `index.html`
is `no-store`; the SPA passes it to `ConfigProvider csp`; a shim stamps it on the two `@rc-component/util`
styles that bypass the provider (Modal scroll lock, scrollbar probe) and nothing else. Other locations send
`style-src 'self'` without a nonce. `scripts/compose-smoke.sh` and the E2E fixture fail on `'unsafe-inline'`,
a missing or mismatched nonce, any violation event, or a nonce-less `<style>`.
SignalR uses same-origin `wss:` / `ws:` which `connect-src 'self'` covers.
**Observability (2026-12-06, after Anton's decision D-07):** no CSP change. The SPA
loads no third-party telemetry script; the optional browser telemetry posts to
same-origin `/otlp/v1/logs` (covered by `connect-src 'self'`); Datadog RUM, which
would need a third-party `connect-src`, is not used ([ADR 0012](0012-observability-opentelemetry.md)).

### 3. CORS
- Compose and cloud: SPA and APIs are **same-origin** behind the gateway -> no CORS headers emitted.
- Development only: allow `http://localhost:5173` (Vite) explicitly; methods `GET, POST, PUT, DELETE`; headers `Authorization, Content-Type, X-Correlation-ID`; expose `Location, Retry-After, X-Correlation-ID`; **no** `AllowCredentials`, never `*`.
- Services behind the gateway emit no CORS headers at all.

### 4. Request limits
| Limit | Value |
|-------|-------|
| Request body (gateway + Kestrel) | 64 KB for `/api/*` (Kestrel default is ~30 MB) -> 413 |
| Request headers total / single header | 32 KB / 8 KB; URL 4 KB |
| JSON | `MaxDepth = 32`; unknown properties rejected on command DTOs |
| Paging / ranges | `pageSize <= 100`; stay <= 30 nights; date window <= 18 months ahead |
| Timeouts | Request timeout 30 s; Kestrel `RequestHeadersTimeout` 15 s; `MinRequestBodyDataRate` enforced (slowloris) |
| SignalR | `MaximumReceiveMessageSize` 32 KB; client timeout 30 s |
| Gateway routing | Explicit route allow-list; `/health/*` detail, `/metrics`, `/swagger`, broker / Mailpit UIs, the opt-in telemetry viewer (Aspire dashboard, D-19, loopback-only) and the collector (except the optional `POST /otlp/v1/logs`) are not routed |

## Consequences
- Good: F-46 ships in M4 at the service and is reinforced in M5 at the gateway; brute force, scraping and hoarding are bounded; headers make XSS-to-token-theft and clickjacking harder.
- Good: limits are configuration (`RateLimiting:*`), tuned by the k6 results (F-63) without code changes.
- Bad: per-instance in-memory counters; IP partitioning is unfair behind NAT and bypassable from many IPs (RR-10); no WAF / bot protection.
- Bad: strict CSP forbids inline scripts/styles - frontend must not rely on them (Vite production build complies; Ant Design complies only in `zeroRuntime` mode with extracted CSS - an extra build step, see section 2).
- Implemented in F-46 (booking-api): `availability-search` as above (`RateLimiting:AvailabilitySearch`), the trusted-proxy rule of section 1 for the compose nginx (`ForwardedHeaders:KnownProxies`, `ForwardLimit = 1`, header ignored when no proxy is configured), and rejections logged as a warning with the policy and the partition as HMAC-SHA256 under a per-process random key (a plain hash of an IPv4 address could be reversed by trying all addresses). `Retry-After` is the full window when the limiter gives none. `booking-mutations` stays with the business cap follow-up. Notes for F-50: once the gateway sits in front of nginx, nginx must pass on the gateway's last hop instead of `$remote_addr`, or every browser looks like the gateway; IPv6 clients should be grouped by /64 so one host cannot rotate addresses.
- Follow-ups: F-50 (gateway policies, headers, CORS, route allow-list), F-66 (hub limits), F-62 (export limit), F-63 (load test validates thresholds), F-64 (rejection metrics).

## Links
- Requirements: B-02, B-13, B-18, B-17, B-20; R-01, R-03
- Features: F-11, F-46, F-50, F-53, F-62, F-63, F-64, F-66
- [Threat model](../../security/threat-model.md) T-04, T-06..T-09, T-14, T-15, T-22, T-25..T-27; RR-03, RR-10
- [ASVS mapping](../../security/asvs-mapping.md) V3, V4, V12, V13; API4, API6, API8
- Related: [ADR 0014](0014-identity-and-access.md) (identity); [ADR 0010](0010-api-gateway-yarp.md) (gateway, which applies these policies), [ADR 0011](0011-deployment-topology-and-cloud-target.md) (topology, loopback ports), [ADR 0020](0020-local-kubernetes-with-terragrunt.md) (option B: NodePort edge, optional Envoy Gateway, threats T-55..T-60)

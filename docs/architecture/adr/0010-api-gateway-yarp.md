# ADR-0010: API gateway with YARP

- **Status:** Accepted (G2, 2026-12-06)
- **Date:** 2026-12-06
- **Deciders:** arch-architecture-lead, arch-cloud-architect (author), arch-security-architect, devops-tech-leader; approval: Anton (human)
- **Traces:** B-02, B-13, B-18, B-05, B-16 - F-46, F-50, F-42, F-45, F-66 - [deployment view](../deployment.md)

## Context
The platform grows from one Booking service (M0-M3) to several services from M5: booking-api (with its SignalR hub, event store and its own CQRS read models), pricing-api, then analytics-api (M6) and loyalty-api (M7) - see [`services.md`](../services.md). The SPA should see **one origin**, and edge concerns should be handled once rather than in every service. Those concerns are routing, CORS, rate limiting on availability search (B-18), a cheap authentication pre-check, correlation ID handling (B-05) and WebSocket pass-through (B-13). The gateway is a bonus (B-02), so the mandatory stack must work without it.

## Decision drivers
1. Same stack as the services (.NET 10), so the team reuses skills, tooling, OTel instrumentation and test harnesses.
2. Edge features configured as code and env vars (12-factor), testable with `WebApplicationFactory`.
3. First-class WebSocket / SignalR, HTTP/2 and gRPC pass-through.
4. Small footprint in compose and Fargate; no extra control plane.
5. Correlation ID and W3C trace propagation with no custom glue.
6. Credibility with a reviewer: an established, supported technology with a clear story.

## Considered options

| Option | Pros | Cons |
|--------|------|------|
| **YARP** (Microsoft reverse-proxy library, .NET 10 host) | Same language/runtime; config-driven routes (`ReverseProxy` section, overridable via env); built-in ASP.NET Core rate limiting, CORS, JWT auth, health checks, OTel; active + passive health checks; WebSockets; tiny custom middleware for correlation ID | We own a small host process (patching via .NET base image); fewer turnkey plugins than Kong |
| nginx (OSS) | Very fast, tiny, already used to serve the SPA | Rate limiting / JWT validation need nginx Plus or Lua (OpenResty); config is a separate DSL; OTel via module; harder to unit-test |
| Envoy | Excellent L7 features, xDS, native OTel | Verbose YAML; JWT/ratelimit filters need extra services (global rate limit); heavy for one-command local stack; new skill for the team |
| Ocelot | .NET, simple JSON config | Slower, smaller maintenance momentum; weaker WebSocket and HTTP/2 story compared with YARP |
| Kong (OSS) | Rich plugin ecosystem (rate limit, JWT, CORS) | Extra runtime (Lua/Nginx) and DB or declarative mode; plugins outside the team's stack; heavier container |
| No gateway (nginx proxy in the SPA container only) | Simplest; what the core mode does anyway | Does not meet B-02; edge concerns duplicated in each service |

## Decision outcome
**Chosen: YARP** in a dedicated `gateway` service (compose profile `gateway`/`full`; ECS service behind the ALB in the cloud). It wins on drivers 1, 2, 3 and 5 at a negligible footprint.

Edge responsibilities:

| Concern | Design |
|---------|--------|
| Routing | `/api/prices/**` -> pricing-api; `/api/analytics/**` -> analytics-api (M6); `/api/loyalty/**` -> loyalty-api (M7); remaining `/api/**` and `/hubs/**` (WebSocket) -> booking-api; `/**` -> frontend. Explicit allow-list: `/internal/**`, `/.well-known/**`, `/health/*` detail, `/metrics`, `/swagger` are never routed. Destinations come from `ReverseProxy__Clusters__*` env vars, which are the same DNS names in compose and ECS Service Connect. The gateway is **north-south only**: east-west calls (booking -> pricing, notification -> booking) go direct. |
| CORS | Normal traffic is same-origin, so no CORS is needed. There is an allow-list for dev origins only (`Cors__AllowedOrigins`, e.g. Vite `:5173`); there is no wildcard with credentials. |
| Rate limiting (B-18) | ASP.NET Core `RateLimiter` with the policies, windows and partition keys of [ADR 0016](0016-edge-protection-rate-limiting-and-headers.md) (e.g. availability search 30 req/min per IP, sliding window; `sub` partition when authenticated) -> 429 ProblemDetails + `Retry-After`; `global` policy as a backstop. Client IP from `X-Forwarded-For` only when set by a trusted proxy. booking-api keeps the **same policy names** for core mode (defence in depth). AWS WAF rate rule in the cloud. Limits are configurable so load tests can raise them (F-63). |
| Auth pre-check | Validate JWT signature/expiry on protected routes and reject early with 401. **Authorisation** (roles, ownership, IDOR) stays in the services (F-11, F-45). The token is forwarded unchanged. Key material per [ADR 0014](0014-identity-and-access.md): the gateway arrives in M5 together with ES256 signing, so it validates against booking-api's internal JWKS endpoint (`Jwt__JwksUrl`) and holds **no signing secret**. |
| Correlation ID | Accept a valid inbound `X-Correlation-ID` (`^[A-Za-z0-9-]{1,64}$`) or generate a UUID v7; set it on the upstream request, the response, the Serilog `LogContext` and the span/baggage (see deployment section 7.2). Inbound `traceparent` from the internet is **not** trusted: the gateway starts a new root trace ([ADR 0012](0012-observability-opentelemetry.md) section 2). |
| Resilience | Per-route `ActivityTimeout` 10 s; **no retries at the edge**; passive health (eject failing destination) and active health (`/health/ready`). |
| Headers | Strip hop-by-hop headers, inbound `X-Forwarded-*` and any client-supplied identity headers (`X-User-*`, `X-Role`) - services derive identity only from the validated JWT (ADR 0014, T-07); add the security headers, CSP and request limits of [ADR 0016](0016-edge-protection-rate-limiting-and-headers.md) (HSTS in cloud only). |
| Observability | OpenTelemetry ASP.NET Core + HttpClient instrumentation (covers the proxied hop), logs via Serilog (stdout JSON + `Serilog.Sinks.OpenTelemetry`, D-18), exported to the collector like every service ([ADR 0012](0012-observability-opentelemetry.md)); gateway span wraps upstream span (overhead budget p95 < 10 ms). Optional M6 stretch, off by default: route `/otlp/v1/logs` (POST only) to `otel-collector:4318` for browser web-vitals/error logs, with a `browser-telemetry` rate limit and an 8 KB body limit; same origin, so CSP is unchanged. |

## Consequences
- **Positive:** one origin for the SPA; edge policy in one place and covered by integration tests; the same image runs locally and on ECS; WebSockets work end to end.
- **Negative:** one more hop (about 1-3 ms locally) and one more deployable to patch. Rate-limit counters are per gateway instance (in-memory). With 2+ instances the effective limit is N x the configured value, which is acceptable for B-18. A Redis-backed limiter or the WAF is the upgrade path.
- **Neutral:** core mode (no gateway) keeps working because booking-api has its own correlation and rate-limit middleware. Service-to-service calls (booking -> pricing, notification -> booking) do **not** go through the gateway (deployment view Q4, ruled by the Architecture Lead at consolidation).

## Implementation notes (F-50, 2026-12-07)
- `src/Gateway` (YARP 2.3) in compose profiles `gateway` / `full`; `deploy/full.env` switches full mode on and sends the SPA nginx's `/api` through the gateway too, so ports 3000 and 8080 get the same edge policy.
- Routes: `POST /api/auth/token` and `GET /api/rooms/availability` anonymous with their ADR 0016 policies; every other `/api/**` needs a valid token; `GET|HEAD /**` to the frontend. `/internal`, `/.well-known`, `/health/*` (except the gateway's own `/health/live`), `/metrics` and `/swagger` answer 404. `/hubs/**` is added with F-66.
- Token pre-check: ES256 only, `iss` / `aud` / lifetime, keys from `Jwt__JwksUrl` cached for an hour and refetched when a token names an unknown key id, at most once per `Jwt__KeyRefreshSeconds` (30 s), so forged key ids cannot flood booking-api. A failed fetch keeps the old keys and the request gets 401.
- The gateway joins only the `edge` network, at a fixed address that booking-api trusts as a proxy (`ForwardedHeaders__KnownProxies__1`); the client address it decided on replaces any inbound `X-Forwarded-For`. It trusts the frontend's nginx the same way.
- Security headers are set only where the upstream did not, so nginx's CSP with the style nonce (D-14) reaches the browser unchanged; API answers and gateway errors get `default-src 'none'`. `Server` is removed.
- Path agreement with nginx (security review): paths with encoded `/` or `\` or empty segments are refused (400) before routing; nginx forwards the normalised `/api/` path and adds `X-Edge-Hop`, and the gateway answers 508 when such a request would go back to the frontend. The rate limiter runs before authorization, so requests rejected with 401 count against the limits.
- The JWKS is filtered to `EC` / `P-256` / `sig` / `ES256` keys. Remaining gaps (direct API port on loopback, JWKS over internal HTTP, per-process ephemeral key) are RR-18, accepted by Anton 2026-12-07.
- Deferred: OpenTelemetry export (F-64; correlation ids and JSON logs are in), Redis-backed limits (RR-10), ALB/WAF (cloud).

## Links
- [Deployment view](../deployment.md) sections 2.8, 5, 7.2
- [ADR 0011](0011-deployment-topology-and-cloud-target.md) topology, [ADR 0012](0012-observability-opentelemetry.md) observability, [ADR 0014](0014-identity-and-access.md) identity, [ADR 0016](0016-edge-protection-rate-limiting-and-headers.md) edge protection, [ADR 0008](0008-pricing-integration.md) pricing call path
- YARP docs: https://learn.microsoft.com/aspnet/core/fundamentals/servers/yarp/yarp-overview

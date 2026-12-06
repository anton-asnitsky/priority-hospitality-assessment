# ADR-0010: API gateway with YARP

- **Status:** Proposed - awaiting gate G2
- **Date:** 2026-12-06
- **Deciders:** arch-architecture-lead, arch-cloud-architect (author), arch-security-architect, devops-tech-leader; approval: Anton (human)
- **Traces:** B-02, B-13, B-18, B-05, B-16 - F-46, F-50, F-42, F-45, F-66 - [deployment view](../deployment.md)

## Context
The platform grows from one Booking service (M0-M3) to several services in M5: booking-api, pricing-api, a SignalR hub and the read side inside booking. The SPA should see **one origin**, and edge concerns should be handled once rather than in every service. Those concerns are routing, CORS, rate limiting on availability search (B-18), a cheap authentication pre-check, correlation ID handling (B-05) and WebSocket pass-through (B-13). The gateway is a bonus (B-02), so the mandatory stack must work without it.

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
| Routing | `/api/prices/**` -> pricing-api; `/api/**` and `/hubs/**` (WebSocket) -> booking-api; `/**` -> frontend. Destinations come from `ReverseProxy__Clusters__*` env vars, which are the same DNS names in compose and ECS Service Connect. |
| CORS | Normal traffic is same-origin, so no CORS is needed. There is an allow-list for dev origins only (`Cors__AllowedOrigins`, e.g. Vite `:5173`); there is no wildcard with credentials. |
| Rate limiting (B-18) | ASP.NET Core `RateLimiter`, partitioned by client IP (from `X-Forwarded-For`, trusted only from configured proxies): availability search 30 req/min/IP fixed window -> 429 ProblemDetails + `Retry-After`; global token bucket as a backstop. booking-api keeps the **same policy** for core mode (defence in depth). AWS WAF rate rule in the cloud. Limits are configurable so load tests can raise them (F-63). |
| Auth pre-check | Validate JWT signature/expiry on protected routes and reject early with 401. **Authorisation** (roles, ownership, IDOR) stays in the services (F-11, F-45). The token is forwarded unchanged. Key material per ADR-0014..0016. |
| Correlation ID | Accept a valid inbound `X-Correlation-ID` (`^[A-Za-z0-9-]{1,64}$`) or generate a UUID v7; set it on the upstream request, the response, the log scope and the span/baggage (see deployment section 7.2). |
| Resilience | Per-route `ActivityTimeout` 10 s; **no retries at the edge**; passive health (eject failing destination) and active health (`/health/ready`). |
| Headers | Strip hop-by-hop and inbound `X-Forwarded-*` from untrusted clients; add security headers (HSTS in cloud, `X-Content-Type-Options`) per the security architect. |
| Observability | OTel ASP.NET Core + YARP instrumentation; gateway span wraps upstream span (overhead budget p95 < 10 ms). |

## Consequences
- **Positive:** one origin for the SPA; edge policy in one place and covered by integration tests; the same image runs locally and on ECS; WebSockets work end to end.
- **Negative:** one more hop (about 1-3 ms locally) and one more deployable to patch. Rate-limit counters are per gateway instance (in-memory). With 2+ instances the effective limit is N x the configured value, which is acceptable for B-18. A Redis-backed limiter or the WAF is the upgrade path.
- **Neutral:** core mode (no gateway) keeps working because booking-api has its own correlation and rate-limit middleware. Service-to-service calls (booking -> pricing) do **not** go through the gateway (open question Q4 in the deployment view).

## Links
- [Deployment view](../deployment.md) sections 2.8, 5, 7.2
- ADR-0011 topology, ADR-0012 observability, ADR-0014..0016 security
- YARP docs: https://learn.microsoft.com/aspnet/core/fundamentals/servers/yarp/yarp-overview

# OWASP ASVS L2 and API Security Top 10 mapping

> **Owner:** `arch-security-architect` - **Implemented / verified by:** `security-tech-leader`, `security-engineer`, `dev-qa-engineer`
> **Issue:** F-32 - **Status:** Proposed - awaiting gate **G2** - **Date:** 2026-12-06
> **Baselines:** OWASP **ASVS 5.0.0** (May 2025, current stable), target **Level 2**; OWASP **API Security Top 10 - 2023**.
> **Related:** [threat model](threat-model.md) (T-xx), ADRs [0014](../architecture/adr/0014-identity-and-access.md), [0015](../architecture/adr/0015-gdpr-erasure-with-event-sourcing.md), [0016](../architecture/adr/0016-edge-protection-rate-limiting-and-headers.md)

Mapping is at **chapter level**. Individual requirement ids (`v5.0.0-x.y.z`) are
cited in the test name or CI job when the security engineer implements the
control, so this table stays stable while tests evolve.

Verification legend: **UT** unit test - **IT** API integration test on
Testcontainers PostgreSQL (F-44) - **E2E** Playwright - **CI** pipeline gate (F-43) - **CR** code/config review checklist.

## 1. ASVS 5.0.0 Level 2
| Chapter | Key L2 controls for this system | Owning feature | Verification | Threats |
|---------|---------------------------------|----------------|--------------|---------|
| V1 Encoding and Sanitization | EF Core parameterised queries only; React output encoding; i18next escaping; HTML-encoded email templates; JSON log formatter | F-17, F-20, F-52, F-42 | CI: CodeQL + analyzer ban on interpolated `FromSqlRaw`; UT: email template encodes `<script>` in name; ESLint `no-danger` | T-16, T-27, T-41, T-44 |
| V2 Validation and Business Logic | FluentValidation at API edge mirrored by Zod; date rules (`checkOut > checkIn`, <= 30 nights, not in past); no double booking (exclusion constraint); max active bookings per guest; business-flow rate limits | F-12, F-13, F-17, F-46 | IT: 400 field errors; IT: parallel create -> exactly one 201, one 409; IT: 6th active booking -> 409/422 | T-13, T-14 |
| V3 Web Frontend Security | CSP, `frame-ancestors 'none'`, `nosniff`, Referrer-Policy, COOP/CORP; no tokens in web storage; service-worker scope and caching rules | F-50, F-20, F-67 | IT: header assertions on gateway responses; E2E: no token in `localStorage`/`sessionStorage`/IndexedDB after login; E2E: zero `securitypolicyviolation` events on the three pages (Ant Design zero-runtime CSS, ADR 0009) | T-27, T-28, T-29 |
| V4 API and Web Service | Correct verbs/status codes; explicit request/response DTOs; CORS allow-list; request size and JSON depth limits; SignalR origin check | F-17, F-31, F-50, F-66 | IT: 413 on oversized body; IT: disallowed origin gets no CORS headers; OpenAPI lint in CI | T-09, T-13, T-25 |
| V5 File Handling | Only file output is GDPR export (generated JSON, `Content-Disposition: attachment`, no user-supplied file names); no uploads | F-62 | IT: export headers + `no-store` | T-18 |
| V6 Authentication | Demo users with PBKDF2 hashes; generic 401; constant-work verification; login rate limit | F-11, F-46 | IT: wrong user and wrong password give identical bodies; IT: 6th login/min -> 429 | T-04, T-05 |
| V7 Session Management | Stateless JWT, 30-min absolute lifetime, in-memory storage, logout clears client state; SignalR closes on expiry; optional subject deny-list after erasure | F-11, F-66, F-62 | IT: expired token -> 401; IT: hub disconnects after expiry; E2E: logout wipes offline cache | T-02, T-26 |
| V8 Authorization | Deny-by-default fallback policy; role policies (Guest/Staff/Admin); resource-ownership checks in the application layer; hotel scoping for Staff | F-45, F-11, F-72 | IT: authorisation matrix test enumerates **every** route x role; IT: other-guest access -> 403 on each endpoint | T-11, T-12, T-19, T-23 |
| V9 Self-contained Tokens | Pinned algorithms; validate `iss`, `aud`, `exp`, `nbf`, signature; claims allow-list; key from config; ES256 + JWKS from M5 | F-11, F-50 | UT/IT: `alg=none`, wrong `aud`, wrong `iss`, tampered payload, HS-signed token after ES256 switch -> 401 | T-01 |
| V10 OAuth and OIDC | **Mostly N/A** (mock issuer, A-05); client-credentials tokens for service-to-service in cloud option | F-11, F-53 | CR when a real IdP is introduced | T-21 |
| V11 Cryptography | No custom crypto; platform PBKDF2; signing key >= 256 bit; random UUIDv7 / CSPRNG ids | F-11, F-10 | UT: startup rejects short/dev key outside Development | T-49 |
| V12 Secure Communication | Cloud: TLS 1.2+ at edge, HSTS, TLS to PostgreSQL/Redis/AMQP/SMTP. Local: HTTP on loopback (**RR-03**) | F-50, F-40 | CR of compose port bindings (`127.0.0.1`); cloud IaC review | T-03 |
| V13 Configuration | Secrets via env vars, `.env.example` only (incl. empty `DD_API_KEY` / `DD_APP_KEY` placeholders); Datadog key passed only to the collector and only via the opt-in overlay; Swagger and dev exception page Development-only; management UIs and the OTLP receiver not routed or published; least-privilege DB and broker accounts; non-root images | F-03, F-40, F-43, F-52, F-64 | CI: gitleaks, Trivy config scan, `otelcol validate` of the config fragments; IT: `/swagger` 404 in Production profile; CR: compose overlay gives `DD_*` to no other service | T-08, T-31, T-38, T-45, T-49, T-54 |
| V14 Data Protection | PII inventory and classification; `no-store` on PII responses; minimal offline data; PII-free events; GDPR export / erasure; retention periods incl. telemetry files (14 days) and CI artifacts; IPs / user agents dropped before third-party export | F-62, F-54, F-67, F-70, F-64 | IT: export contains all guest data; IT: after erasure no PII in `Guests`, read models, export; IT: event store scan finds no email/phone; CR: collector file rotation `max_days: 14`, artifact `retention-days: 14`, Datadog egress processor | T-18, T-28, T-33, T-40, T-53, T-54 |
| V15 Secure Coding and Architecture | Threat model maintained per ADR; dependency pinning; SBOM; SHA-pinned actions; layered architecture keeps authz in application layer | F-32, F-43 | CI: dependency-review, Dependabot, SBOM + provenance attestation | T-46, T-47, T-48 |
| V16 Security Logging and Error Handling | Security events logged (login success/failure, 401/403, 429, erasure, role-restricted actions) via `ILogger` -> OpenTelemetry with `sub` + `correlation.id`; no PII/tokens in logs (classification + redactor, collector redaction); ProblemDetails without internals | F-42, F-17, F-18, F-64 | UT: redactor erases email/phone/token in `[LoggerMessage]` output; CI: telemetry-file scan finds no email/phone/JWT/demo-name patterns; IT: 500 body has `traceId` and no stack trace | T-17, T-43, T-44, T-53 |
| V17 WebRTC | **N/A** (no WebRTC) | - | - | - |

## 2. OWASP API Security Top 10 - 2023
| Risk | Where it applies | Control | Owning feature | Verification |
|------|------------------|---------|----------------|--------------|
| API1 Broken Object Level Authorization | `/api/bookings/{id}`, `/api/guests/{id}/bookings`, `/export`, `DELETE /api/guests/{id}`, preferences, loyalty, hub groups | Ownership check in every application handler; UUIDv7 ids; server-side hub groups | F-11, F-45, F-62, F-66 | IT: other-guest -> 403 per endpoint; IT: hub delivers no foreign events |
| API2 Broken Authentication | `/api/auth/token`, JWT validation in every service, SignalR | Pinned algs, full claim validation, login rate limit, generic errors | F-11, F-46 | IT: forged/expired tokens -> 401; 429 on brute force |
| API3 Broken Object Property Level Authorization | Booking create/update bodies; guest DTOs | Request allow-lists (no `guestId`/`status`/`totalAmount` from Guest); role-specific response DTOs (dietary data hidden from non-authorised roles) | F-13, F-14, F-70 | IT: extra properties ignored/rejected; response snapshot tests |
| API4 Unrestricted Resource Consumption | Availability, pricing quote, login, export, SignalR | Rate limits (ADR 0016), body/header limits, `pageSize <= 100`, stay <= 30 nights, hub connection cap | F-46, F-50, F-53, F-66 | IT: 429 + `Retry-After`; k6 scenario (F-63) |
| API5 Broken Function Level Authorization | Staff/Admin endpoints (audit, analytics, on-behalf booking, erasure of others) | Deny-by-default + named policies; route x role matrix test | F-45, F-68 | IT: matrix test fails on any un-policied route |
| API6 Unrestricted Access to Sensitive Business Flows | Booking creation (inventory hoarding), login | Max active bookings per guest, per-user mutation limit, audit + staff cancel | F-13, F-46 | IT: cap enforced; monitoring alert on booking rate (F-64) |
| API7 Server Side Request Forgery | booking-api -> pricing-api | Upstream URL from configuration only, never from request input | F-53 | CR; IT: no endpoint accepts a URL |
| API8 Security Misconfiguration | Gateway, containers, CORS, headers, Swagger, management UIs | Security headers, strict CORS, Development-only tooling, non-root images, Trivy config scan | F-40, F-43, F-50 | IT: header and CORS assertions; CI: Trivy |
| API9 Improper Inventory Management | Multiple services and versions behind the gateway | Single OpenAPI per service in `docs/api/`, gateway route allow-list, no undocumented routes, versioned paths | F-31, F-50 | CI: routes in gateway config == OpenAPI paths |
| API10 Unsafe Consumption of APIs | booking-api consuming pricing-api; worker consuming RabbitMQ | Schema + bounds validation, timeouts, fallback to $100 (A-02), idempotent consumer, DLQ | F-53, F-52 | IT: malformed / out-of-bounds quote -> fallback; UT: invalid message -> DLQ |

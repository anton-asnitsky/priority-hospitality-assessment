# Threat model (system level, STRIDE)

> **Owner:** `arch-security-architect` - **Reviewed by:** `arch-architecture-lead`, `security-tech-leader`
> **AI-DLC:** Inception 2.3 Requirements Analysis (security requirements), 2.8 Contract Design; Construction 3.2/3.3 NFR
> **Issue:** F-32 - **Status:** Proposed - awaiting gate **G2** - **Date:** 2026-12-06
> **Related:** [ADR 0014 Identity & access](../architecture/adr/0014-identity-and-access.md) -
> [ADR 0015 GDPR erasure with event sourcing](../architecture/adr/0015-gdpr-erasure-with-event-sourcing.md) -
> [ADR 0016 Edge protection](../architecture/adr/0016-edge-protection-rate-limiting-and-headers.md) -
> [ASVS / API Top 10 mapping](asvs-mapping.md)

**Maintenance rule:** this file is updated in the same PR as any ADR that adds a
service, data store, channel or external dependency. A threat is closed only by a
control that has a named verification (test, CI gate or review) in
[`asvs-mapping.md`](asvs-mapping.md).

## 1. Scope and assumptions
| In scope | Out of scope |
|----------|--------------|
| Full target topology incl. all bonuses (B-01..B-25): React SPA/PWA, YARP gateway, booking-api (REST, `/api/auth/token`, SignalR hub, outbox), pricing-api, notification-worker, PostgreSQL, Redis, RabbitMQ, Mailpit, OpenTelemetry, GitHub Actions -> GHCR | Payments, real IdP, real email delivery, cloud hosting (described as an option only), physical / host OS security, developer workstation compromise |

Assumptions: A-05 mock JWT with hard-coded demo users is a **fixed** constraint;
deployment target is local `docker compose`; the repository is public; demo data only (no real guest data ever).

## 2. Assets
| Asset | Why it matters | Impact if compromised |
|-------|----------------|-----------------------|
| Guest PII (profile, contact, preferences) | GDPR, trust | Privacy breach, regulatory exposure |
| Booking inventory & integrity | Core business: never double-booked (vision principle 1) | Lost revenue, overbooking, hoarding |
| Audit trail / event store | Accountability, replay (R-14, B-21) | Repudiation, undetected fraud |
| Access tokens & signing key | Root of all authorisation | Full impersonation incl. Admin |
| Service credentials (DB, Redis, RabbitMQ, SMTP) | Lateral movement | Data theft, message spoofing |
| Build pipeline & images (GHCR) | Everything runs from these | Supply-chain compromise of every install |
| Availability, pricing | Public, but must be correct | Wrong prices, scraping, DoS |

## 3. PII inventory and classification
Classification levels: **Public** - **Internal** - **Confidential** (personal data) - **Restricted** (special-category data or secrets).

| Data | Where it lives | Class | Lawful basis / purpose | Retention | Logging rule |
|------|----------------|-------|------------------------|-----------|--------------|
| `Guests.FirstName, LastName, Email, Phone` (R-12) | PostgreSQL `Guests` only (ADR 0015) | Confidential | Contract (booking) | Until erasure / account deletion | Never logged; masked if destructured |
| Booking facts (dates, room, status, amount) | `Bookings`, event store, read models | Confidential (reveals whereabouts) | Contract; legal obligation (accounting) | 7 years, configurable (ADR 0015) | IDs only |
| Dietary restrictions (F-70) | `GuestPreferences` | **Restricted** (may reveal health / religion, GDPR Art. 9) | Explicit consent | Until withdrawn / erasure | Never logged, never in events or cache |
| Loyalty points & tier (F-71) | Loyalty ledger | Confidential | Contract | With account | IDs and amounts only |
| `AuditLog.UserId`, event metadata `actorId` | `AuditLog`, event store | Internal (pseudonymous) | Legitimate interest / legal obligation | 7 years, configurable | Allowed |
| IP address, user agent | Rate-limiter state, gateway logs | Confidential | Legitimate interest (security) | Limiter: window length; logs: 14 days | Allowed in security logs only |
| Email + first name in integration events | RabbitMQ queues / DLQ | Confidential (transient) | Contract (confirmation email) | Message TTL; DLQ 7 days | Never logged |
| Sent emails | Mailpit (dev only) | Confidential | Contract | Dev container lifetime | n/a |
| Offline copies of last-viewed bookings (F-67) | Browser IndexedDB / Cache Storage | Confidential | Contract (offline UX) | 7 days, cleared on logout | n/a |
| Access token (JWT) | SPA memory; `Authorization` header; SignalR query string | Restricted (credential) | - | 30 min lifetime | Never logged; `access_token` redacted |
| Demo user passwords | Config, PBKDF2 hashes | Internal (public by design, A-05) | - | - | Never logged |
| Signing key, DB / Redis / RabbitMQ / SMTP credentials | Env vars from `.env` (never committed) | Restricted (secret) | - | Rotated per environment | Never logged |
| Rooms, rates, availability | DB, Redis | Public | - | - | Allowed |
| Analytics aggregates (F-68) | Read models | Internal | Legitimate interest | 7 years | Allowed (no PII by construction) |

## 4. Data-flow diagram and trust boundaries
```mermaid
flowchart LR
  subgraph TB0["TB0 - User device (untrusted)"]
    U(["Guest / Staff / Admin"])
    SPA["React SPA + service worker"]
    BS[("Browser storage<br/>Cache Storage, IndexedDB")]
  end
  ATK(["Anonymous internet client"])
  subgraph TB1["TB1 - Edge"]
    GW["YARP gateway<br/>TLS in cloud, rate limits,<br/>headers, JWT pre-check"]
  end
  subgraph TB2["TB2 - Internal service network"]
    BA["booking-api<br/>REST, /api/auth/token,<br/>SignalR hub, outbox"]
    PA["pricing-api"]
    NW["notification-worker"]
    OT["OTel collector + dashboard"]
  end
  subgraph TB3["TB3 - Data network"]
    PG[("PostgreSQL<br/>Guests, Bookings, Rooms,<br/>AuditLog, EventStore,<br/>Outbox, read models")]
    RD[("Redis<br/>availability cache")]
    MQ[("RabbitMQ")]
  end
  subgraph TB4["TB4 - Mail (mock external)"]
    SMTP[("Mailpit SMTP")]
  end
  subgraph TB5["TB5 - Supply chain"]
    GH["GitHub Actions"]
    GHCR[("GHCR images")]
  end
  U --> SPA
  SPA <-- "DF0 offline data" --> BS
  SPA -- "DF1 REST + Bearer JWT" --> GW
  SPA -- "DF2 SignalR WS + access_token" --> GW
  ATK -- "DF3 HTTP(S)" --> GW
  GW -- "DF4 HTTP, JWT forwarded" --> BA
  GW -- "DF5 HTTP" --> PA
  BA -- "DF6 quote, service identity" --> PA
  BA -- "DF7 SQL via EF Core" --> PG
  BA -- "DF8 cache get/set" --> RD
  BA -- "DF9 publish via outbox" --> MQ
  MQ -- "DF10 consume" --> NW
  NW -- "DF11 SMTP" --> SMTP
  BA -. "DF12 OTLP" .-> OT
  PA -. "DF12 OTLP" .-> OT
  NW -. "DF12 OTLP" .-> OT
  GW -. "DF12 OTLP" .-> OT
  GH -- "DF13 push on v* tag" --> GHCR
  GHCR -. "DF14 image pull" .-> GW
  GHCR -. "DF14 image pull" .-> BA
```

| Boundary | Crossing | Primary controls |
|----------|----------|------------------|
| TB0 -> TB1 | Untrusted device / internet to edge | TLS (cloud), JWT, rate limits, size limits, security headers, CORS (ADR 0016) |
| TB1 -> TB2 | Edge to services | Services re-validate JWT and enforce roles + ownership (no trust in gateway-injected identity, ADR 0014) |
| TB2 -> TB3 | Services to stores | Per-service credentials, least-privilege DB roles and broker permissions, stores not published to host |
| TB2 -> TB4 | Worker to mail | Templated, encoded content; dev-only Mailpit |
| TB5 -> runtime | Build to deploy | Pinned actions, scanners, SBOM + provenance, digest-pinned base images |

## 5. Threats
STRIDE: **S**poofing, **T**ampering, **R**epudiation, **I**nformation disclosure,
**D**enial of service, **E**levation of privilege. Residual: rating after
mitigation; `RR-xx` = listed in section 6 for acceptance.

### 5.1 Edge and identity (DF1-DF4, gateway, `/api/auth/token`)
| ID | Element | STRIDE | Threat | Mitigation | Owner | Residual |
|----|---------|--------|--------|------------|-------|----------|
| T-01 | DF1/DF4 | S | Forged JWT: `alg=none`, HS/RS algorithm confusion, wrong `iss`/`aud`, expired token | Pinned `ValidAlgorithms`; validate signature, `iss`, `aud`, `exp`, `nbf`; `RequireExpirationTime`; 30 s skew; **every service re-validates** (gateway check is coarse only) | F-11, F-50 | Low |
| T-02 | DF1 | S, I | **Token replay** after theft (XSS, shared screen, logs) | Token held in memory only (no `localStorage`/`sessionStorage`); strict CSP; 30-min lifetime; `aud` bound; `jti` + optional Redis deny-list (logout, erasure); never in URLs except hub | F-11, F-20 | Medium -> RR-05 |
| T-03 | DF1-DF2 | I | Token and PII sniffed in transit | TLS + HSTS at edge in cloud; locally loopback only | F-50 | High locally -> RR-03 |
| T-04 | `/api/auth/token` | S | Brute force / credential stuffing on demo users | 5 req/min per IP and per username; PBKDF2 password hashes; generic 401 | F-11, F-46 | Medium -> RR-01 |
| T-05 | `/api/auth/token` | I | **User enumeration** via error text or timing | Identical 401 ProblemDetails; hash verification against a dummy hash for unknown users (constant work) | F-11 | Low |
| T-06 | Gateway | S | Client IP spoofed via `X-Forwarded-For` to dodge rate limits | Gateway overwrites forwarding headers; services trust `ForwardedHeaders` only from the gateway (`KnownProxies`) | F-50, F-46 | Low |
| T-07 | Gateway | E | Identity headers (`X-User-Id`, `X-Role`) injected by a client and trusted downstream | Gateway strips inbound `X-User-*`; services derive identity **only** from the validated JWT | F-50 | Low |
| T-08 | Gateway | E, I | Internal surfaces reachable (Swagger, `/health/ready` detail, `/metrics`, RabbitMQ / Mailpit / OTel UIs) | Route allow-list; Swagger Development-only; health detail internal; management UIs bound to `127.0.0.1`, never routed | F-50, F-40, F-41 | Low |
| T-09 | Gateway | D | Floods on availability search, login, mutations; slowloris; large bodies | Rate-limit policies, body/header limits, Kestrel timeouts (ADR 0016) | F-46, F-50 | Medium -> RR-10 |
| T-10 | Identity | R | Shared public demo accounts make actions non-attributable to a person | AuditLog/events record `sub`, role, correlation id; documented limitation | F-18, F-54 | Accepted -> RR-01 |

### 5.2 booking-api (REST, business flows)
| ID | Element | STRIDE | Threat | Mitigation | Owner | Residual |
|----|---------|--------|--------|------------|-------|----------|
| T-11 | `/api/bookings/{id}`, `/api/guests/{id}/*` | E | **BOLA / IDOR**: guest changes an id to read, edit, cancel, export or erase another guest's data | Resource-based authorisation in the **application layer** (owner, or Staff/Admin) for every handler; non-sequential UUIDv7 ids; one negative integration test per endpoint | F-11, F-45, F-14, F-16, F-62 | Low |
| T-12 | Role-restricted endpoints | E | **BFLA**: guest calls staff/admin functions (on-behalf booking, audit log, analytics, others' erasure) | Deny-by-default fallback policy; named policies per endpoint; test that enumerates every route against the authorisation matrix (ADR 0014) | F-45, F-68 | Low |
| T-13 | `POST/PUT /api/bookings` | T | **Mass assignment / BOPLA**: client sets `guestId`, `status`, `totalAmount` | Request records allow-list fields; `guestId` from token for Guest role; amount computed server-side; explicit response DTOs (no entity serialisation) | F-13, F-14 | Low |
| T-14 | `POST /api/bookings` | D, T | **Double-booking abuse**: race to double-book; scripted **inventory hoarding** of all rooms | PostgreSQL exclusion constraint + transaction (409); max 5 active future bookings per guest; max 30 nights; 10 mutations/min per user; staff cancel; audit | F-13, F-10, F-46 | Medium (demo accounts shared) |
| T-15 | `GET /api/rooms/availability` | I, D | **Enumeration / scraping** of occupancy (anonymous endpoint) | Data is public by design; no guest data in response; rate limit; cache | F-12, F-46, F-51 | Low |
| T-16 | All inputs | T | SQL / command injection | EF Core parameterised queries only; analyzer bans interpolated `FromSqlRaw`; FluentValidation at edge | F-17 | Low |
| T-17 | Error handling | I | Stack traces, SQL, internal hosts leaked | RFC 7807 ProblemDetails with `traceId` only; developer exception page Development-only | F-17 | Low |
| T-18 | `GET /api/guests/{id}/export` | I | Bulk exfiltration via export | Self or Admin only; 3 req/hour; audited; `Cache-Control: no-store` | F-62 | Low |
| T-19 | Multi-property (F-72) | E | Cross-hotel BOLA: Staff of hotel A reads hotel B | `hotel_ids` claim for Staff; EF global query filter on `HotelId` + handler check | F-72 | Low |
| T-20 | Preferences (F-70) | I | Special-category dietary data exposed | Self + Staff of the booking's hotel only; excluded from events, cache, logs, exports to staff | F-70 | Medium (plaintext at rest locally) |
| T-21 | DF6 booking -> pricing | S, T | Spoofed or manipulated quote (rogue container, internal MITM) | Internal network only; service token `aud=pricing-api` or mTLS in cloud; booking validates quote (schema, bounds, currency), timeout + fallback to $100 (A-02) | F-53 | Medium -> RR-09 |
| T-22 | pricing-api | D | Expensive occupancy calculation abused | Rate limit, short-TTL quote cache | F-53, F-46 | Low |

### 5.3 Real-time and client (SignalR, SPA, PWA)
| ID | Element | STRIDE | Threat | Mitigation | Owner | Residual |
|----|---------|--------|--------|------------|-------|----------|
| T-23 | SignalR hub | E, I | **Hub authz bypass**: client joins another guest's group and receives their updates | `[Authorize]` hub; groups assigned **server-side** from claims on connect (`guest:{id}`, `staff:{hotelId}`); no client method takes a target id; payload minimal (`bookingId`, `status`, `version`), client re-fetches over REST | F-66 | Low |
| T-24 | DF2 | I | `access_token` query string written to gateway / Kestrel / OTel logs | Query token accepted only on `/hubs/*`; `access_token` redacted in all request logs and span `url.query` | F-66, F-42, F-64 | Low -> RR-08 |
| T-25 | SignalR hub | S | Cross-site WebSocket hijacking | Bearer token (no cookies) required; Origin allow-list on negotiate | F-66 | Low |
| T-26 | SignalR hub | E, D | Connection outlives token expiry / erasure; connection exhaustion | `CloseOnAuthenticationExpiration = true`; max 5 connections per user; 32 KB max message | F-66 | Low |
| T-27 | SPA | T, E | XSS (e.g. stored via guest name) leading to token theft | React escaping; ESLint bans `dangerouslySetInnerHTML`; i18next `escapeValue`; CSP without `unsafe-inline` scripts | F-20, F-60 | Low |
| T-28 | DF0 browser storage | I | **PWA offline data at rest** readable on a shared device or after logout | Cache app shell + last 5 viewed bookings with minimal fields (no email/phone); keyed per user; wiped on logout / user switch; 7-day TTL; token never persisted; `/api` responses `no-store` except an explicit allow-list | F-67 | Medium -> RR-07 |
| T-29 | Service worker | T | Stale or hijacked service worker persists | Same-origin SW served `no-cache`; CSP `worker-src 'self'`; update on navigation; kill-switch release procedure | F-67 | Low |
| T-30 | Offline queue | T | Replay of queued mutations later | Mutations disabled offline (F-67 AC) | F-67 | Low |

### 5.4 Data stores and messaging
| ID | Element | STRIDE | Threat | Mitigation | Owner | Residual |
|----|---------|--------|--------|------------|-------|----------|
| T-31 | PostgreSQL | E | Runtime uses owner/superuser; compromise allows DDL / drop | Separate roles: `migrator` (DDL, CI/startup only) and `booking_app` (DML on own tables) | F-10, F-03 | Low |
| T-32 | EventStore, AuditLog | T, R | Audit events altered or deleted | `REVOKE UPDATE, DELETE` from `booking_app` + trigger rejecting them; optional per-stream hash chain (`prev_hash`) | F-54, F-18 | Low (DB owner can still tamper) |
| T-33 | Event store | I | **GDPR erasure vs append-only store** | PII-free events; PII only in mutable `Guests` (ADR 0015) | F-54, F-62 | Low -> RR-11 |
| T-34 | AuditLog `Changes` | I | PII values captured in change JSON for `Guests` | For PII columns record field names only, never values | F-18 | Low |
| T-35 | PostgreSQL | I | Unencrypted volume; port published to host | No host port (or `127.0.0.1` only); password from `.env`; cloud: encrypted storage, TLS `verify-full` | F-03, F-40 | Medium locally -> RR-04 |
| T-36 | Redis | T | **Cache poisoning**: crafted parameters produce key collisions or wrong data; rogue writer | Keys from validated, canonical params only (`avail:v1:{hotel}:{in}:{out}:{filtersHash}`); never from raw query/headers; only public data cached; TTL <= 60 s; invalidation on booking events; booking writes always decided by DB, never cache; Redis ACL user + password, not published | F-51 | Low |
| T-37 | Redis | D | Stampede or outage | HybridCache stampede protection; fail open to DB behind rate limits | F-51 | Low |
| T-38 | RabbitMQ | S, T | **Message spoofing**: rogue publisher emits `BookingConfirmed` to send phishing mail, or alters events | Per-service broker users: booking-api write-only on `booking.events`, worker read-only on its queue; no `guest/guest`; per-env vhost; not published to host; strict schema validation in consumer; optional HMAC envelope signature (cloud) | F-52 | Medium locally -> RR-09 |
| T-39 | RabbitMQ | R | Lost or duplicated events (no evidence of notification) | Transactional outbox; idempotent consumer (inbox table by message id); correlation id propagated | F-52 | Low |
| T-40 | RabbitMQ | I | PII retained in queues / DLQ | Minimum fields (email, first name); message TTL; DLQ TTL 7 days; erasure purges pending messages for the guest | F-52, F-62 | Low |
| T-41 | notification-worker | T | Email header / HTML injection via guest name | MailKit `MailboxAddress` APIs; HTML-encode template values | F-52 | Low |
| T-42 | Mailpit | I | All emails visible in Mailpit UI | Dev only, UI bound to `127.0.0.1`; cloud: authenticated SMTP with STARTTLS | F-52 | Low (dev) |

### 5.5 Observability and supply chain
| ID | Element | STRIDE | Threat | Mitigation | Owner | Residual |
|----|---------|--------|--------|------------|-------|----------|
| T-43 | Logs, traces | I | **PII / secrets in logs**: email, phone, JWT, passwords, connection strings, SQL parameters | Serilog masking destructuring policy; no request-body logging on auth/guest routes; `Authorization` and `access_token` redaction; OTel attribute filter; `EnableSensitiveDataLogging` never on outside Development | F-42, F-64 | Low |
| T-44 | Logs | T, R | **Log injection** (CRLF, forged entries) via `X-Correlation-ID` or input | JSON formatter escapes; correlation id validated (`^[A-Za-z0-9-]{1,64}$`) else regenerated | F-42 | Low |
| T-45 | OTel dashboard | I | Unauthenticated telemetry UI | Bound to `127.0.0.1`; cloud: behind SSO | F-64 | Low -> RR-13 |
| T-46 | CI (DF13) | T | **Supply chain**: compromised action, typosquatted or malicious package update | Actions pinned by commit SHA; Dependabot; dependency-review; lock files (`npm ci`, NuGet lock files); CodeQL | F-43, F-02 | Medium -> RR-12 |
| T-47 | CI | E | Workflow token abuse (`pull_request_target`, broad `GITHUB_TOKEN`) | Default `permissions: contents: read`; `packages: write` only in the tag release job; no `pull_request_target`; branch protection | F-43 | Low |
| T-48 | GHCR (DF14) | T | Tampered or vulnerable image | Trivy gate (HIGH/CRITICAL); SBOM + build-provenance attestation; base images pinned by digest; non-root, read-only root FS | F-43, F-40 | Low -> RR-12 |
| T-49 | Repository | I | Secrets committed (public repo) | gitleaks in CI; GitHub push protection; `.env.example` only; app refuses to start with the dev signing key outside Development | F-43, F-11 | Low |
| T-50 | `DELETE /api/guests/{id}` | E, R | Unauthorised or untraceable erasure | Self or Admin only; explicit confirmation field; `GuestErased` event (no PII) | F-62 | Low |

## 6. Residual risks requiring Anton's acceptance
Nothing below is silently accepted. Each needs an explicit "accepted" (or a
change request) at gate **G2**; accepted items are copied into
`aidlc/spaces/default/memory/project.md` under *Decided*.

| ID | Residual risk | Why it remains | Compensating controls | Revisit when |
|----|---------------|----------------|-----------------------|--------------|
| RR-01 | **Mock identity provider** (A-05): hard-coded demo users with passwords published in README; no MFA, lockout, reset or lifecycle; public **Admin** demo account | Fixed assumption A-05 | Real JWT validation, policies, ownership checks, login rate limit; banner "demo - never deploy publicly" | Any non-local deployment -> replace with OIDC IdP (ADR 0014 option B/C) |
| RR-02 | **Symmetric dev signing key** (HS256) shared by every validating service until M5; a leaked key mints Admin tokens | Simplest compliant start for a single service | Key >= 256 bit from env; startup refuses dev key outside Development; switch to ES256 + JWKS when a second validator ships (ADR 0014) | M5 (gateway / pricing-api validate tokens) |
| RR-03 | **No TLS locally**: HTTP on localhost and plaintext inside the compose network (tokens, PII, SMTP) | Local-only target; cert management adds friction for reviewers | Ports bound to `127.0.0.1`; demo data only; TLS + HSTS designed for cloud | Any hosted environment |
| RR-04 | **No encryption at rest locally** (Docker volumes for PostgreSQL, RabbitMQ, Redis) | Local-only; demo data | No real PII; volumes on reviewer machine; cloud uses encrypted managed storage | Any hosted environment |
| RR-05 | **Stateless bearer tokens**: a stolen token works until expiry (30 min); page reload forces re-login (in-memory token, no refresh token) | No refresh/rotation infrastructure in a mock issuer | Short lifetime, `aud` binding, CSP, optional `jti`/subject deny-list | Real IdP or BFF pattern |
| RR-06 | **403 (not 404)** for another guest's booking reveals that the id exists (F-14/F-16 acceptance criteria) | Product chose explicit 403 | Non-sequential UUIDv7 ids make discovery impractical; rate limits | Gate G2 - alternative is 404 |
| RR-07 | **PWA offline data at rest** in browser storage is unencrypted and readable on a shared device | Browser storage has no usable at-rest encryption without a user secret | Minimal fields, per-user, wiped on logout, 7-day TTL, no token persisted | F-67 refinement |
| RR-08 | **SignalR `access_token` in query string** (browser WebSocket API cannot set headers) | Platform limitation | Hub-path only, log/trace redaction, 30-min lifetime, TLS in cloud | - |
| RR-09 | **Network-based service trust locally**: no mTLS, no signed messages; a compromised container with broker/DB credentials can call internal APIs or publish events | Local-only; mesh/PKI out of proportion | Per-service least-privilege credentials, internal network, schema validation, quote bounds | Cloud: client-credentials tokens or mTLS + HMAC message signing |
| RR-10 | **Rate limits are per instance and IP-based**: bypassable with many IPs; NAT users share a bucket; no WAF / bot protection | No distributed limiter or WAF locally | Per-user limits for authenticated calls; business caps (max active bookings) | Multi-instance deployment -> Redis-backed limiter + WAF |
| RR-11 | **GDPR erasure is not absolute**: pseudonymous ids stay in event store / AuditLog for the retention period (7 years); already-sent emails, Mailpit, container logs and (cloud) backups are not purged instantly | Append-only audit (B-21) + accounting retention (Art. 17(3)(b)) | PII-free events, anonymised `Guests` row, erased-id tombstone re-applied after restore (ADR 0015) | Legal review before real data |
| RR-12 | **Supply chain**: third-party actions, packages and base images are trusted after scanning; image signatures/provenance not verified at `docker compose pull` | No admission control locally | SHA-pinned actions, lock files, Trivy, SBOM + provenance attestations | Cloud deploy -> verify attestations before deploy |
| RR-13 | **Observability and management UIs unauthenticated locally** (OTel dashboard, RabbitMQ management, Mailpit) | Developer convenience | Bound to `127.0.0.1`, not routed by gateway | Any hosted environment |
| RR-14 | **Dietary preferences (special-category data) stored in plaintext** in PostgreSQL | Column-level encryption adds key management for a demo | Explicit consent, restricted access, excluded from events / logs / cache / staff export | Before real data |

## 7. Security review status of architecture artifacts
| Artifact | Status |
|----------|--------|
| ADR 0014, 0015, 0016 (this role) | Proposed - awaiting G2 |
| ADR 0003-0009 (software architect), ADR 0010-0013 (cloud architect), OpenAPI contract | Security review pending consolidation by `arch-architecture-lead`; review checks: auth policy per operation, ownership rule, PII fields, rate-limit policy, error model |

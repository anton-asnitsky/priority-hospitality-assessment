# Threat model (system level, STRIDE)

> **Owner:** `arch-security-architect` - **Reviewed by:** `arch-architecture-lead`, `security-tech-leader`
> **AI-DLC:** Inception 2.3 Requirements Analysis (security requirements), 2.8 Contract Design; Construction 3.2/3.3 NFR
> **Issue:** F-32 - **Status:** Approved at gate **G2** by Anton, 2026-12-06 (residual risks accepted - section 6) - **Date:** 2026-12-06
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
| Full target topology incl. all bonuses (B-01..B-25): React SPA/PWA, YARP gateway, booking-api (REST, `/api/auth/token`, SignalR hub, outbox, `/internal/*`), pricing-api, notification-worker, analytics-api (M6), loyalty-api (M7), PostgreSQL, Redis, RabbitMQ, Mailpit, OpenTelemetry (Serilog + OTel SDK, collector, telemetry files, optional Datadog export, opt-in local Aspire dashboard viewer - ADR 0012), GitHub Actions -> GHCR; **deployment option B** (local kind cluster, Terragrunt + OpenTofu state, Helm charts, NetworkPolicies - [ADR 0020](../architecture/adr/0020-local-kubernetes-with-terragrunt.md), delivered after M5) | Payments, real IdP, real email delivery, cloud hosting (described as an option only), physical / host OS security, developer workstation compromise |

Assumptions: A-05 mock JWT with hard-coded demo users is a **fixed** constraint;
deployment target is local: `docker compose` (option A, default) or a local kind
cluster provisioned by Terragrunt (option B, human decision D-20, 2026-12-06);
the repository is public; demo data only (no real guest data ever).

## 2. Assets
| Asset | Why it matters | Impact if compromised |
|-------|----------------|-----------------------|
| Guest PII (profile, contact, preferences) | GDPR, trust | Privacy breach, regulatory exposure |
| Booking inventory & integrity | Core business: never double-booked (vision principle 1) | Lost revenue, overbooking, hoarding |
| Audit trail / event store | Accountability, replay (R-14, B-21) | Repudiation, undetected fraud |
| Access tokens & signing key | Root of all authorisation | Full impersonation incl. Admin |
| Service credentials (DB, Redis, RabbitMQ, SMTP) | Lateral movement | Data theft, message spoofing |
| Build pipeline & images (GHCR) | Everything runs from these | Supply-chain compromise of every install |
| Option B: IaC state, kubeconfig, Kubernetes Secrets, charts and providers | State holds generated service credentials; kubeconfig is cluster-admin; charts/providers decide what runs | Credential disclosure; full control of the local cluster; supply-chain compromise of option B |
| Availability, pricing | Public, but must be correct | Wrong prices, scraping, DoS |

## 3. PII inventory and classification
Classification levels: **Public** - **Internal** - **Confidential** (personal data) - **Restricted** (special-category data or secrets).

| Data | Where it lives | Class | Lawful basis / purpose | Retention | Logging rule |
|------|----------------|-------|------------------------|-----------|--------------|
| `Guests.FirstName, LastName, Email, Phone` (R-12) | PostgreSQL `Guests` only (ADR 0015) | Confidential | Contract (booking) | Until erasure / account deletion | Never logged; masked if destructured |
| Booking facts (dates, room, status, amount) | `Bookings`, event store, read models | Confidential (reveals whereabouts) | Contract; legal obligation (accounting) | 7 years, configurable (ADR 0015) | IDs only |
| Dietary restrictions (F-70) - **coded values only, no free text** (condition of the RR-14 acceptance, G2) | `GuestPreferences` | **Restricted** (may reveal health / religion, GDPR Art. 9) | Explicit consent | Until withdrawn / erasure | Never logged, never in events or cache |
| Loyalty points & tier (F-71) | Loyalty ledger | Confidential | Contract | With account | IDs and amounts only |
| `AuditLog.UserId`, event metadata `actorId` | `AuditLog`, event store | Internal (pseudonymous) | Legitimate interest / legal obligation | 7 years, configurable | Allowed |
| IP address, user agent | Rate-limiter state, gateway logs, span attributes in local telemetry files | Confidential | Legitimate interest (security) | Limiter: window length; logs and telemetry files: 14 days | Allowed in security logs and local telemetry only; **dropped before export to Datadog** |
| Telemetry files (`observability/data/{traces,metrics,logs}.jsonl`, CI artifacts) | Host bind mount written by the OTel collector; GitHub Actions artifacts | Confidential (operational data with pseudonymous ids, correlation ids, IPs; no PII by rule) | Legitimate interest (operations, security) | 14 days (exporter rotation `max_days: 14`; artifact `retention-days: 14`) | Redacted at source and in the collector (ADR 0012 section 3) |
| Datadog API / application keys | Shell env or git-ignored env file locally; Secrets Manager in cloud; collector container only (`DD_APP_KEY` only for the provisioning script) | Restricted (secret) | - | Rotated per environment | Never logged |
| Email + first name for confirmation e-mails | Fetched by notification-worker from booking-api `/internal/guests/{id}/contact` at send time, held in memory only; **never** in events, queues or DLQ (ADR 0015 rule 2) | Confidential (transient) | Contract (confirmation email) | Duration of the send | Never logged |
| Sent emails | Mailpit (dev only) | Confidential | Contract | Dev container lifetime | n/a |
| Offline copies of last-viewed bookings (F-67) | Browser IndexedDB / Cache Storage | Confidential | Contract (offline UX) | 7 days, cleared on logout | n/a |
| Access token (JWT) | SPA memory; `Authorization` header; SignalR query string | Restricted (credential) | - | 30 min lifetime | Never logged; `access_token` redacted |
| Demo user passwords | Config, PBKDF2 hashes | Internal (public by design, A-05) | - | - | Never logged |
| Signing key, DB / Redis / RabbitMQ / SMTP credentials | Env vars from `.env` (never committed); option B: Kubernetes Secrets generated by OpenTofu `random_password` | Restricted (secret) | - | Rotated per environment; option B: regenerated on cluster re-create | Never logged |
| Option B IaC state (`deploy/k8s/live/local/.state/*.tfstate`), state passphrase, kubeconfig (`deploy/k8s/.local/`) | Developer disk, git-ignored; state encrypted by OpenTofu | Restricted (secret) | - | Until `scripts/k8s.ps1 down` | Never logged, never committed (gitleaks) |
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
    AL["analytics-api, loyalty-api"]
    OT["OTel collector<br/>telemetry files"]
  end
  subgraph TB6["TB6 - Third-party SaaS, optional"]
    DD[("Datadog<br/>off by default")]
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
  MQ -- "DF10 consume" --> AL
  GW -- "DF16 HTTP" --> AL
  NW -- "DF15 /internal contact lookup, service token" --> BA
  NW -- "DF11 SMTP" --> SMTP
  BA -. "DF12 OTLP" .-> OT
  PA -. "DF12 OTLP" .-> OT
  NW -. "DF12 OTLP" .-> OT
  GW -. "DF12 OTLP" .-> OT
  OT -. "DF17 HTTPS, API key, only if enabled" .-> DD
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
| TB2 -> TB6 | Collector to Datadog (only when the Datadog overlay is used) | TLS to the Datadog site; API key only in the collector; egress processor drops IPs and user agents; redaction applied before any exporter; decision per environment (RR-15) |
| TB7 -> TB2/TB3 (option B only) | Developer IaC run and the local Kubernetes control plane (kind node, API server, etcd) to workloads | Admin kubeconfig only on the developer disk; workloads get no ServiceAccount token and no RBAC; Pod Security `restricted` (apps) / `baseline` (data); default-deny NetworkPolicies mirroring the compose networks; IaC state encrypted; locked providers and charts (T-55..T-60, RR-16, RR-17) |

## 5. Threats
STRIDE: **S**poofing, **T**ampering, **R**epudiation, **I**nformation disclosure,
**D**enial of service, **E**levation of privilege. Residual: rating after
mitigation; `RR-xx` = listed in section 6 for acceptance.

### 5.1 Edge and identity (DF1-DF4, gateway, `/api/auth/token`)
| ID | Element | STRIDE | Threat | Mitigation | Owner | Residual |
|----|---------|--------|--------|------------|-------|----------|
| T-01 | DF1/DF4 | S | Forged JWT: `alg=none`, HS/RS algorithm confusion, wrong `iss`/`aud`, expired token | Pinned `ValidAlgorithms`; validate signature, `iss`, `aud`, `exp`, `nbf`; `RequireExpirationTime`; 30 s skew; **every service re-validates** (gateway check is coarse only) | F-11, F-50 | Low |
| T-02 | DF1 | S, I | **Token replay** after theft (XSS, shared screen, logs) | Token held in memory only (no `localStorage`/`sessionStorage`); token and query cache cleared on sign-out, on a 401 for the current token, and at expiry (F-20); strict CSP; 30-min lifetime; `aud` bound; `jti` + optional Redis deny-list (logout, erasure); never in URLs except hub | F-11, F-20 | Medium -> RR-05 |
| T-03 | DF1-DF2 | I | Token and PII sniffed in transit | TLS + HSTS at edge in cloud; locally loopback only | F-50 | High locally -> RR-03 |
| T-04 | `/api/auth/token` | S | Brute force / credential stuffing on demo users | 5 req/min per IP and per username; PBKDF2 password hashes; generic 401 | F-11, F-46 | Medium -> RR-01 |
| T-05 | `/api/auth/token` | I | **User enumeration** via error text or timing | Identical 401 ProblemDetails; hash verification against a dummy hash for unknown users (constant work) | F-11 | Low |
| T-06 | Gateway | S | Client IP spoofed via `X-Forwarded-For` to dodge rate limits | Gateway overwrites forwarding headers; services trust `ForwardedHeaders` only from the gateway (`KnownProxies` / `KnownNetworks`, `ForwardLimit = 1`). Option B (ADR 0016 section 1): the gateway trusts no inbound header behind the NodePort; pod IPs are not stable, so services trust the kind pod CIDR, narrowed by NetworkPolicy to the callers allowed to reach them; with the optional Envoy unit the gateway's NodePort ingress is replaced by ingress from `envoy-gateway-system` only. A spoofed header can only move the sender's own rate-limit partition - identity never comes from headers (T-07) | F-50, F-46, F-47 | Low |
| T-07 | Gateway | E | Identity headers (`X-User-Id`, `X-Role`) injected by a client and trusted downstream | Gateway strips inbound `X-User-*`; services derive identity **only** from the validated JWT | F-50 | Low |
| T-08 | Gateway | E, I | Internal surfaces reachable (Swagger, `/health/ready` detail, `/metrics`, RabbitMQ / Mailpit UIs, the opt-in telemetry viewer) | Route allow-list; Swagger Development-only; health detail internal; management UIs bound to `127.0.0.1`, never routed; option B: only `frontend` and `gateway` get NodePorts (published on `127.0.0.1`), every other surface (Swagger, psql, RabbitMQ, Mailpit, viewer) only via `kubectl port-forward` | F-50, F-40, F-41, F-47 | Low |
| T-09 | Gateway | D | Floods on availability search, login, mutations; slowloris; large bodies | Rate-limit policies, body/header limits, Kestrel timeouts (ADR 0016); the availability-search policy is in booking-api since F-46, the gateway policies and body limits follow with F-50 | F-46, F-50 | Medium -> RR-10 |
| T-10 | Identity | R | Shared public demo accounts make actions non-attributable to a person | AuditLog/events record `sub` and the trace id (F-18; the actor's role is not stored yet, added with the event store / ADR 0015 export); documented limitation | F-18, F-54 | Accepted -> RR-01 |

### 5.2 booking-api (REST, business flows)
| ID | Element | STRIDE | Threat | Mitigation | Owner | Residual |
|----|---------|--------|--------|------------|-------|----------|
| T-11 | `/api/bookings/{id}`, `/api/guests/{id}/*` | E | **BOLA / IDOR**: guest changes an id to read, edit, cancel, export or erase another guest's data | Resource-based authorisation in the **application layer** (owner, or Staff/Admin) for every handler; non-sequential UUIDv7 ids; one negative integration test per endpoint | F-11, F-45, F-14, F-16, F-62 | Low |
| T-12 | Role-restricted endpoints | E | **BFLA**: guest calls staff/admin functions (on-behalf booking, audit log, analytics, others' erasure) | Deny-by-default fallback policy; named policies per endpoint; test that enumerates every route against the authorisation matrix (ADR 0014) | F-45, F-68 | Low |
| T-13 | `POST/PUT /api/bookings` | T | **Mass assignment / BOPLA**: client sets `guestId`, `status`, `totalAmount` | Request records allow-list fields; `guestId` from token for Guest role; amount computed server-side; explicit response DTOs (no entity serialisation) | F-13, F-14 | Low |
| T-14 | `POST /api/bookings` | D, T | **Double-booking abuse**: race to double-book; scripted **inventory hoarding** of all rooms | PostgreSQL exclusion constraint + transaction (409); max 5 active future bookings per guest; max 30 nights; 10 mutations/min per user; staff cancel; audit | F-13, F-10, F-46 | Medium (demo accounts shared) |
| T-15 | `GET /api/rooms/availability` | I, D | **Enumeration / scraping** of occupancy (anonymous endpoint) | Data is public by design; no guest data in response; rate limit; cache | F-12, F-46, F-51 | Low |
| T-16 | All inputs | T | SQL / command injection (C# raw SQL or dynamic SQL inside PL/pgSQL routines) | EF Core LINQ and parameterising `FromSql` / `SqlQuery` / `ExecuteSql` only; `FromSqlRaw`, `ExecuteSqlRaw`, `SqlQueryRaw` banned (BannedApiAnalyzers, warnings as errors); routines use static SQL, never concatenated `EXECUTE` (`format('%I')` + `USING` if unavoidable) ([ADR 0018](../architecture/adr/0018-database-access-via-routines.md)); FluentValidation at edge | F-17, F-10 | Low |
| T-17 | Error handling | I | Stack traces, SQL, internal hosts leaked | RFC 7807 ProblemDetails with `traceId` only; developer exception page Development-only | F-17 | Low |
| T-18 | `GET /api/guests/{id}/export` | I | Bulk exfiltration via export | Self or Admin only; 3 req/hour; audited; `Cache-Control: no-store` | F-62 | Low |
| T-19 | Multi-property (F-72) | E | Cross-hotel BOLA: Staff of hotel A reads hotel B | `hotel_ids` claim for Staff; EF global query filter on `HotelId` + handler check; `PUT /api/bookings/{id}` must also check that the destination room's hotel is in the staff member's scope (F-14 takes `HotelId` from the room) | F-72 | Low |
| T-20 | Preferences (F-70) | I | Special-category dietary data exposed | Self + Staff of the booking's hotel only; excluded from events, cache, logs, exports to staff; stored as **coded values** (closed list validated by the API and a database `CHECK` / lookup table), no free-text field (RR-14 condition) | F-70 | Medium (plaintext at rest locally) -> RR-14 |
| T-21 | DF6 booking -> pricing | S, T | Spoofed or manipulated quote (rogue container, internal MITM) | Internal network only; service token `aud=pricing-api` or mTLS in cloud; booking validates quote (schema, bounds, currency), timeout + fallback to $100 (A-02) | F-53 | Medium -> RR-09 |
| T-22 | pricing-api | D | Expensive occupancy calculation abused | Rate limit, short-TTL quote cache | F-53, F-46 | Low |

### 5.3 Real-time and client (SignalR, SPA, PWA)
| ID | Element | STRIDE | Threat | Mitigation | Owner | Residual |
|----|---------|--------|--------|------------|-------|----------|
| T-23 | SignalR hub | E, I | **Hub authz bypass**: client joins another guest's group and receives their updates | `[Authorize]` hub; groups assigned **server-side** from claims on connect (`guest:{id}`, `staff:{hotelId}`); no client method takes a target id; payload minimal (`bookingId`, `status`, `version`), client re-fetches over REST | F-66 | Low |
| T-24 | DF2 | I | `access_token` query string written to gateway / Kestrel / OTel logs | Query token accepted only on `/hubs/*`; `access_token` redacted in all request logs and span `url.query` | F-66, F-42, F-64 | Low -> RR-08 |
| T-25 | SignalR hub | S | Cross-site WebSocket hijacking | Bearer token (no cookies) required; Origin allow-list on negotiate | F-66 | Low |
| T-26 | SignalR hub | E, D | Connection outlives token expiry / erasure; connection exhaustion | `CloseOnAuthenticationExpiration = true`; max 5 connections per user; 32 KB max message | F-66 | Low |
| T-27 | SPA | T, E | XSS (e.g. stored via guest name) leading to token theft; CSS injection if styles were allowed inline | React escaping is the control (server text is never rendered raw: the SPA maps `code` to its own copy); ESLint bans `dangerouslySetInnerHTML` (`no-restricted-syntax`, F-20); i18next runs with `escapeValue: false` because React escapes, and no `<Trans>` with HTML; CSP without `unsafe-inline` for **scripts and styles** - Ant Design runs in `zeroRuntime` mode with build-time CSS plus a D-14 per-response nonce (applied F-44, 2026-12-07): `'nonce-$request_id'` on `index.html`, `ConfigProvider csp`, and a narrow full-match shim for the two `@rc-component/util` styles that bypass the provider (ADR 0009, ADR 0016 section 2); the nonce is readable by same-origin script only, and the shim goes when upstream passes the nonce; E2E fails on any CSP violation; nonce (never `unsafe-inline`) is the only accepted fallback (D-14). Headers in **every** mode: in core mode (no gateway) the frontend nginx sends the ADR 0016 header set itself, and the E2E first asserts a CSP header is present on `/` so the violation check cannot pass vacuously. If D-14 is triggered: nonce >= 128 bit from a CSPRNG (e.g. nginx `$request_id`, 16 random bytes), fresh per response, `style-src` only (`script-src 'self'` unchanged), `index.html` `no-store` and network-first in the F-67 service worker (a precached shell would freeze the nonce), and the gateway passes the frontend's CSP through for `/` without adding a second CSP header | F-20, F-60, F-40, F-67 | Low |
| T-27a | SPA `/login?returnTo=` | S, T | **Open redirect** after sign-in, used for phishing (`//evil.example`, `/\evil.example`, tab or newline tricks) | `safeReturnTo` only accepts same-origin paths: it rejects control characters, resolves the value against the page origin, compares origins and falls back to `/search`; unit tests cover the bypass forms | F-20 | Low |
| T-28 | DF0 browser storage | I | **PWA offline data at rest** readable on a shared device or after logout | Cache app shell + last 5 viewed bookings with minimal fields (no email/phone); keyed per user; wiped on logout / user switch; 7-day TTL; token never persisted; `/api` responses `no-store` except an explicit allow-list | F-67 | Medium -> RR-07 |
| T-29 | Service worker | T | Stale or hijacked service worker persists | Same-origin SW served `no-cache`; CSP `worker-src 'self'`; update on navigation; kill-switch release procedure | F-67 | Low |
| T-30 | Offline queue | T | Replay of queued mutations later | Mutations disabled offline (F-67 AC) | F-67 | Low |

### 5.4 Data stores and messaging
| ID | Element | STRIDE | Threat | Mitigation | Owner | Residual |
|----|---------|--------|--------|------------|-------|----------|
| T-31 | PostgreSQL | E, I | Runtime uses owner/superuser; compromise allows DDL / drop; stolen runtime credentials read or rewrite more than the API needs | Separate roles per service: `booking_migrator` (DDL owner, used only by the one-shot `migrate` container / CI) and `booking_app` with a **per-table grant matrix** (no `DELETE` on `Bookings`/`Guests`, `SELECT` only on `Rooms`, no `CREATE`/`TRUNCATE`), `EXECUTE` only on named routines; integration tests run as `booking_app` and assert the matrix ([ADR 0018](../architecture/adr/0018-database-access-via-routines.md)). Full "routines only" sealing considered and not proposed (Anton's direction, 2026-12-06 - see ADR 0018) | F-10, F-03 | Low (runtime role can still `SELECT` `Guests` PII - fake data locally; ADR 0018 upgrade triggers) |
| T-52 | PostgreSQL routines | E | `SECURITY DEFINER` routine hijacked via `search_path` (temp-schema object masking), executable by `PUBLIC`, or owned by the DDL role | Both approved routines (`available_rooms` M1, `outbox_claim` M5) are **`SECURITY INVOKER`** (ADR 0018, D-17): they run with `booking_app`'s own grants, so they add nothing to escalate; they use schema-qualified object names and static SQL only (T-16), and the creating migration does `REVOKE ALL ... FROM PUBLIC` + `GRANT EXECUTE ... TO booking_app`. Any future `SECURITY DEFINER` routine needs DBA + security review, a `NOLOGIN` owner with minimal DML (never `booking_migrator`), `SET search_path = pg_catalog, public, pg_temp`, `REVOKE ALL ... FROM PUBLIC` + `GRANT EXECUTE` in the same migration (ADR 0018 rule 6) | F-10, F-52 | Low (no definer routine planned) |
| T-32 | EventStore, AuditLog | T, R | Audit events altered or deleted | `REVOKE UPDATE, DELETE` from `booking_app` + trigger rejecting them; optional per-stream hash chain (`prev_hash`) | F-54, F-18 | Low (DB owner can still tamper) |
| T-33 | Event store | I | **GDPR erasure vs append-only store** | PII-free events; PII only in mutable `Guests` (ADR 0015) | F-54, F-62 | Low -> RR-11 |
| T-34 | AuditLog `Changes` | I | PII values captured in change JSON for `Guests` | For PII columns record field names only, never values. F-18 audits Booking events only (ids, dates, amount; no Guest fields) | F-18 | Low |
| T-61 | `IdempotencyKeys` (F-52, D-08) | I, E, D | A replayed key returns a booking the caller may no longer see (role change), a stale state (booking cancelled since), or another user's response; key rows pile up | Keys are per user (PK `UserId`, `Key`); the caller is authorised **before** the replay and the stored guest must match; the replay reloads the booking as it is now; a row is written only with a successful booking (grows no faster than bookings); stored body has ids, room, dates and amounts only (`GuestId` is pseudonymous like the events), kept 24 h then deleted, so ADR 0015 erasure needs nothing extra; `booking_app` has no UPDATE. Follow-up: a per-user write rate limit on `POST /api/bookings` (ADR 0016, 10 mutations/min) is not built yet | F-52 | Low |
| T-35 | PostgreSQL | I | Unencrypted volume; port published to host | No host port (or `127.0.0.1` only); password from `.env`; cloud: encrypted storage, TLS `verify-full` | F-03, F-40 | Medium locally -> RR-04 |
| T-36 | Redis | T | **Cache poisoning**: crafted parameters produce key collisions or wrong data; rogue writer | Keys from validated, canonical params only (`avail:v1:h{hotelId}:{in}:{out}:{filterHash}`, ADR 0013); never from raw query/headers; only public data cached; TTL 60 s +/- 10 % (L1 refilled from Redis keeps up to 11 s more, so an entry missed by a failed invalidation lives at most about 80 s); generation-token invalidation after each booking commit (F-51, ADR 0013 fallback); booking writes always decided by DB, never cache; Redis ACL user `booking` limited to `avail:*` keys and data commands, default user off, password from `.env`, internal network only, not published | F-51 | Low |
| T-37 | Redis | D | Stampede or outage | HybridCache stampede protection; fail open to DB behind rate limits; circuit breaker (5 failures, 30 s) and 250 ms timeouts; readiness Degraded, never Unhealthy | F-51 | Low |
| T-38 | RabbitMQ | S, T | **Message spoofing**: rogue publisher emits `BookingCreated` to trigger unwanted mail, or alters events | (F-52: users, vhost and permissions rendered by `deploy/rabbitmq/start.sh`; `booking.events` is declared in the definitions and `booking` may only write to it (no configure, no read), so it cannot delete the exchange or consumers' bindings; no guest user; tested in `Messaging/OutboxTests` and `scripts/messaging-smoke.sh`. Residual, proposed for RR-09 and not yet accepted: the management UI (admin, dev password) is on 127.0.0.1:15672 and reachable from containers on `internal`; cloud uses SSO or no UI.) Per-service broker users with regex permissions on the `/hotel` vhost: a producer (booking-api, loyalty-api) has write on its own `{producer}.events` exchange only; each consumer has configure/write/read only on its own `{consumer}.*` queues and delay/requeue/dead-letter exchanges (write is needed to republish to its own delay tiers and DLX) and **read only** on the producer exchanges it binds to (binding, never publishing); booking-api's realtime-push consumer (M6) stays inside the `booking.*` prefix it owns (topology declared at startup, ADR 0006, `asyncapi.yaml`); no `guest/guest`; per-env vhost; not published to host; strict schema validation in consumer; optional HMAC envelope signature (cloud) | F-52 | Medium locally -> RR-09 |
| T-39 | RabbitMQ | R | Lost or duplicated events (no evidence of notification) | Transactional outbox with publisher confirms (F-52 producer side: outbox row in the booking transaction, `mandatory` + confirms, unroutable or failed messages stay pending with backoff - `Messaging/OutboxTests`. Residual, proposed for RR-09 and not yet accepted: stolen `booking_app` credentials can DELETE pending outbox rows; a later migrator-owned purge routine limited to published rows would close it) (in-house layer on `RabbitMQ.Client`, ADR 0006 - no MassTransit); idempotent consumer (`ProcessedMessage` inbox by `eventId`, ack after commit); DLQ; correlation id propagated; failure-mode tests on Testcontainers RabbitMQ | F-52 | Low |
| T-40 | RabbitMQ | I | PII retained in queues / DLQ | The DLQ `x-failure-reason` header (ADR 0006) is a fixed reason code plus the exception type name (e.g. `schema_invalid: JsonException`) - never the exception message (SMTP and lookup errors can echo addresses), PII or stack traces; a unit test of the dead-letter path asserts the format. No PII on the wire by construction: events carry `guestId` only, contact fetched at send time (ADR 0015 rule 2); payload PII scan test; DLQ TTL 7 days; erased guest -> contact lookup 410 -> mail skipped | F-52, F-54, F-62 | Low |
| T-41 | notification-worker | T | Email header / HTML injection via guest name | MailKit `MailboxAddress` APIs; HTML-encode template values | F-52 | Low |
| T-42 | Mailpit | I | All emails visible in Mailpit UI | Dev only, UI bound to `127.0.0.1`; cloud: authenticated SMTP with STARTTLS | F-52 | Low (dev) |

### 5.5 Observability and supply chain
| ID | Element | STRIDE | Threat | Mitigation | Owner | Residual |
|----|---------|--------|--------|------------|-------|----------|
| T-43 | Logs, traces | I | **PII / secrets in logs**: email, phone, JWT, passwords, connection strings, SQL parameters | Logging pipeline per D-18: `[LoggerMessage]` methods with ids, written by **Serilog** (stdout JSON + `Serilog.Sinks.OpenTelemetry`); Serilog destructuring policies mask guest name, e-mail and phone and drop token-like properties, plus a masking enricher for e-mail / JWT-shaped values; `UseSerilogRequestLogging` without query strings; no request-body logging on auth/guest routes; no header capture; `Authorization` and `access_token` (`url.query` on `/hubs/*`, `/api/auth/*`) dropped; collector `transform/redact` processor masks e-mail / JWT patterns for every exporter; Npgsql without parameter values; `EnableSensitiveDataLogging` never on outside Development; CI scan of the telemetry files ([ADR 0012](../architecture/adr/0012-observability-opentelemetry.md) section 3). Because the always-on stdout sink bypasses the collector, source-side redaction is the **only** line there: the CI privacy scan also covers `docker compose logs` (option B: `kubectl logs`) output, and the destructuring-policy unit test asserts the output of both sinks (compact JSON and OTLP) | F-42, F-64 | Low |
| T-44 | Logs | T, R | **Log injection** (CRLF, forged entries) via `X-Correlation-ID` or input | JSON formatter escapes; correlation id validated (`^[A-Za-z0-9-]{1,64}\z`, a single header value only) else regenerated as UUIDv7, and only the validated value is echoed (F-42). `AuditLog.CorrelationId` stores the request's `X-Correlation-ID` (trace id outside a request). It is client-chosen, so it is a lookup aid and never evidence; attribution comes from `UserId` (`sub`) | F-42 | Low |
| T-45 | OTel collector, opt-in viewer (Aspire dashboard, D-19) | I, S, D | Unauthenticated OTLP receiver: a rogue client reads nothing but can inject forged telemetry or flood it. With the `viewer` profile: the dashboard UI runs **without authentication** and shows logs, traces and metrics (pseudonymous ids, correlation ids, SQL text) to anyone who can reach its port; its OTLP ingest could be fed forged data | Collector ports not published to the host, `observability` network only; `memory_limiter`; the only internet-facing path is the optional `POST /otlp/v1/logs` gateway route (rate limited, 8 KB, attribute allow-list). Viewer: opt-in profile, never in the default or `full` stack or the cloud design; UI published on `127.0.0.1:18888` only (Kubernetes: `kubectl port-forward` only, no NodePort); OTLP ingest not published and protected by an API key; fed after the collector's `transform/redact` processor; in-memory only; never routed by the gateway. In compose the unauthenticated UI is also reachable from other containers on the `observability` network (option B: NetworkPolicy allows only collector -> `aspire-dashboard:18889`); accepted under RR-13 because it holds only redacted telemetry, and F-64 may give the viewer its own network shared with the collector only. `VIEWER_OTLP_KEY` has a published dev default in compose, so the unpublished port is the control and the key is defence in depth (option B generates it). Optional browser telemetry: dedicated collector receiver (logs only) whose processor overwrites `service.name` to `spa-browser` and applies the attribute allow-list, so browser input can never pose as a server log; gateway route `POST` + `application/json` only, `Authorization` and cookies stripped. Telemetry is never used for authorisation or audit (AuditLog is the record) | F-64, F-50, F-47 | Low -> RR-13 |
| T-53 | Telemetry files at rest (`observability/data/*.jsonl`, CI artifacts) | I | Files on the host or in CI artifacts expose pseudonymous ids, IPs, SQL text or a missed PII value; files shared in an issue or PR | Redaction at source and in the collector (T-43); directory 0700, collector runs as the host user, git-ignored path, gitleaks covers accidental commits; rotation `max_days: 14`, CI `retention-days: 14`; files never attached unredacted (ADR 0012 rule 3); CI scan for e-mail / phone / JWT / demo-name patterns. CI artifacts of this public repository are downloadable by any signed-in GitHub user, so CI telemetry is produced from seeded demo data only; option B writes the same git-ignored folder through the kind mount (`telemetry-pull` copies into the same path) | F-64, F-43, F-47 | Low (local, demo data) |
| T-54 | Datadog export (DF17) | I, S | **Datadog API key leak** (repo, `docker inspect`, logs) lets others write to the account; telemetry including pseudonymous personal data leaves for a third-party processor | Key never committed (`.env.example` placeholder only, gitleaks); passed only to the collector container, Secrets Manager in cloud; separate `DD_APP_KEY` only for the provisioning script; egress processor drops IPs and user agents; Datadog off by default and enabled per environment by decision; DPA / EU site (`DD_SITE=datadoghq.eu`) before real data | F-64 | Medium when enabled -> RR-15 |
| T-46 | CI (DF13) | T | **Supply chain**: compromised action, typosquatted or malicious package update | Actions pinned by commit SHA; Dependabot; dependency-review; lock files (`npm ci`, NuGet lock files); CodeQL `security-extended` (incl. `actions`); scanner binaries checksum-pinned; publishing permissions only in the tag-only `publish` job (PR dry runs are read-only, PRs never write the build cache) | F-43, F-02 | Medium -> RR-12 |
| T-47 | CI | E | Workflow token abuse (`pull_request_target`, broad `GITHUB_TOKEN`) | Default `permissions: contents: read`; `packages: write` only in the tag release job; no `pull_request_target`; branch protection | F-43 | Low |
| T-48 | GHCR (DF14) | T | Tampered or vulnerable image | Trivy gate (HIGH/CRITICAL with a fix) on each platform before the push and on the pushed digest; SBOM + BuildKit provenance + signed GitHub build attestation; base images pinned by digest (Dependabot `docker`); runtime `apk upgrade` for fixes newer than the base image; non-root, read-only root FS | F-43, F-40 | Low -> RR-12 |
| T-49 | Repository | I | Secrets committed (public repo) | gitleaks in CI over the full history (reviewed exceptions in `.gitleaksignore`, narrow allowlists in `.gitleaks.toml`); GitHub push protection; `.env.example` only; app refuses to start with the dev signing key outside Development | F-43, F-11 | Low |
| T-50 | `DELETE /api/guests/{id}` | E, R | Unauthorised or untraceable erasure | Self or Admin only; explicit confirmation field; `GuestErased` event (no PII) | F-62 | Low |
| T-51 | booking-api `/internal/*` (DF15) | S, I | **Internal PII endpoint abused**: a rogue container or a mis-routed request reads guest contacts (`/internal/guests/{id}/contact`) or the event feed | (F-52 part 2: `POST /internal/auth/token` client credentials, secret hashes only in booking-api config, constant-time check, 30/min per address; scheme `ServiceToken` with `aud=booking-internal` and policy `Internal.GuestsContact`; `internal-client` token bucket 600/min per client; each read logged as client id + guest id without the contact; `Cache-Control: no-store`; response `guestId`, `email`, `firstName` only - `Internal/InternalApiTests`, `ApiDocsTests`, `RoleMatrixTests`. The frontend's nginx proxies only `/api/`, and booking-api's port 5080 is loopback-only (RR-18 a). Start-up refuses an empty or user `ServiceAuth:Audience`, unknown scopes and, outside Development, the published demo hash unless explicitly allowed (RR-19, proposed). Still open: Kiota host allow-list (F-52 part 3) and option B NetworkPolicy (F-47).) Never routed by the gateway (route allow-list test); client-credentials service token `aud=booking-internal` with per-endpoint scopes (ADR 0014 section 6); per-client rate limit (ADR 0016); access audited; response minimal (email, first name). Kiota C# client (D-15): the bearer token is attached only for the allowed host `booking-api` (`AllowedHostsValidator`) and the redirect handler is off, so a token never follows a redirect; the client secret lives only in the calling service (booking-api keeps a hash); `/internal/*` is described only in `booking-internal.yaml`, never in the public `openapi.yaml`; option B NetworkPolicy limits callers of booking-api to the gateway, frontend and the listed consumers (L4 - path protection stays the token) | F-52, F-50, F-68, F-47 | Low -> RR-09 |

### 5.6 Deployment option B - local Kubernetes and IaC ([ADR 0020](../architecture/adr/0020-local-kubernetes-with-terragrunt.md), TB7)
| ID | Element | STRIDE | Threat | Mitigation | Owner | Residual |
|----|---------|--------|--------|------------|-------|----------|
| T-55 | Kubernetes API, ServiceAccounts, RBAC | E, I | A compromised pod uses its **automounted ServiceAccount token** to call the API server (read other services' Secrets, create pods) | `automountServiceAccountToken: false` on every workload and ServiceAccount; one ServiceAccount per workload with **no Role/RoleBinding**; no app needs the API; Pod Security `restricted` in `hotel` (non-root, no privilege escalation, all capabilities dropped, seccomp `RuntimeDefault`, read-only root FS); CI asserts no token volume in rendered manifests and `kubectl auth can-i --list` for each ServiceAccount shows no resource verbs beyond discovery. The rule covers third-party charts and the migrate hook Job too: collector chart with presets off, `clusterRole.create: false` and no token mounted (`k8s.*` attributes come from the Downward API, not `k8sattributes`); the CI assertion runs over every rendered release, not only `hotel`. Only exception: the optional Envoy Gateway controller keeps its upstream RBAC in `envoy-gateway-system` (it must watch Gateway API objects) | F-47 | Low |
| T-56 | NetworkPolicies | I, E | **Lateral movement** because a policy is missing, too broad, or the CNI silently does not enforce it (e.g. a cluster tool without policy support) | Default-deny ingress **and** egress in every namespace + DNS allow; allow-lists generated by the chart from the same zone model as the compose networks (deployment 10.4); no internet egress except the collector in Datadog mode; kind chosen because kindnet enforces NetworkPolicy (minikube default does not); CI negative test (frontend -> `db:5432` must fail, booking-api -> db must succeed); fallback Calico. The Datadog egress rule excludes RFC 1918, link-local `169.254.0.0/16` and the cluster/node CIDRs (not only the latter); cross-namespace rules select pods by namespace + pod labels (the `ExternalName` Services are DNS only, never a policy target) | F-47 | Low |
| T-57 | Kubernetes Secrets, kubeconfig | I | Secrets are only base64 in etcd (no encryption at rest in kind); anyone with the admin kubeconfig reads all credentials; kubeconfig copied or committed | Local, demo credentials only, generated per cluster; kubeconfig written to git-ignored `deploy/k8s/.local/` (gitleaks + ignore rules), context `kind-hotel` only; Secrets consumed with `envFrom` (names only in `kubectl describe`); Datadog key never managed by IaC; cloud variant: KMS envelope encryption + External Secrets from Secrets Manager | F-47 | Medium locally -> RR-16 |
| T-58 | IaC state (`*.tfstate`) | I | **State contains generated passwords**: accidentally committed, attached to an issue, or left readable in a backup | OpenTofu client-side encryption of **state and plan** with `enforced = true` (OpenTofu refuses to write an unencrypted state; PBKDF2 passphrase in git-ignored `deploy/k8s/.local/state.key`); F-47 evaluates ephemeral `random_password` + write-only Secret attributes, where the providers support them, to keep passwords out of state entirely; `.gitignore` for `*.tfstate*`, `.terraform/`, `.terragrunt-cache/`, `.local/`; gitleaks rule for state files; no secrets in `*.tfvars` or `env.hcl`; `-Datadog` key created by `kubectl`, never a variable; Terraform fallback prints a plaintext-state warning | F-47, F-43 | Medium (passphrase on the same disk) -> RR-17 |
| T-59 | Providers, charts, tool binaries | T | **IaC supply chain**: malicious or hijacked provider release, mutable chart version or image tag, tampered Terragrunt/OpenTofu/kind binary in CI; abandoned vendor catalog (Bitnami 2025 changes) | `.terraform.lock.hcl` committed per unit with hashes for linux, windows and darwin; chart versions pinned + `Chart.lock`; third-party images pinned by digest (no `:latest`), official upstream images only, **no Bitnami**; CI downloads tool binaries by version with checksum verification; Dependabot/Renovate for Terraform providers, Helm charts and images; Trivy config scan of charts and HCL | F-47, F-43 | Medium -> RR-12 |
| T-60 | kind node, NodePorts, hostPath | E, I | Edge ports exposed to the LAN; the kind node is a **privileged** container (kind design) so a container escape reaches the Docker host; a pod mounting arbitrary `hostPath` reads the host | `extraPortMappings` with an explicit `listenAddress: 127.0.0.1` (kind's default is `0.0.0.0`), two ports (3000, 8080); the API server stays on kind's default `127.0.0.1` address; NodePorts are also reachable from other containers on the Docker `kind` network (same exposure as compose ports on the host); management UIs only via `kubectl port-forward` (loopback); no pod spec uses `hostPath` (forbidden by `restricted`); the only host mount is an admin-created PV limited to `<repo>/observability/data`, consumed via PVC by the collector; images non-root | F-47 | Low locally -> RR-16 |

## 6. Residual risks requiring Anton's acceptance
**Accepted by Anton 2026-12-06** at gate G2 (D-11): RR-01..RR-17 as documented
below, with their revisit triggers, for the local-only assessment; for RR-14
dietary data is stored as coded values, no free text. Recorded in
`aidlc/spaces/default/memory/project.md` under *Decided*. A new residual risk, or
one whose revisit trigger fires, needs a new explicit acceptance.

**Accepted by Anton 2026-12-07:** RR-18 (proposed by the F-50 security review), with its revisit trigger.

| ID | Residual risk | Why it remains | Compensating controls | Revisit when |
|----|---------------|----------------|-----------------------|--------------|
| RR-01 | **Mock identity provider** (A-05): hard-coded demo users with passwords published in README; no MFA, lockout, reset or lifecycle; public **Admin** demo account | Fixed assumption A-05 | Real JWT validation, policies, ownership checks, login rate limit; banner "demo - never deploy publicly" | Any non-local deployment -> replace with OIDC IdP (ADR 0014 option B/C) |
| RR-02 | **Symmetric dev signing key** (HS256) shared by every validating service until M5; a leaked key mints Admin tokens | Simplest compliant start for a single service | Key >= 256 bit from env; startup refuses dev key outside Development; the compose stack commits no key and generates a random one per start unless `JWT_SIGNING_KEY` is set (`Jwt:GenerateEphemeralKey`, F-40); switch to ES256 + JWKS when a second validator ships (ADR 0014) | M5 (gateway / pricing-api validate tokens) *F-50 note:* closed in the implementation: ES256 with the private key in booking-api only; validators use the JWKS |
| RR-03 | **No TLS locally**: HTTP on localhost and plaintext inside the compose network (tokens, PII, SMTP) | Local-only target; cert management adds friction for reviewers | Ports bound to `127.0.0.1`; demo data only; TLS + HSTS designed for cloud | Any hosted environment |
| RR-04 | **No encryption at rest locally** (Docker volumes for PostgreSQL, RabbitMQ, Redis) | Local-only; demo data | No real PII; volumes on reviewer machine; cloud uses encrypted managed storage | Any hosted environment |
| RR-05 | **Stateless bearer tokens**: a stolen token works until expiry (30 min); page reload forces re-login (in-memory token, no refresh token) | No refresh/rotation infrastructure in a mock issuer | Short lifetime, `aud` binding, CSP, optional `jti`/subject deny-list | Real IdP or BFF pattern |
| RR-06 | **403 (not 404)** for another guest's booking reveals that the id exists (F-14/F-16 acceptance criteria) | Product chose explicit 403; kept by Anton at G2 (D-04) | Non-sequential UUIDv7 ids make discovery impractical ([ADR 0017](../architecture/adr/0017-public-identifiers-uuidv7.md)); rate limits | Product asks for 404 instead, or ids become guessable |
| RR-07 | **PWA offline data at rest** in browser storage is unencrypted and readable on a shared device | Browser storage has no usable at-rest encryption without a user secret | Minimal fields, per-user, wiped on logout, 7-day TTL, no token persisted | F-67 refinement |
| RR-08 | **SignalR `access_token` in query string** (browser WebSocket API cannot set headers) | Platform limitation | Hub-path only, log/trace redaction, 30-min lifetime, TLS in cloud | - |
| RR-09 | **Network-based service trust locally**: no mTLS, no signed messages; a compromised container with broker/DB credentials can call internal APIs or publish events | Local-only; mesh/PKI out of proportion | Per-service least-privilege credentials, internal network, schema validation, quote bounds | Cloud: client-credentials tokens or mTLS + HMAC message signing |
| RR-10 | **Rate limits are per instance and IP-based**: bypassable with many IPs; NAT users share a bucket; no WAF / bot protection | No distributed limiter or WAF locally | Per-user limits for authenticated calls; business caps (max active bookings) | Multi-instance deployment -> Redis-backed limiter + WAF. *F-46 note (no change to the decision):* the demo passwords are public, so anyone can spend a shared demo account's 60 searches a minute; calls on the loopback API port 5080 all share Docker's gateway address (development only) |
| RR-11 | **GDPR erasure is not absolute**: pseudonymous ids stay in event store / AuditLog for the retention period (7 years); already-sent emails, Mailpit, container logs and (cloud) backups are not purged instantly | Append-only audit (B-21) + accounting retention (Art. 17(3)(b)) | PII-free events, anonymised `Guests` row, erased-id tombstone re-applied after restore (ADR 0015) | Legal review before real data |
| RR-12 | **Supply chain**: third-party actions, packages and base images are trusted after scanning; image signatures/provenance not verified at `docker compose pull` or `kind load`; option B adds Terraform providers, Helm charts and tool binaries (T-59) | No admission control locally | SHA-pinned actions, lock files (incl. `.terraform.lock.hcl`, `Chart.lock`), digest-pinned images, checksum-verified tool downloads, Trivy, SBOM + provenance attestations. Also residual (F-43): the runtime `apk upgrade` makes a rebuild of the same commit non-reproducible (released images are identified by digest instead); anyone with write access can push a `v*` tag until a tag ruleset limits it (open for the human) | Cloud deploy -> verify attestations before deploy (admission policy) |
| RR-13 | **Local UIs and the OTLP receiver unauthenticated** (RabbitMQ management, Mailpit, OTel collector OTLP ports, and - only with the opt-in `viewer` profile (D-19) - the Aspire dashboard UI in `Unsecured` frontend mode) | Developer convenience; a login token per start would hinder the demo | UIs bound to `127.0.0.1` (option B: `kubectl port-forward` only); collector and viewer OTLP ports not published, viewer OTLP behind an API key; viewer in-memory, fed only redacted telemetry, never in the default/`full` stack or the cloud; nothing routed by the gateway except the optional, rate-limited browser-log route | Any hosted or shared environment (collector OTLP with TLS / bearer auth extension; viewer only with `BrowserToken` or OIDC auth, or not at all) |
| RR-14 | **Dietary preferences (special-category data) stored in plaintext** in PostgreSQL | Column-level encryption adds key management for a demo | Explicit consent, restricted access, excluded from events / logs / cache / staff export; stored as **coded values, no free text** (condition of the G2 acceptance) | Before real data |
| RR-15 | **Telemetry leaves to a third party when Datadog is enabled** (human decision D-07: supported, not configured): pseudonymous user ids, correlation ids, SQL text and error messages are processed by Datadog (a GDPR processor; possibly outside the EU) and retained per the account's plan, which may exceed 14 days | Datadog is a SaaS backend by nature | Off by default; redaction before every exporter; IPs and user agents dropped on egress; key only in the collector; per-environment decision; EU site and a DPA before any real data; shortest log retention plan | First time Datadog is enabled for any environment with non-demo data |
| RR-16 | **Option B local cluster is development-grade**: kind node runs as a privileged container; Kubernetes Secrets unencrypted in etcd; admin kubeconfig on disk; no admission policy engine beyond Pod Security Admission; single node, no HA | kind's architecture; a local demo cluster (D-20) | Loopback-only ports, no SA tokens / RBAC for workloads, PSA restricted for apps, default-deny NetworkPolicies, demo data only, cluster deleted by `scripts/k8s.ps1 down` | Any shared or hosted cluster -> managed control plane (EKS/AKS) with KMS secret encryption, workload identity, External Secrets and admission policies |
| RR-17 | **Option B IaC state holds generated credentials**; the state-encryption passphrase sits on the same disk; with Terraform (no state encryption) the state is plaintext | Local backend chosen for a zero-setup reviewer run | OpenTofu state encryption against accidental sharing, git-ignore + gitleaks, short-lived local credentials, Datadog key never in state | Any remote or shared state -> remote backend with encryption, locking and access control (e.g. S3 + KMS) |
| RR-18 | **Full-mode edge gaps (F-50)**: (a) booking-api keeps its loopback port (`127.0.0.1:${API_PORT}`) in full mode, so the gateway is the single entry point for the network but not for the host; (b) the gateway fetches the JWKS over plain HTTP on the compose `edge` network, which the frontend container also joins; (c) the ephemeral signing key (`Jwt:GenerateEphemeralKey`, used when `JWT_SIGNING_KEY` is empty) is per process, so more than one booking-api replica would issue tokens the others' JWKS do not list | Local single-host demo; TLS and PKI inside compose out of proportion (RR-03, RR-09) | (a) loopback only, booking-api enforces its own auth and limits; (b) the gateway keeps only `EC` / `P-256` / `sig` / `ES256` keys and pins ES256, booking-api still validates every token itself; (c) compose runs one replica, and a fixed `JWT_SIGNING_KEY` PEM removes the issue | Any shared or multi-replica deployment -> no direct API port, JWKS over TLS (or mTLS), signing key from a secret store |
| RR-19 | **Published demo service-client secret (F-52)**: the compose default for the `notification` client is the hash of `dev-only-notification-client`, a secret in the repo, so anything that reaches booking-api (a container on `internal`, or a local process on 127.0.0.1:5080) can get a `guests.contact` token and read guest e-mail and first name. **Proposed, not accepted.** | Zero-setup local demo, the same trade-off as the other `dev-only-*` defaults (e.g. `BOOKING_DB_PASSWORD`, which already reaches the same data) | booking-api refuses that hash outside Development unless `ServiceAuth:AllowDemoClientSecret=true` (compose sets it from `ALLOW_DEMO_CLIENT_SECRET`, default true); scope limited to `guests.contact`; per-client limit 600/min; every read logged; port 5080 loopback only; demo data only | Any shared deployment -> own secret and hash from a secret store, `ALLOW_DEMO_CLIENT_SECRET=false` |

## 7. Security review status of architecture artifacts
| Artifact | Status |
|----------|--------|
| ADR 0014, 0015, 0016 (this role) | **Accepted (G2, 2026-12-06).** ADR 0015 rule 2 amended at consolidation (no PII in notification messages); ADR 0016 nonce contingency pre-approved (D-14) |
| ADR 0003-0013, 0017-0020, OpenAPI contract, event schemas | **Accepted (G2, 2026-12-06)** after a lightweight cross-check against ADR 0014-0016 by `arch-architecture-lead` at consolidation - auth policy per operation, ownership rule, PII fields, rate-limit policy, error model; findings fixed in the same change (list below). Threats and residual risks added or changed by other architects were then **re-confirmed item by item by `arch-security-architect` on 2026-12-06, before the G2 merge** ([table below](#security-architect-re-confirmation-2026-12-06-before-g2-merge)); implementation reviews of F-10, F-42, F-47, F-50, F-52 and F-64 check the controls named there |

**Implementation status of controls** (updated by each feature's security review)

| Threat | Status | Evidence |
|--------|--------|----------|
| T-01 forged JWT | Implemented in F-11 (booking-api); ES256 only and the gateway pre-check in F-50 (HS256 secrets refused at start-up; the gateway validates against booking-api's JWKS and holds no key) | `BearerValidationTests`: wrong `iss`/`aud`, expired, wrong key, HS256 with the old dev secret, `alg=none`, garbage -> 401; JWKS has no private part and verifies issued tokens; `StartupGuardTests` (HS256 secret, P-384, RSA refused); gateway `GatewayTests` (wrong key, HS256, expired, wrong audience, garbage -> 401 before booking-api; forged key ids cannot flood the JWKS) |
| T-04 brute force on `/api/auth/token` | Implemented in F-11 (5/min per IP and per demo username, PBKDF2, generic 401); behind the frontend's nginx the per-IP partition is the browser's address since F-46 (`UseForwardedHeaders` trusting only `ForwardedHeaders:KnownProxies`, `ForwardLimit = 1`) | `TokenRateLimitTests`, `TokenEndpointTests` |
| T-05 user enumeration | Implemented in F-11 (identical 401, dummy-hash verification) | `TokenEndpointTests.Wrong_credentials_get_one_generic_401` |
| T-11 BOLA / IDOR | Partial: rule `GuestAccess.CanAccess` + deny-by-default fallback policy in F-11; F-13 books for the token's guest only (another `guestId` -> 403 without a guest lookup, so no existence oracle for Guests; Staff/Admin must name an existing guest and may learn whether a guest exists - accepted for staff); Staff hotel scope ("own hotel", ADR 0014) is not enforced while there is one hotel - required with F-72; per-endpoint negative tests added in F-45 (`RoleMatrixTests`: a guest gets 403 on another guest's booking for GET, PUT, DELETE, history and on-behalf booking, and the row is left unchanged); F-16 history answers a Guest 403 for any other guest id before looking it up (no existence oracle); F-14 `GET`/`PUT /api/bookings/{id}` check ownership after the 404 and before any state is read or changed (403 per D-04 / RR-06), and an edit that loses the race with another edit gets 409 `concurrency_conflict` (xmin). Edits made in separate requests are last-writer-wins, because there is no `If-Match` / ETag yet | `RoleMatrixTests`, `GuestAccessTests`, `CreateBookingEndpointTests.Guest_cannot_book_for_another_guest`, `CreateBookingTests`, `BookingDetailsEndpointTests`, `CancelBookingEndpointTests`, `GuestBookingsEndpointTests` (403 for another guest on GET, PUT and DELETE, and on the F-16 history whether or not the guest id exists with the row and audit unchanged; mass assignment on PUT ignored), `UpdateBookingTests` |
| T-12 BFLA | Implemented in F-45: deny-by-default fallback plus a named policy on every endpoint (`GuestOrAbove`, `AdminOnly`); `GET /api/audit-log` is `AdminOnly` and its use case refuses non-admins again (defence in depth); Staff and Admin reach every booking through `GuestAccess.CanAccess`. The audit log returns ids, dates and amounts only (ADR 0015), is sent with `Cache-Control: no-store`, and each read is logged with the caller's `sub` and the filters. Open: unfiltered or time-window-only reads scan `AuditLog` (the index leads with `EntityType, EntityId`); Admin only and bounded by `pageSize` 100 and `page` 10000, a `(Timestamp, Id)` index or keyset paging is a follow-up. Staff hotel scope waits for F-72 | `RoleMatrixTests.Every_endpoint_has_the_policy_of_the_access_matrix` (fails on any new or changed route until the matrix is updated), `RoleMatrixTests` role cases, `AuditLogEndpointTests` (staff and guest 403, anonymous 401), `GetAuditLogTests` |
| T-16 injection | Partial: FluentValidation pipeline at the use-case edge (decorators) and EF Core parameterised SQL in F-17; BannedApiAnalyzers with F-43 | `ValidationPipelineTests`, `StayDatesValidatorTests`, `AuditLogEndpointTests.Invalid_query_values_are_field_errors` (allow-listed `entityType` / `entityId`, RFC 3339 instants only) |
| T-17 internals in errors | Implemented in F-17: one exception handler, bare 500 `internal_error` (no `detail`, logged server-side), serializer messages off (`AllowInputFormatterExceptionMessages = false`), database errors translated without constraint names | `ErrorHandlingTests` (secret in exception message, malformed JSON) |
| T-27 XSS / CSS injection (SPA) | Implemented in F-20 (React escaping, lint ban) and F-44 (D-14 style nonce, `'unsafe-inline'` removed from the F-40 header) | E2E fixture: full CSP match, zero violation events, nonce on every runtime `<style>`, a nonce-less `<style>` is blocked and reported; `compose-smoke.sh`: header and meta nonce match, fresh per response, `no-store`, no nonce on `/assets/`; `cspNonce.test.ts`: shim stamps only full-match known styles |
| T-15 availability enumeration | Partial: F-12 anonymous by decision, no guest data in the response, parameterised `FromSql` over a `SECURITY INVOKER` routine (EXECUTE for `booking_app` only), 30-night cap; rate limit in F-46 (30/min per IP anonymous, 60/min per user, sliding window, 429 + `Retry-After`), cache F-51 | `AvailabilityEndpointTests`, `AvailabilityRateLimitTests`, `scripts/rate-limit-smoke.sh`, `GrantMatrixTests` |
| T-06 client IP spoofing | Implemented in booking-api with F-46 and at the gateway with F-50 (the gateway trusts only the frontend's nginx, replaces `X-Forwarded-For` with the address it decided on, and booking-api trusts the gateway's fixed address): `X-Forwarded-For` is read only from the configured proxies (compose: the frontend nginx at a fixed `edge` address), `ForwardLimit = 1`, and nginx overwrites the header with `$remote_addr`; with no proxy configured the header is not processed (an empty list would otherwise trust every peer). Invalid proxy entries stop start-up | `GatewayTests` (forwarded headers from an untrusted client replaced, last hop only behind the trusted proxy), `AvailabilityRateLimitTests` (untrusted peer ignored, only the last hop believed, each browser its own bucket), `StartupGuardTests.Invalid_edge_settings_stop_startup`, `rate-limit-smoke.sh` (rotating the header through nginx does not escape the limit) |
| T-07 identity header injection | Implemented in F-50: the gateway drops client-sent `X-User-*`, `X-Role`, `Forwarded`, `X-Forwarded-Host/Proto/Prefix` and tracing headers (`traceparent`, `tracestate`, `baggage`) before proxying; booking-api derives identity from the validated JWT only | `GatewayTests.Client_identity_tracing_and_forwarding_headers_never_reach_booking_api`, `gateway-smoke.sh` |
| T-09 floods | availability search in booking-api (F-46); at the gateway (F-50): `availability-search`, `auth-token`, `global` 300/min per IP and 100 concurrent requests, 64 KB bodies, 10 s header timeout, 10 s upstream activity timeout, no retries at the edge; the limiter runs before authorization, so 401s count too; paths with encoded `/` or `\` or empty segments are refused (400) and nginx marks its hops (`X-Edge-Hop`), so `/api%2F...` cannot loop between the SPA proxy and the gateway (508) | `GatewayTests` (search, sign-in and global limits; liveness exempt) |
| T-36 / T-37 Redis cache | Implemented in F-51: keys built only from the validated stay (`avail:v1:h1:{in}:{out}:{filterHash}:g{tokens}`), only the anonymous availability result is cached, 60 s TTL; a booking change renews the month tokens after the commit; least-privilege ACL user (`~avail:*`, data commands only, default user off; an integration test asserts an empty `ACL LOG`); internal network, no host port, read-only, non-root; Redis outage = search from the database (circuit breaker), readiness Degraded |

**Contradictions found and fixed at consolidation**

| # | Finding | Fix |
|---|---------|-----|
| 1 | ADR 0015 rule 2 put `email` + `firstName` into notification messages; the event contracts and `services.md` carry `guestId` only | ADR 0015 amended: contact fetched at send time via `/internal/guests/{id}/contact`; PII inventory row and T-40 updated |
| 2 | OpenAPI and event schemas used sequential integer booking/guest ids, while ADR 0014 assumes UUIDs and RR-06 relies on them | [ADR 0017](../architecture/adr/0017-public-identifiers-uuidv7.md): UUIDv7 for `Guests.Id` / `Bookings.Id`; OpenAPI, ER model and schemas aligned |
| 3 | `/internal/*` (returns PII) had no defined service authentication | ADR 0014 section 6: client-credentials token `aud=booking-internal`; T-51 added; `internal` rate-limit policy in ADR 0016 |
| 4 | Public `GET /api/prices/quote?guestId=` could reveal another guest's loyalty tier | ADR 0014 matrix + `services.md` 6.2: `guestId` honoured only for the guest themself or a service token |
| 5 | ADR 0010 used a fixed window for search rate limiting and did not strip client identity headers | ADR 0010 now defers to ADR 0016 policies and strips `X-User-*` / `X-Role` |
| 6 | OpenAPI token example `expiresIn: 3600` vs 30-minute lifetime; correlation-id pattern looser than the edge rule; no 429 on login and mutations | OpenAPI: 1800 s, `^[A-Za-z0-9-]{1,64}$`, 429 responses added |
| 7 | Deployment view kept "JWT validation material" (shared HS256 secret) in gateway and pricing-api | Deployment 4.2 and ADR 0010 aligned with ADR 0014: ES256 + JWKS from M5, validators hold no secret |
| 8 | ADR 0015 erasure step evicted "Redis keys tagged with the guest id", but ADR 0013 caches only anonymous data | Step removed; nothing guest-specific is cached |
| 9 | Event-store / AuditLog append-only and separate DB roles were stated differently across docs | ADR 0007 and `services.md` now state: `INSERT, SELECT` only for `booking_app` + rejecting trigger; DDL only via `booking_migrator` in the `migrate` container |
| 10 | Anton's direction (2026-12-06) to consider routine-only data access | [ADR 0018](../architecture/adr/0018-database-access-via-routines.md) (accepted at G2, D-17): EF Core + per-table grants, routines for availability and outbox claim only, `SECURITY INVOKER` default; T-16 and T-31 extended, T-52 added. Re-confirmed by `arch-security-architect` on 2026-12-06 (T-52 aligned with the `SECURITY INVOKER` outcome) |

**Human decisions applied 2026-12-06:** (a) no MassTransit - ADR 0006 now uses
the official `RabbitMQ.Client` with an in-house outbox/inbox; T-38/T-39 updated,
no new trust boundary or data store. (b) Ant Design as the UI library - CSP
unchanged (`style-src 'self'`) through AntD zero-runtime CSS; T-27 updated,
contingency D-14 (style nonce) recorded in ADR 0016. (c) Observability (D-07):
OpenTelemetry for all signals, text files as the first exporter, Datadog
supported but not configured ([ADR 0012](../architecture/adr/0012-observability-opentelemetry.md)) -
no telemetry UI any more; new data store (telemetry files, T-53), new optional
trust boundary TB6 / DF17 to Datadog (T-54, RR-15); T-43, T-45, RR-13 and the
PII inventory updated; CSP unchanged. (d) Deployment option B (D-20): a local
kind cluster provisioned by Terragrunt + OpenTofu next to Compose
([ADR 0020](../architecture/adr/0020-local-kubernetes-with-terragrunt.md)) -
new trust boundary TB7 (developer IaC run and local control plane), new
asset/PII rows (IaC state, kubeconfig), threats T-55..T-60, residual risks
RR-16, RR-17; RR-12 extended to providers and charts.

**G2 decisions applied 2026-12-06 (Anton):** residual risks RR-01..RR-17
accepted (D-11, section 6); 403 kept (D-04, RR-06); nonce fallback pre-approved
(D-14, T-27); **Serilog kept** for logging (D-18) - T-43 now names Serilog
destructuring policies and the masking enricher as the source-side redaction,
the collector `transform/redact` stays the second line; **opt-in Aspire
dashboard viewer** (D-19) - no new trust boundary (inside the `observability`
network, loopback UI), folded into T-45 and RR-13; option B delivered after M5
(D-24) - T-55..T-60 apply from F-47; Kiota C# clients for service-to-service
calls (D-15) - no change to DF6/DF15 trust, Kiota retry/redirect handlers off.

### Security architect re-confirmation (2026-12-06, before G2 merge)

Reviewed by `arch-security-architect` against the Accepted ADRs 0006, 0008,
0009, 0010, 0012, 0014, 0016, 0018, 0020, [deployment view](../architecture/deployment.md)
sections 7 and 10 and the [`asyncapi.yaml`](../api/asyncapi.yaml) headers.
Verdicts: **Confirmed** (no change), **Confirmed with change** (gap fixed in this
change; decision and residual rating unchanged), **Needs Anton** (residual risk
materially worse than accepted at G2). Result: **8 Confirmed, 18 Confirmed with
change, 0 Needs Anton** - no residual risk got worse than what Anton accepted
(D-11), so no new acceptance is required. ADR edits are clarifications of
security controls; no ADR decision changed.

| # | Item | Verdict | Change made / note |
|---|------|---------|--------------------|
| 1 | T-08 internal surfaces | Confirmed with change | Option B exposure added: NodePorts only for `frontend` / `gateway`, everything else via `kubectl port-forward` |
| 2 | T-27 XSS / CSP with AntD | Confirmed with change | **Gap:** headers were set only at the gateway (M5), so core mode had no CSP and the E2E violation check could pass vacuously. Frontend nginx now sends the header set in core mode and E2E asserts the header exists; D-14 nonce rules (CSPRNG, per response, style only, `no-store` / network-first `index.html`, no second CSP at the gateway). ADR 0016 section 2 clarified |
| 3 | T-38 broker spoofing | Confirmed with change | Permission model corrected against `asyncapi.yaml`: booking-api is also a consumer (`booking.realtime-push`), loyalty-api a producer; consumers need write on their own delay/DLX exchanges and read (bind only) on producer exchanges. ADR 0006 aligned |
| 4 | T-39 lost / duplicated events | Confirmed | Outbox + confirms + `mandatory`, inbox keyed by `eventId`, `outbox_claim` (`SECURITY INVOKER`) match ADR 0006/0018 |
| 5 | T-40 `x-failure-reason` | Confirmed with change | Format fixed to reason code + exception type name, never the exception message (can echo addresses); ADR 0006 aligned. Follow-up (`arch-software-architect`): same wording and a pattern in the `asyncapi.yaml` header schema, which today says only "no PII, no stack traces" |
| 6 | T-43 Serilog pipeline + OTel sink + redaction | Confirmed with change | **Gap:** the always-on stdout sink bypasses the collector `transform/redact`, but the CI privacy scan read only the collector files (already redacted twice). Scan extended to `docker compose logs` / `kubectl logs`; unit test asserts both sinks. ADR 0012 section 3 verification row updated |
| 7 | T-45 collector, Aspire viewer, OTLP key | Confirmed with change | Recorded: compose viewer UI reachable from other `observability` containers (option B restricts by NetworkPolicy), `VIEWER_OTLP_KEY` dev default is public so the unpublished port is the control; browser telemetry gets its own receiver with `service.name` forced to `spa-browser`. ADR 0012 sections 6-7 clarified |
| 8 | T-51 `/internal/*` service tokens | Confirmed with change | Kiota (D-15) token hygiene: allowed host `booking-api` only, redirect handler off; internal contract only in `booking-internal.yaml`; option B NetworkPolicy callers. ADR 0014 claim table now lists `aud=booking-internal` (was only in section 6) |
| 9 | T-52 routines | Confirmed with change | Aligned with ADR 0018: both routines are `SECURITY INVOKER` (no escalation surface); schema-qualified names, `REVOKE ... FROM PUBLIC`; definer rules kept for any future routine |
| 10 | T-53 telemetry files at rest | Confirmed with change | CI artifacts of the public repo are readable by any signed-in GitHub user - CI telemetry from seeded demo data only; option B path noted |
| 11 | T-54 Datadog export | Confirmed | Key only in the collector (compose overlay, `kubectl create secret` in option B, never in IaC state); egress processor and per-environment decision unchanged |
| 12 | T-55 RBAC / SA tokens | Confirmed with change | Rule extended to third-party charts (collector: presets off, no ClusterRole, no token) and the migrate Job; CI check over every release; optional Envoy Gateway controller is the only workload with RBAC |
| 13 | T-56 NetworkPolicy | Confirmed with change | Datadog egress also excludes RFC 1918 and link-local ranges; cross-namespace rules by namespace + pod labels (ExternalName is DNS only). Follow-up (`arch-cloud-architect`, F-47): same `except` list in deployment view 10.4 |
| 14 | T-57 Secrets / kubeconfig | Confirmed | Generated per cluster, `envFrom`, kubeconfig git-ignored, Datadog key outside IaC |
| 15 | T-58 OpenTofu state | Confirmed with change | Encryption covers state **and** plan with `enforced = true`; F-47 evaluates ephemeral / write-only values to keep passwords out of state |
| 16 | T-59 chart / provider supply chain | Confirmed | Lock files, pinned charts, digest-pinned official images, no Bitnami, checksum-verified tools; residual stays RR-12 |
| 17 | T-60 kind node / hostPath | Confirmed with change | Explicit `listenAddress: 127.0.0.1` (kind default is `0.0.0.0`), API server on loopback, NodePorts visible on the Docker `kind` network |
| 18 | RR-13 local UIs / OTLP unauthenticated | Confirmed | Viewer findings in T-45 stay within the accepted scope (loopback UI, redacted in-memory data, never in `full` or cloud) |
| 19 | RR-14 dietary data | Confirmed with change | G2 condition made enforceable: PII inventory and T-20 now require coded values (API validation + database `CHECK` / lookup, no free-text column); ASVS V14 verification added |
| 20 | RR-15 Datadog third party | Confirmed | Unchanged; trigger "first enablement with non-demo data" stands |
| 21 | RR-16 dev-grade cluster | Confirmed | T-55/T-56/T-60 clarifications reduce, not increase, exposure |
| 22 | RR-17 IaC state credentials | Confirmed | `enforced` encryption (T-58) strengthens the compensating control |
| 23 | ADR 0016 `browser-telemetry` policy | Confirmed with change | 30/min per IP and 8 KB kept; route `POST` + `application/json` only, `Authorization` and cookies stripped, dedicated collector receiver |
| 24 | ADR 0016 forwarded headers (NodePort / Envoy) | Confirmed with change | kind has one pod CIDR, so "Envoy pod CIDR" would trust every pod: with the Envoy unit the gateway's NodePort ingress is replaced by ingress from `envoy-gateway-system` only; services trust the pod CIDR narrowed by NetworkPolicy; `ForwardLimit = 1`. Impact of spoofing limited to rate-limit partitions (RR-10 unchanged). T-06 updated |
| 25 | ADR 0016 / 0009 CSS nonce fallback (D-14) | Confirmed with change | Pre-approval stands; implementation rules recorded (see #2) |
| 26 | ADR 0012 viewer and Datadog changes | Confirmed with change | Covered by #6, #7, #11; ADR 0012 follow-up line marked done |

Confirmed consistent (no change needed): no PII in events (ADR 0006/0007, schemas);
same-origin SPA with CORS only for the Vite dev origin (ADR 0009/0010/0016);
cache never on the booking write path (ADR 0005/0013); gateway never trusted for
identity (ADR 0010/0014); ProblemDetails without internals (OpenAPI).

**Left open** (tracked, not blocking G2): optional `PrevHash` chain on the event store (T-32);
HMAC message signing (cloud only, RR-09); 413 responses and `Cache-Control: no-store`
are not yet modelled in `openapi.yaml` (added with F-46/F-50); later-milestone
endpoints (export, erasure, preferences, analytics, loyalty, hub) get their
OpenAPI entries and per-operation security review when their milestone starts.

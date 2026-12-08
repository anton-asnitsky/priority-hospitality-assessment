# ADR 0014: Identity and access architecture

- **Status:** Accepted (G2, 2026-12-06) - 403 for another guest's resource kept (D-04)
- **Date:** 2026-12-06
- **Deciders:** Anton (approver), `arch-architecture-lead`
- **Author:** `arch-security-architect` - **Consulted:** `security-tech-leader`, `dev-tech-leader`, `arch-cloud-architect`
- **Issue:** F-32

## Context and problem statement
The brief fixes **mock authentication with hard-coded demo users** (A-05) and asks
for basic auth middleware (R-04). The full scope adds RBAC Guest/Staff/Admin
(B-16), a gateway (B-02), a second HTTP service (pricing, B-06), real-time
updates (B-13), a PWA (B-14), and multi-property (B-10). Guests must see only
their own data (R-07..R-10). We need one identity model that is honest about
being a mock, yet has production-grade validation and authorisation so it could
be swapped for a real IdP without touching business code.

## Decision drivers
- A-05 is fixed: no real IdP; reviewers must log in with one click.
- No BOLA/IDOR and no BFLA (OWASP API1, API5) - verifiable by tests.
- Defence in depth: the gateway must not be the only check.
- Token must not be stealable via XSS from web storage (prohibited: JWT in `localStorage`).
- Swap-ability: business code depends on claims, not on the issuer.
- Cost and time: Inception budget, local Docker only.

## Considered options
### Identity provider
| Option | Pros | Cons |
|--------|------|------|
| **A. Mock token issuer inside booking-api** (`POST /api/auth/token`, demo users in config) | Matches A-05 exactly; zero infra; one-click demo; standard JwtBearer validation | Not a real IdP: no MFA/reset/lifecycle; issuer co-located with a resource server |
| B. Keycloak container | Real OIDC, PKCE, refresh, admin UI | Heavy container + realm config; slower `compose up`; deviates from A-05 |
| C. Duende IdentityServer | .NET-native OIDC | Licence terms for commercial use; more code to own; deviates from A-05 |

### Token signing
| Option | Pros | Cons |
|--------|------|------|
| **HS256 shared key (M1-M4)** | Trivial setup with one validator | Every validator can mint tokens; key distribution |
| **ES256 + JWKS endpoint (from M5)** | Only issuer holds private key; validators fetch public key; same model as a real IdP | Slightly more code (key load, `/.well-known/jwks.json`) |

### Where authorisation is enforced
| Option | Pros | Cons |
|--------|------|------|
| Gateway only | Single place | Services trust the network; bypass = full access; gateway cannot do ownership checks |
| Service controllers only | Simple | Ownership logic leaks into HTTP layer; easy to miss in new endpoints |
| **Gateway (coarse) + service policies + application-layer ownership** | Defence in depth; ownership tested in use cases; deny-by-default | Two places to configure (kept consistent by tests) |

### Token storage in the SPA
| Option | Pros | Cons |
|--------|------|------|
| `localStorage` / `sessionStorage` | Survives reload | Readable by any XSS - **prohibited** |
| BFF + HttpOnly SameSite cookie | Best protection against token theft | Extra BFF service, CSRF design; overkill for A-05 |
| **In-memory (React context)** | Not readable from storage; simple | Lost on reload -> re-login (accepted for demo, RR-05) |

## Decision outcome
Chosen: **A (mock issuer) + HS256 now, ES256/JWKS from M5 + layered enforcement + in-memory token**,
because it satisfies A-05 literally while keeping validation, claims and
authorisation identical to what a real OIDC provider would require (option B is the
documented upgrade path).

### 1. Issuer and demo users
- `POST /api/auth/token {username, password}` in booking-api's `Auth` module (separate from booking use cases).
- Demo users in configuration with **PBKDF2 hashes** (`PasswordHasher`), passwords documented in README: e.g. `guest1`, `guest2` (Guest), `staff` (Staff, hotel 1), `admin` (Admin).
- Failure: one generic 401 ProblemDetails; unknown users verified against a dummy hash (no timing oracle). Rate limit 5/min per IP and per username (ADR 0016).
- Startup **fails** outside `Development` if the signing key is the documented dev key or shorter than 256 bits.

### 2. Token and claims
| Claim | Value | Used for |
|-------|-------|----------|
| `iss` | `priority-hospitality-mock-issuer` | Validated |
| `aud` | `priority-hospitality-api` (user tokens); `booking-internal` (service tokens for `/internal/*`, section 6); `pricing-api` (service tokens, cloud option) | Validated per service; prevents cross-audience replay |
| `sub` | Stable user id (UUID) | Actor in AuditLog / events |
| `guest_id` | Guest UUID (Guest role only) | Ownership checks |
| `role` | `Guest` \| `Staff` \| `Admin` (single role per demo user) | Policies |
| `hotel_ids` | e.g. `["1"]` (Staff only, F-72) | Hotel scoping |
| `jti`, `iat`, `nbf`, `exp` | Random id; lifetime **30 min**, skew 30 s | Replay window, optional deny-list |

No PII (name, email) in the token. Validation everywhere: pinned `ValidAlgorithms`, signature, `iss`, `aud`, `exp`, `nbf`, `RequireExpirationTime`. No refresh token.

### 3. Roles and endpoint authorisation matrix
Fallback policy = **authenticated user required**; anonymous endpoints are explicit.

| Endpoint | Anonymous | Guest | Staff | Admin |
|----------|-----------|-------|-------|-------|
| `POST /api/auth/token` | yes | - | - | - |
| `GET /api/rooms/availability`, `GET /api/prices/quote` | yes (rate-limited) | yes | yes | yes |
| `GET /api/prices/quote` with `guestId` (tier discount) | ignored | ignored (F-71: the gateway strips `Authorization` on this route; the guest gets the member price on the booking) | ignored | ignored (booking-api's own token, `aud` `pricing-api`, scope `prices.member`: honoured) |
| `POST /api/bookings` | - | self only (`guestId` from token) | on behalf (`guestId` required, own hotel) | on behalf |
| `GET/PUT/DELETE /api/bookings/{id}` | - | **owner only** | own hotel | all |
| `GET /api/guests/{id}/bookings` | - | **self only** | own hotel | all |
| `GET /api/guests/{id}/export`, `DELETE /api/guests/{id}` | - | **self only** | - | all |
| Preferences (F-70) | - | self read/write | read (own hotel bookings) | read |
| Loyalty (F-71) | - | self read | read | read + adjust |
| Audit log / event history (F-18, F-54) | - | - | - | yes |
| Analytics (F-68) | - | - | own hotel | all |
| SignalR `/hubs/bookings` | - | own `guest:{id}` group | `staff:{hotelId}` group | `staff:*` |
| `/health/*`, `/metrics`, `/swagger` | internal / Development only, not routed by gateway | | | |
| `/internal/*` (booking-api), `/.well-known/jwks.json` | never routed by the gateway; `/internal/*` requires a service token (section 6) | | | |

Other guest's resource -> **403** (F-14/F-16 acceptance criteria; RR-06; kept by Anton at G2, 2026-12-06 - D-04), unknown -> 404.

### 4. Enforcement layers (defence in depth)
| Layer | Responsibility |
|-------|----------------|
| Gateway (YARP) | Validates JWT for non-anonymous routes (coarse, fail fast); strips inbound `X-User-*` and forwarding headers; forwards `Authorization` unchanged; rate limits |
| Service middleware | Full JWT re-validation; endpoint policies (`GuestOrAbove`, `StaffOrAdmin`, `AdminOnly`); deny-by-default fallback |
| Application layer | Resource ownership checked by each use case with the loaded aggregate; `ICurrentUser` abstraction (no `HttpContext` in Application). *Implementation note (F-11, 2026-12-07):* the rule is the plain `GuestAccess.CanAccess` in `Booking.Application.Security`, not ASP.NET `IAuthorizationService` resource handlers, because the ADR 0003 architecture test forbids ASP.NET Core references in Application; behaviour unchanged |
| Data layer | Hotel scoping for Staff (F-72); DB roles least privilege. *Implementation note (F-72 part 2, 2026-12-08):* scoping is checked in the use cases (`GuestAccess.CanAccessBooking`, `WorksAt`, `HotelScope`) with the loaded booking's `HotelId`, and list queries take the Staff member's hotels as a filter, instead of an EF global query filter: the same `DbContext` serves guests, Admin, background consumers and migrations, where a role-dependent global filter would be easy to bypass with `IgnoreQueryFilters` or to forget in raw SQL. A Staff token without `hotel_ids` reaches no booking, guest history, preference or hub group |

Services **never** derive identity from headers set by the gateway.

### 5. SPA, PWA and SignalR
- Token kept in memory (React context); attached by the API client; cleared on logout; reload -> `/login` with return URL.
- PWA: service worker never caches `/api/auth/*` or the token; offline data rules in the threat model (T-28).
- SignalR: `accessTokenFactory` supplies the in-memory token; server reads `access_token` from the query string **only** for paths under `/hubs/`; `access_token` redacted from logs and traces; `CloseOnAuthenticationExpiration = true`; groups assigned server-side on connect from claims.

### 6. Service-to-service trust
| Environment | booking-api -> pricing-api | notification / analytics / loyalty -> booking-api `/internal/*` | Producers/consumers on RabbitMQ |
|-------------|----------------------------|------------------------------------------------------------------|---------------------------------|
| Local (compose) | Internal Docker network only (direct call, never via the gateway); pricing quote is public data; booking validates quote bounds and falls back to $100 | Internal network **and** a client-credentials token from the mock issuer (`aud=booking-internal`, scopes `guests.contact`, `events.read`, `rooms.read`), because the contact endpoint returns PII; calls audited, rate limited | Per-service broker users with least-privilege permissions |
| Cloud (option) | Client-credentials token from the issuer (`aud=pricing-api`, scope `pricing.quote`) **or** mTLS via platform/service mesh | Same token, plus mTLS if a mesh is used | Same + HMAC-signed message envelope with per-producer key |

Implementation (F-52 part 2): `POST /internal/auth/token` is an RFC 6749 client-credentials grant on booking-api's
mock issuer (same ES256 key and `iss`; `aud=booking-internal`, `sub=client:{id}`, `client_id`, space-separated
`scope`, 5-minute lifetime, no refresh). Clients are configured as `ServiceAuth:Clients:{id}:SecretSha256` (hex
SHA-256 of the secret, compared in constant time; unknown clients cost the same) plus the `Scopes` each may
request. A second JWT bearer scheme `ServiceToken` validates only `aud=booking-internal`, and each `/internal/*`
endpoint has its own policy (`Internal.GuestsContact` = scheme + `client_id` + scope `guests.contact`), so user
tokens get 401 there and service tokens get 401 on `/api/*` (deny-by-default fallback on the user scheme). The
contract is `docs/api/booking-internal.yaml`, checked against the mapped routes by `ApiDocsTests`.

Signing timeline (resolves the cloud architect's deployment-view Q5): **HS256 in M1-M4**,
while booking-api is the only validator; **ES256 + JWKS from M5**, the milestone
in which the gateway and the service tokens appear. Validators only know the
internal JWKS URL and hold no secret ([`../deployment.md`](../deployment.md) section 4.2).

## Consequences
- Good: business code depends on `ICurrentUser` claims only; swapping to Keycloak / Entra ID changes configuration, not use cases.
- Good: ownership rules live in tested application handlers; a route x role matrix test fails on any new un-policied endpoint.
- Bad: demo passwords are public and an Admin demo account exists (RR-01); stateless tokens cannot be revoked inside 30 min without the optional deny-list (RR-05); HS256 key is shared until M5 (RR-02).
- Implemented in F-50: ES256 signing (EC P-256 key from `Jwt__SigningKey`, or generated per start when empty), `GET /.well-known/jwks.json` with the public key only (internal, never routed), and the gateway's pre-check against it. HS256 keys are refused at start-up, which closes RR-02.
- Implemented in F-45: `GET /api/audit-log` (`AdminOnly`, filters by entity and time window, newest first) and `RoleMatrixTests`, which compares every mapped route with this matrix and walks each role through the booking endpoints.
- Follow-ups: F-11 (issuer, validation), F-50 (gateway pre-check, header stripping), F-52 (service token for the contact lookup), F-53 (service token option), F-66 (hub auth), F-72 (`hotel_ids`). UUIDv7 public ids for bookings and guests: adopted in [ADR 0017](0017-public-identifiers-uuidv7.md).

## Links
- Requirements: A-05, R-04, R-07..R-10, R-22; B-02, B-06, B-10, B-13, B-14, B-16
- Features: F-11, F-20, F-45, F-50, F-53, F-66, F-67, F-72
- [Threat model](../../security/threat-model.md) T-01..T-12, T-19, T-21, T-23..T-26; RR-01, RR-02, RR-05, RR-06, RR-08, RR-09
- [ASVS mapping](../../security/asvs-mapping.md) V6-V10; API1, API2, API5
- Related: [ADR 0016](0016-edge-protection-rate-limiting-and-headers.md) (edge protection), [ADR 0010](0010-api-gateway-yarp.md) (gateway pre-check), [ADR 0003](0003-clean-architecture-in-services.md) (`ICurrentUser`, application-layer ownership), [ADR 0017](0017-public-identifiers-uuidv7.md) (public ids)

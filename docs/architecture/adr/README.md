# Architecture Decision Records

> **Owner:** `arch-architecture-lead` - **Process:** [ADR 0001](0001-record-architecture-decisions.md)
> **Overview:** [`../README.md`](../README.md)

## When an ADR is required

Service boundaries, integration style (sync / async), data ownership, deployment
topology, cloud target, security architecture (identity, trust boundaries,
threat-relevant controls), a new runtime dependency (database, broker, gateway,
cache, licensed library), an incompatible contract change, or an exception to the
technical environment's prohibitions. Design inside one service or the SPA and
schema details are decided by the tech leaders without an ADR unless they cross
one of these lines.

The Architecture Lead decides whether an ADR is needed and assigns the author.

## Template (MADR)

```markdown
# ADR NNNN - Title in the imperative or as a noun phrase

- **Status:** Proposed | Accepted | Rejected | Deprecated | Superseded by ADR NNNN
- **Date:** YYYY-MM-DD
- **Deciders:** approver(s), author, consulted roles
- **Traces:** R-xx, B-xx, F-xx

## Context and problem statement
## Decision drivers
## Considered options        (at least two; table with pros / cons)
## Decision outcome          (chosen option and why; rules it implies)
### Consequences             (good, bad, neutral; follow-ups)
## Links                     (relative links to related ADRs and docs)
```

File name: `NNNN-kebab-case-title.md`, numbers sequential and never reused.

## Statuses

| Status | Meaning |
|--------|---------|
| Proposed | Written and under review; not yet binding for Construction |
| Accepted | Approved; binding. Only links, typos and status may change afterwards |
| Rejected | Considered and declined; kept for the record |
| Deprecated | No longer relevant (e.g. feature removed); not replaced |
| Superseded by NNNN | Replaced by a newer ADR; both link to each other |

Inception ADRs stay **Proposed** until gate **G2**; Anton's decision moves them to
Accepted or Rejected in one step and is recorded under `## Decided` in
`aidlc/spaces/default/memory/project.md`. **G2 was approved on 2026-12-06:**
ADRs 0003-0020 are Accepted as a set (D-12); new ADRs from Construction on start
as Proposed and are accepted per the approval table below.

## Who approves

| Topic | Author (typical) | Approves | Consulted |
|-------|------------------|----------|-----------|
| Service boundaries, integration style, sync vs async, data ownership | `arch-software-architect` | `arch-architecture-lead` | team tech leaders |
| Deployment topology, environments, cloud target | `arch-cloud-architect` | `arch-architecture-lead` | `devops-tech-leader` (implements) |
| Security architecture, trust boundaries, identity, threat model | `arch-security-architect` | `arch-architecture-lead` | `security-tech-leader` (implements) |
| Design inside a service / the React app | `dev-tech-leader` | `dev-tech-leader` (ADR only if it crosses a line above) | Architecture team |
| Schema details, indexes, migrations | `dba-tech-leader` | `dba-tech-leader` | Architecture team |
| **Scope-changing ADRs** (new deployables, paid resources, licences, contract changes visible to the product) | any | **Anton (human) has the final word** | Architecture Lead recommends |

No agent message counts as human approval; approvals are recorded at the AI-DLC gates.

## Index

| ADR | Title | Status | Owner |
|-----|-------|--------|-------|
| [0001](0001-record-architecture-decisions.md) | Record architecture decisions | Accepted (process) | arch-architecture-lead |
| [0002](0002-postgresql-as-database.md) | PostgreSQL 18 as the database | Accepted (intent capture, 2026-12-06) | arch-architecture-lead |
| [0003](0003-clean-architecture-in-services.md) | Clean Architecture inside services | Accepted (G2, 2026-12-06) | arch-software-architect |
| [0004](0004-service-decomposition-and-evolution.md) | Service decomposition and evolution | Accepted (G2, 2026-12-06) | arch-software-architect |
| [0005](0005-double-booking-prevention.md) | Double-booking prevention | Accepted (G2, 2026-12-06) | arch-software-architect |
| [0006](0006-async-messaging-with-outbox.md) | Asynchronous messaging with a transactional outbox | Accepted (G2, 2026-12-06) | arch-software-architect |
| [0007](0007-event-sourced-audit-and-cqrs.md) | Event-sourced audit trail and CQRS | Accepted (G2, 2026-12-06) | arch-software-architect |
| [0008](0008-pricing-integration.md) | Pricing integration | Accepted (G2, 2026-12-06) - amended for D-15 (Kiota C# client) | arch-software-architect |
| [0009](0009-frontend-architecture.md) | Frontend architecture | Accepted (G2, 2026-12-06) | arch-software-architect |
| [0010](0010-api-gateway-yarp.md) | API gateway with YARP | Accepted (G2, 2026-12-06) | arch-cloud-architect |
| [0011](0011-deployment-topology-and-cloud-target.md) | Deployment topology and reference cloud target | Accepted (G2, 2026-12-06) | arch-cloud-architect |
| [0012](0012-observability-opentelemetry.md) | Observability with OpenTelemetry: file exporter first, Datadog supported but not configured | Accepted (G2, 2026-12-06) - amended for D-18 (Serilog kept) and D-19 (viewer profile) | arch-cloud-architect |
| [0013](0013-availability-caching-redis.md) | Availability caching with HybridCache and Redis | Accepted (G2, 2026-12-06) | arch-cloud-architect |
| [0014](0014-identity-and-access.md) | Identity and access architecture | Accepted (G2, 2026-12-06) | arch-security-architect |
| [0015](0015-gdpr-erasure-with-event-sourcing.md) | GDPR export and erasure with event sourcing | Accepted (G2, 2026-12-06) | arch-security-architect |
| [0016](0016-edge-protection-rate-limiting-and-headers.md) | Edge protection: rate limits, headers, CORS, request limits | Accepted (G2, 2026-12-06) | arch-security-architect |
| [0017](0017-public-identifiers-uuidv7.md) | Public identifiers: UUIDv7 for bookings and guests | Accepted (G2, 2026-12-06) | arch-architecture-lead |
| [0018](0018-database-access-via-routines.md) | Database access via stored procedures and functions | Accepted (G2, 2026-12-06) | dba-tech-leader |
| [0019](0019-asyncapi-event-contracts.md) | AsyncAPI 3.0 contracts for integration events | Accepted (G2, 2026-12-06) | arch-software-architect |
| [0020](0020-local-kubernetes-with-terragrunt.md) | Local Kubernetes deployment option with Terragrunt and OpenTofu/Terraform | Accepted (G2, 2026-12-06) - amended for D-24 (F-47 after M5) | arch-cloud-architect |

One-line decisions and the Architecture Lead verdict per ADR are in the
[architecture overview](../README.md#adr-index).

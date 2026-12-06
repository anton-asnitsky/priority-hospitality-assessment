# ADR 0001 - Record architecture decisions

- **Status:** Accepted (process ADR, 2026-12-06)
- **Date:** 2026-12-06
- **Deciders:** `arch-architecture-lead` (author, approver); Anton informed at G2
- **Traces:** R-32, S-07; F-32; AI-DLC Inception 2.6-2.8

## Context and problem statement

The brief weighs "architectural decisions over feature completeness", the work is
done by several agent teams (architecture, development, DevOps, DBA, security) and
reviewed by a hiring panel that was not present when decisions were made. Without a
written record, reviewers cannot tell a deliberate trade-off from an accident, and
later milestones (M4-M7) risk silently undoing earlier choices.

## Decision drivers

- Reviewers must see *why*, including the rejected alternatives
- Decisions must be traceable to requirements (`R-xx`, `B-xx`) and features (`F-xx`)
- Lightweight: an ADR fits on one or two screens and is written in the same PR as the change
- Clear ownership and approval that matches the team decision rights
- Immutable history: superseding, not rewriting

## Considered options

| Option | Pros | Cons |
|--------|------|------|
| **MADR-style ADRs in the repository** (`docs/architecture/adr/NNNN-title.md`) | Versioned with the code; reviewed in PRs; widely known format; links render on GitHub | Discipline needed to keep the index and statuses current |
| Wiki / external document | Easy to edit | Drifts from the code; not reviewed in PRs; invisible to the panel |
| Decisions only in PR descriptions | Zero extra files | Hard to find; no alternatives or status; lost on squash |
| No formal record | Fastest | Fails R-32 intent; decisions get re-litigated |

## Decision outcome

**Chosen: MADR-style ADRs in `docs/architecture/adr/`**, governed by the process in
[`README.md`](README.md) (template, statuses, approval rights, index).

- An ADR is **required** for: service boundaries, integration style (sync/async),
  data ownership, deployment topology, security architecture (identity, trust
  boundaries), anything that changes a published contract incompatibly, choice of
  database, broker, gateway or another runtime dependency, and anything the
  technical environment's prohibitions would otherwise forbid.
- An ADR is **not** required for design inside one service or the SPA (owned by
  `dev-tech-leader`) or schema details (owned by `dba-tech-leader`) unless they
  cross one of the lines above.
- Numbers are sequential and never reused. Accepted ADRs are not edited except for
  links, typos and status; a changed decision gets a new ADR that **supersedes** the old one.
- Every ADR states context, drivers, at least two options with pros/cons, the
  decision, consequences (good and bad) and links to requirements, features and
  related ADRs.

### Consequences

- Good: the panel can read the reasoning behind each major choice; agents have a
  single source of truth to check work against at every Construction review.
- Good: approval is explicit and maps to the decision-rights table.
- Bad: overhead of a few minutes per decision; mitigated by the short template.
- Neutral: Inception ADRs stay **Proposed** until gate G2, then move to
  **Accepted** (or are rejected) in one step.

## Links

- [ADR process and index](README.md), [architecture overview](../README.md)
- MADR: https://adr.github.io/madr/

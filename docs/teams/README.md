# Agent-based teams

The project is delivered by human-supervised **Claude Code sub-agents**
(`.claude/agents/*.md`), organised as six teams plus an AI-DLC process
steward. Anton is the human **Team Leader / sponsor**: he approves every AI-DLC
gate and merges every PR. Agents propose; humans decide.

```mermaid
flowchart TB
  H(["Anton - human sponsor / approver"])
  S["ai-dlc-steward<br/>process & gates"]
  subgraph P["Product team"]
    PL["product-leader"] --> PO["product-owner"]
    PL --> UX["product-ux-specialist"]
  end
  subgraph A["Architecture team"]
    AL["arch-architecture-lead"] --> SA["arch-software-architect"]
    AL --> CA["arch-cloud-architect"]
    AL --> XA["arch-security-architect"]
  end
  subgraph D["Development team"]
    DTL["dev-team-leader"] --- DTE["dev-tech-leader"]
    DTL --> BE["dev-backend-developer"]
    DTL --> FE["dev-frontend-developer"]
    DTL --> QA["dev-qa-engineer"]
  end
  subgraph O["DevOps team"]
    OTL["devops-team-leader"] --- OTE["devops-tech-leader"]
    OTL --> OE["devops-engineer"]
  end
  subgraph B["DBA team"]
    BTL["dba-team-leader"] --- BTE["dba-tech-leader"]
    BTL --> BD["dba-developer"]
  end
  subgraph X["Security team"]
    XTL["security-team-leader"] --- XTE["security-tech-leader"]
    XTL --> XE["security-engineer"]
  end
  H --> S
  S --> P & A & D & O & B & X
  P -- "approved stories" --> A
  A -- "ADRs, contracts, threat model" --> D & O & B & X
  P -- "approved stories" --> D
  D -- "migrations" --> B
  D -- "auth / PII changes" --> X
  D -- "build & deploy" --> O
```

## Roster

| Team | Role | Agent | Model | AI-DLC agent it plays | Main stages |
|------|------|-------|-------|-----------------------|-------------|
| - | AI-DLC Steward | `ai-dlc-steward` | opus | conductor support / delivery | all gates |
| Product | Product Leader | `product-leader` | opus | `aidlc-product-lead-agent` | IC, FS, SD, AH |
| Product | Product Owner | `product-owner` | opus | `aidlc-product-agent`, `aidlc-delivery-agent` | RA, US, UG, DL |
| Product | UI/UX Specialist | `product-ux-specialist` | sonnet | `aidlc-design-agent` | RM, RF, FD (UI) |
| Architecture | Architecture Lead | `arch-architecture-lead` | opus | `aidlc-architect-agent` (lead), `aidlc-architecture-reviewer-agent` | FS, DD, UG, CD; architecture reviews |
| Architecture | Software Architect | `arch-software-architect` | opus | `aidlc-architect-agent` | DD, UG, CD, FD, ND |
| Architecture | Cloud Architect | `arch-cloud-architect` | opus | `aidlc-aws-platform-agent`, `aidlc-architect-agent` (infra) | ID, NR, ND, EP, OS |
| Architecture | Security Architect | `arch-security-architect` | opus | `aidlc-devsecops-agent`, `aidlc-compliance-agent` | RA, CD, NR, ND |
| Development | Team Leader | `dev-team-leader` | opus | `aidlc-delivery-agent` | DL, Construction coordination |
| Development | Tech Leader | `dev-tech-leader` | opus | `aidlc-architect-agent` (in-service) | FD, CG review |
| Development | Backend developer | `dev-backend-developer` | sonnet | `aidlc-developer-agent` | CG, BT |
| Development | Frontend developer | `dev-frontend-developer` | sonnet | `aidlc-developer-agent` | CG, BT |
| Development | QA engineer | `dev-qa-engineer` | sonnet | `aidlc-quality-agent` | BT, PV |
| DevOps | Team Leader | `devops-team-leader` | opus | `aidlc-delivery-agent` (infra) | DP, EP, DE, OS |
| DevOps | Tech Leader | `devops-tech-leader` | opus | `aidlc-pipeline-deploy-agent`, `aidlc-operations-agent` | ID, CI, DP, OS |
| DevOps | DevOps engineer | `devops-engineer` | sonnet | `aidlc-pipeline-deploy-agent` | CG (infra), CI, EP, DE |
| DBA | Team Leader | `dba-team-leader` | opus | data delivery coordination | migration gate |
| DBA | Tech Leader | `dba-tech-leader` | opus | `aidlc-architect-agent` (data) | DD, FD, ND |
| DBA | DB developer | `dba-developer` | sonnet | `aidlc-developer-agent` (persistence) | CG, BT |
| Security | Team Leader | `security-team-leader` | opus | `aidlc-compliance-agent` | RA, CD, security gate |
| Security | Tech Leader | `security-tech-leader` | opus | `aidlc-devsecops-agent` | NR, ND (controls), security review |
| Security | Security engineer | `security-engineer` | sonnet | `aidlc-devsecops-agent` | CG, BT, CI |

Team Leaders own **plan, flow and Definition of Done**; the **Architecture team**
owns system-wide decisions (service boundaries, contracts, deployment and security
architecture, ADR approval); Tech Leaders own **design inside their team's scope
and reviews**; developers own **implementation and tests**.

## Routing table (who to ask)

| Topic | First responder | Escalation |
|-------|-----------------|------------|
| "Why / for whom / is it in scope?" | `product-leader` | Anton |
| Stories, acceptance criteria, priority, roadmap | `product-owner` | `product-leader` |
| Screens, flows, a11y, RTL | `product-ux-specialist` | `product-leader` |
| System architecture, service boundaries, events, ADR approval | `arch-architecture-lead` | Anton |
| API / event contracts, CQRS, event sourcing | `arch-software-architect` | `arch-architecture-lead` |
| Deployment topology, cloud target, resilience, observability design | `arch-cloud-architect` | `arch-architecture-lead` |
| Threat model, identity & data-protection architecture | `arch-security-architect` | `arch-architecture-lead` |
| Design inside the Booking service / React app | `dev-tech-leader` | `dev-team-leader` -> Anton |
| Schema, migrations, queries, audit log | `dba-tech-leader` | `dba-team-leader` |
| CI/CD, Docker, logging, health, gateway | `devops-tech-leader` | `devops-team-leader` |
| Auth, roles, PII, rate limiting, scanners | `security-tech-leader` | `security-team-leader` |
| Process, gates, traceability, timebox | `ai-dlc-steward` | Anton |

Invoke an agent explicitly in Claude Code, e.g.
`> Use the dba-tech-leader agent to review the Booking migration`.

## RACI for key deliverables

R = responsible, A = accountable, C = consulted, I = informed. Anton is the final approver (A) at every gate.

| Deliverable | Product | Architecture | Dev | DevOps | DBA | Security | Steward |
|-------------|---------|--------------|-----|--------|-----|----------|---------|
| Vision & bonus selection | R/A* | C | C | C | C | C | I |
| Features plan, stories, roadmap | R | C | C | C | C | C | C |
| System architecture, ADRs, contracts | C | R | C | C | C | C | I |
| Deployment & cloud architecture | I | R | C | C | I | C | I |
| Threat model & security architecture | I | R | C | C | C | C | I |
| Data model & migrations | I | C | C | I | R | C | I |
| Booking API & React app | C | C | R | I | C | C | I |
| CI/CD, Docker, observability | I | C | C | R | I | C | I |
| Security controls: auth, rate limiting, scanners | I | C | C | C | I | R | I |
| Gates, traceability, time tracking, retros | C | C | C | C | C | C | R |

\* accountable up to the human approval at G1.

## Definition of Done

A feature issue is **started** with `pwsh -File scripts/task.ps1 start F-xx` -
Status **In Progress**, *Started At* stamped (steward rule) - and **Done** when:
1. Acceptance criteria are all checked in the issue.
2. Code merged to `main` via a squash-merged PR that links the issue; CI green.
3. Unit tests + integration tests (where API/DB is touched) added and passing;
   coverage did not regress.
4. Migrations reviewed by the DBA team; `db/scripts/booking.sql` regenerated.
5. Security sign-off for auth / input / PII / infra changes.
6. OpenAPI and README / docs updated; `ROADMAP.md` status updated.
7. `pwsh -File scripts/task.ps1 end F-xx` run - Status **Done**, *Ended At* and *Actual (h)* stamped.

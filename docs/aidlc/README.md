# How this project runs AI-DLC

This repository follows the **AWS AI-Driven Development Life Cycle (AI-DLC)**,
using the open-source [`awslabs/aidlc-workflows`](https://github.com/awslabs/aidlc-workflows)
runtime (**v2.11.5**, the current stable release when the project was set up) on
the **Claude Code** harness.

AI-DLC puts AI at the centre of delivery but keeps humans in charge of every
decision: AI proposes a plan, asks clarifying questions, produces artifacts, and
**stops at approval gates**; the human (Anton, acting as Team Leader / product
sponsor) approves, revises or skips. Work is organised in *intents* and
delivered in short *bolts* (hours-to-days cycles instead of multi-week sprints).

## 1. Install the AI-DLC runtime (once per machine)

The runtime (hooks, skills, the 14 built-in `aidlc-*` agents) is installed per
developer machine and is **not committed** - only the project's own knowledge,
memory, agents and artifacts are. On Windows (PowerShell):

```powershell
irm https://github.com/awslabs/aidlc-workflows/releases/latest/download/install.ps1 | iex
./scripts/setup-aidlc.ps1      # = aidlc config --harness claude ; aidlc doctor
```

macOS / Linux / WSL: `curl -fsSL https://github.com/awslabs/aidlc-workflows/releases/latest/download/install.sh | sh`
then `./scripts/setup-aidlc.sh`.

`aidlc config` adds `.claude/skills|tools|hooks|knowledge`, `.claude/settings.json`
and `.claude/agents/aidlc-*.md`. It **does not overwrite** this project's files:
`aidlc/spaces/default/memory/project.md`, the team knowledge under
`aidlc/spaces/default/knowledge/`, or our team agents (`.claude/agents/*` without
the `aidlc-` prefix). Review the generated runtime files before committing
any of them.

## 2. Lifecycle used here

| Phase | AI-DLC stages | What it produces in this repo | Lead team agent |
|-------|---------------|-------------------------------|-----------------|
| 0 Initialization | 0.1-0.3 | AI-DLC state, workspace detection | `ai-dlc-steward` |
| 1 **Ideation** | IC Intent Capture, FS Feasibility, SD Scope Definition, TF Team Formation, RM Rough Mockups, AH Approval Handoff | `docs/product/vision.md`, `docs/teams/README.md`, `docs/product/ux/` | `product-leader` |
| 2 **Inception** | PD Practices Discovery, RA Requirements Analysis, US User Stories, RF Refined Mockups, DD Domain Design, UG Units Generation, CD Contract Design, DL Delivery Planning | `docs/product/features-plan.md`, `docs/product/roadmap.md`, `docs/architecture/*`, `docs/api/openapi.yaml`, GitHub milestones + issues | `product-owner`, `arch-architecture-lead` + architects, `dba-tech-leader`, `security-tech-leader` |
| 3 **Construction** (per unit / bolt) | FD Functional Design, NR/ND NFR Req/Design, ID Infra Design, CG Code Generation, BT Build & Test, CI Pipeline | `src/`, `frontend/`, `tests/`, migrations, `.github/workflows/` | `dev-team-leader` + developers, `dba-*`, `devops-*`, `security-*` |
| 4 **Operation** | DP Deployment Pipeline, EP Env Provisioning, DE Deploy Execution, OS Observability, PV Performance Validation, FO Feedback & Optimisation | `docker-compose.yml`, release, `docs/quality/*`, retros | `devops-team-leader`, `dev-qa-engineer` |

**Scope for the assessment:** the whole product is one AI-DLC intent run with
scope **`mvp`** (Ideation IC/FS/SD/RM -> full Inception -> full Construction).
Bonus milestones run as further intents with scope `feature`, `infra` or
`security-patch`; fixes use `bugfix`.

```text
/aidlc mvp Build the Priority Hospitality hotel booking platform described in docs/product/vision.md
```

The vision document (`docs/product/vision.md`) is the Intent Capture input; the
technical environment (`aidlc/spaces/default/knowledge/aidlc-shared/technical-environment.md`)
is read by every stage, and `project.md` holds the rules every stage applies.

## 3. Approval gates (human-in-the-loop)

| Gate | Exit criteria | Approver |
|------|---------------|----------|
| G1 Ideation -> Inception | Vision, scope in/out, bonus selection, team formation | Anton |
| G2 Inception -> Construction | Stories + acceptance criteria, units & order, OpenAPI draft, data model, threat model, delivery plan (milestones/issues) | Anton |
| G3 per unit (bolt) | Code + tests green in CI, DBA/Security sign-off where relevant, docs/OpenAPI updated | Anton (PR review) |
| G4 Submission | Clean-clone `docker compose up`, README verified, coverage + architecture diagram, retro | Anton |

The `ai-dlc-steward` agent prepares each gate (status -> decision needed -> next
owner) and never approves on the human's behalf.

## 4. Traceability chain

`R-xx / B-xx` (requirements) -> `F-xx` (feature, `docs/product/features-plan.md`)
-> GitHub issue `[F-xx]` in milestone `Mx` -> branch `feature/F-xx-*` -> PR
(`Closes #n`) -> tests -> `ROADMAP.md` status.

## 5. Where AI-DLC artifacts live

- `aidlc/spaces/default/intents/<record>/` - stage artifacts and audit trail
  written by the runtime once `/aidlc` runs (committed; local state files are
  ignored by `.gitignore`).
- `aidlc/spaces/default/memory/project.md` - project rules (Forbidden / Mandated / Decided).
- `aidlc/spaces/default/knowledge/aidlc-shared/` - knowledge every stage reads.
- `docs/aidlc/retros/` - milestone retrospectives (learning loop).

## 6. Setup log

| Date | Step | Stage |
|------|------|-------|
| 2026-12-06 | Repo prepared for AI-DLC 2.11.5 on Claude Code; agent teams defined | 0 Initialization / 1.5 Team Formation |
| 2026-12-06 | Product team produced vision, features plan, roadmap (pending G1/G2 approval) | 1.1-1.4, 2.3, 2.9 |
| 2026-12-06 | Task start/end protocol (In Progress + Started At / Done + Ended At) added to the steward; Architecture team added | 1.5 Team Formation |
| 2026-12-06 | **G1 approved by Anton** (vision, scope, team formation) - Ideation -> Inception | Gate G1 |
| 2026-12-06 | Architecture team drafted solution architecture (F-32): services, contracts, deployment, threat model, ADRs (pending G2) | 2.6 DD, 2.7 UG, 2.8 CD |
| 2026-12-06 | F-32 architecture merged (PR #48) | 2.6-2.8 |
| 2026-12-06 | **G2 approved by Anton** (architecture decisions D-01..D-24, ADRs 0001-0020 accepted, residual risks accepted) - Inception -> Construction | Gate G2 |

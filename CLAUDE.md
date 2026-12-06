# Priority Hospitality - Hotel Booking Platform

Take-home assessment (Team Leader position): a hotel booking platform with a
.NET / EF Core **Booking microservice** and a **React** frontend, delivered with
the **AWS AI-DLC** process by agent-based teams.

## Read first
- Requirements: `docs/assignment/requirements.md` (`R-xx` mandatory, `B-xx` bonus)
- Vision: `docs/product/vision.md` - Features: `docs/product/features-plan.md`
- Roadmap: `docs/product/roadmap.md` (plan) and `ROADMAP.md` (live status)
- Process: `docs/aidlc/README.md` - Teams & routing: `docs/teams/README.md`
- Stack & prohibitions: `aidlc/spaces/default/knowledge/aidlc-shared/technical-environment.md`
- Project rules: `aidlc/spaces/default/memory/project.md`

## Ground rules
- Follow AI-DLC: no Construction without approved Inception artifacts; stop at
  approval gates for the human. Use the `ai-dlc-steward` agent to check gates.
- Route work to the team agents in `.claude/agents/` (see routing table).
- Mandatory scope (milestones M0-M3) before bonuses (M4-M7).
- Every change: issue `[F-xx]` -> `feature/F-xx-*` branch -> PR (`Closes #n`) ->
  squash merge. Conventional Commits.
- Task start: `pwsh -File scripts/task.ps1 start F-xx` (In Progress + Started At).
  Task end: `pwsh -File scripts/task.ps1 end F-xx` (Done + Ended At + Actual).
- EF Core migrations are committed and never edited after merge.
- No secrets in the repo; `.env.example` only.

## Layout (target)
```
src/Booking.Domain | Booking.Application | Booking.Infrastructure | Booking.Api
tests/Booking.UnitTests | Booking.IntegrationTests
frontend/            React + TypeScript (Vite)
db/scripts/          idempotent SQL generated from migrations
docs/                product, architecture, api, quality, security, aidlc
aidlc/               AI-DLC space: memory, knowledge, intents
```

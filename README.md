# Priority Hospitality - Hotel Booking Platform

[![CI](https://github.com/anton-asnitsky/priority-hospitality-assessment/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/anton-asnitsky/priority-hospitality-assessment/actions/workflows/ci.yml)

Take-home assessment for Priority Hospitality: a hotel booking platform with a
**.NET / EF Core Booking microservice** and a **React** frontend, delivered with
the **AWS AI-Driven Development Life Cycle (AI-DLC)** by agent-based teams.

> **Status:** project set up; Ideation/Inception artifacts awaiting approval.
> Track progress in [ROADMAP.md](ROADMAP.md).

## Project map
| What | Where |
|------|-------|
| Requirements (normalised, traceable) | [docs/assignment/requirements.md](docs/assignment/requirements.md) |
| Business intent & vision | [docs/product/vision.md](docs/product/vision.md) |
| Features plan (epics, stories, acceptance criteria) | [docs/product/features-plan.md](docs/product/features-plan.md) |
| Roadmap & time management strategy | [docs/product/roadmap.md](docs/product/roadmap.md) |
| Live roadmap tracker | [ROADMAP.md](ROADMAP.md) / [GitHub milestones](https://github.com/anton-asnitsky/priority-hospitality-assessment/milestones) / [GitHub Project board](https://github.com/users/anton-asnitsky/projects/3) |
| UX flows & wireframes | [docs/product/ux/](docs/product/ux/README.md) |
| AI-DLC process, gates, setup | [docs/aidlc/README.md](docs/aidlc/README.md) |
| Agent teams, RACI, Definition of Done | [docs/teams/README.md](docs/teams/README.md) |
| Agent definitions | [.claude/agents/](.claude/agents) |
| Tech stack & rules (AI-DLC knowledge/memory) | [aidlc/spaces/default/](aidlc/spaces/default) |

## Tech stack (proposed)
.NET 10 · ASP.NET Core · EF Core 10 · PostgreSQL 18 · React 19 + TypeScript + Vite ·
xUnit + Testcontainers · Vitest + Playwright · Docker Compose · GitHub Actions.

## Continuous integration
Every pull request to `main` and every push to `main` runs [`.github/workflows/ci.yml`](.github/workflows/ci.yml):

| Job | What it does |
|-----|--------------|
| `changes` | Detects which stacks exist (a .NET solution at the root, `frontend/package-lock.json`) |
| `backend` | `dotnet restore`, `dotnet format --verify-no-changes`, build with warnings as errors, `dotnet test` with coverlet; uploads `coverage-backend` |
| `frontend` | `npm ci`, `lint`, `typecheck`, `test:coverage`, `build`; uploads `coverage-frontend` |
| `contracts-lint` | Redocly CLI lint of `docs/api/openapi.yaml` and `asyncapi validate` of `docs/api/asyncapi.yaml` (tools pinned in `tools/contracts`) |
| `ci-gate` | Aggregates all jobs; **the only required status check on `main`** |

A stack job is skipped (and counts as passed) until that stack exists, so the
required check always reports. Run the contract lint locally with
`cd tools/contracts && npm ci && npm run lint`.

## Getting started
Setup instructions arrive with milestone **M0 Foundation** (issues #1-#3).
To work on the project with AI-DLC in Claude Code:

```powershell
irm https://github.com/awslabs/aidlc-workflows/releases/latest/download/install.ps1 | iex
./scripts/setup-aidlc.ps1
claude   # then: /aidlc mvp Build the platform described in docs/product/vision.md
```

## License
MIT - see [LICENSE](LICENSE).

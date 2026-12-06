# ADR-0011: Deployment topology (Docker Compose) and reference cloud target (AWS ECS Fargate)

- **Status:** Proposed - awaiting gate G2
- **Date:** 2026-12-06
- **Deciders:** arch-architecture-lead, arch-cloud-architect (author), devops-tech-leader, dba-tech-leader; approval: Anton (human)
- **Traces:** S-08, B-01, B-04, B-24 - F-03, F-40, F-41, F-43 - [deployment view](../deployment.md)

## Context
Reviewers must be able to run the solution from a clean clone with one command. The mandatory scope (M0-M3) needs only PostgreSQL, the Booking API and the React SPA. The bonus scope (M4-M7, all 25 bonuses) adds a gateway, Redis, RabbitMQ, Mailpit, a pricing service, a notification worker and an observability stack. Project rules forbid paid cloud resources without a human decision, but a senior submission should show how the system would run in production, without a rewrite.

## Decision drivers
1. One command, clean clone, a laptop with Docker, < 5 min to a running stack (vision success metric).
2. Mandatory scope runs on its own; bonuses can be switched on without editing files.
3. Same images and configuration contract locally, in CI and in a cloud.
4. Cloud migration requires **configuration only, no code change**.
5. Low operational surface and cost for a small team and a small footprint.
6. Clear story for reviewers (Priority Hospitality, Israel; AWS and Azure both plausible).

## Considered options

### Local / assessment topology
| Option | Pros | Cons |
|--------|------|------|
| **Docker Compose with profiles** | Ubiquitous; `docker compose up`; health-gated `depends_on`; profiles map 1:1 to milestones; same file in CI | Single host; no autoscaling (not needed locally) |
| .NET Aspire AppHost | Excellent dev dashboard and service wiring | Needs the .NET SDK on the reviewer machine; orchestration in C#, not a deployable artifact; frontend/k6 integration less direct |
| Local Kubernetes (kind / k3d + Helm) | Production-like | Heavy setup for reviewers; slower startup; much more YAML than value at this size |

### Reference cloud target
| Option | Pros | Cons |
|--------|------|------|
| **AWS ECS Fargate + RDS + ElastiCache + Amazon MQ + SES + CloudFront/S3 + Secrets Manager + ADOT** | Serverless containers, no cluster to run; every compose service has a managed 1:1 counterpart, including RabbitMQ (Amazon MQ), so no transport change; Service Connect keeps compose DNS names; mature GitHub OIDC + ECS deploy actions | Amazon MQ is the costliest item; AWS-specific IaC |
| Azure Container Apps + PostgreSQL Flexible + Azure Managed Redis + Service Bus + ACS Email + Key Vault + App Insights | Very fast to start; KEDA scaling built in; good .NET affinity | No managed RabbitMQ: needs a self-hosted broker or a MassTransit transport switch (config-selectable, but more to test) |
| Kubernetes (EKS / AKS) + Helm | Portable, rich ecosystem, standard at scale | Control-plane cost (~$73/month on EKS) and ops burden (upgrades, ingress, CNI, secrets operators) not justified for 4 services; slows delivery of the assessment |
| PaaS per service (App Runner / App Service) | Simplest | Weak fit for a worker plus internal-only services; private networking and per-service scaling are less flexible |

## Decision outcome
1. **Assessment topology: Docker Compose with profiles.** Default profile = `db`, `migrate`, `booking-api`, `frontend`. Profiles `gateway`, `cache`, `messaging`, `pricing`, `observability`, `aspire`, `loadtest`, plus `full` (all bonus services). `docker compose up` gives the mandatory stack; `docker compose --env-file deploy/full.env up` gives the full stack. Networks: `edge` (published), `internal`, `observability`, with dev ports bound to loopback only. Every service has a health check and a resource limit.
2. **Capabilities are activated by configuration presence** (Redis connection, broker host, pricing URL, OTLP endpoint). An empty value means an in-process fallback. This is what makes "config only" true for every environment.
3. **Reference cloud target: AWS ECS Fargate** (documentation only) with the 1:1 mapping, a cost estimate (~$250/month for a single-AZ demo, ~$130 cost-optimised, ~$550-650 HA) and CI/CD promotion by image digest from GHCR, as described in the deployment view section 9. The Azure equivalent is documented as a column, not designed in depth.
4. **No Kubernetes now.** The container contract (env config, `/health/live|ready`, stdout logs, OTLP, stateless, non-root, port 8080) is Kubernetes-ready. A Helm chart is a later option if the platform grows beyond roughly 10 services or needs multi-tenant scheduling.

## Consequences
- **Positive:** reviewers get a one-command run; milestones are switched on independently; images are promoted unchanged across environments; the cloud story is concrete (diagram, mapping, cost, failure modes) at zero spend.
- **Negative:** compose cannot show autoscaling or AZ failure; these are argued on paper. Optional `depends_on` needs Compose v2.20+ (documented in README prerequisites). Committed `deploy/full.env` must stay free of secrets (gitleaks enforces this).
- **Follow-ups:** IaC (Terraform or CDK) only if Anton approves a real deploy (open question Q2). The DBA confirms the one-shot `migrate` container (Q6). Pin image versions and digests in F-40.

## Links
- [Deployment view](../deployment.md) sections 2, 3, 9, 10
- ADR-0010 gateway, ADR-0012 observability, ADR-0013 caching
- ADR-0003..0009 service decomposition and contracts (software architect)

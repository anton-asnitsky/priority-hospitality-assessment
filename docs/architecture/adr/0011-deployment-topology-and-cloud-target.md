# ADR-0011: Deployment topology (Docker Compose) and reference cloud target (AWS ECS Fargate)

- **Status:** Accepted (G2, 2026-12-06) - decision 4 amended by D-20 (local Kubernetes option B, [ADR 0020](0020-local-kubernetes-with-terragrunt.md), delivered after M5 - D-24); cloud documentation only (D-06); ECS reference + EKS variant (D-21); opt-in `viewer` profile (D-19)
- **Date:** 2026-12-06
- **Deciders:** arch-architecture-lead, arch-cloud-architect (author), devops-tech-leader, dba-tech-leader; approval: Anton (human)
- **Traces:** S-08, B-01, B-04, B-24 - F-03, F-40, F-41, F-43 - [deployment view](../deployment.md)

## Context
Reviewers must be able to run the solution from a clean clone with one command. The mandatory scope (M0-M3) needs only PostgreSQL, the Booking API and the React SPA. The bonus scope (M4-M7, all 25 bonuses) adds a gateway, Redis, RabbitMQ, Mailpit, a pricing service, a notification worker and an OpenTelemetry collector (files first, Datadog optional - [ADR 0012](0012-observability-opentelemetry.md)). Project rules forbid paid cloud resources without a human decision, but a senior submission should show how the system would run in production, without a rewrite.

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
| Local Kubernetes (kind / k3d + Helm) | Production-like | Heavy setup for reviewers; slower startup; much more YAML than value at this size. **Update 2026-12-06:** not as the default, but added by Anton's decision (D-20) as an **optional second path** next to Compose - see [ADR 0020](0020-local-kubernetes-with-terragrunt.md) |

### Reference cloud target
| Option | Pros | Cons |
|--------|------|------|
| **AWS ECS Fargate + RDS + ElastiCache + Amazon MQ + SES + CloudFront/S3 + Secrets Manager + OTel collector (contrib; Datadog optional, CloudWatch otherwise)** | Serverless containers, no cluster to run; every compose service has a managed 1:1 counterpart, including RabbitMQ (Amazon MQ), so no transport change; Service Connect keeps compose DNS names; mature GitHub OIDC + ECS deploy actions | Amazon MQ is the costliest item; AWS-specific IaC |
| Azure Container Apps + PostgreSQL Flexible + Azure Managed Redis + Service Bus + ACS Email + Key Vault + App Insights | Very fast to start; KEDA scaling built in; good .NET affinity | No managed RabbitMQ: needs a self-hosted broker or an Azure Service Bus adapter behind our `IMessageTransport` seam (config-selectable via `Messaging__Transport`, but one more adapter to write and test - [ADR 0006](0006-async-messaging-with-outbox.md)) |
| Kubernetes (EKS / AKS) + Helm | Portable, rich ecosystem, standard at scale | Control-plane cost (~$73/month on EKS) and ops burden (upgrades, ingress, CNI, secrets operators) not justified for 4 services; slows delivery of the assessment |
| PaaS per service (App Runner / App Service) | Simplest | Weak fit for a worker plus internal-only services; private networking and per-service scaling are less flexible |

## Decision outcome
1. **Assessment topology: Docker Compose with profiles.** Default profile = `db`, `migrate`, `booking-api`, `frontend`. Profiles `gateway`, `cache`, `messaging`, `pricing`, `analytics` (M6), `loyalty` (M7), `observability` (OTel collector writing telemetry files - [ADR 0012](0012-observability-opentelemetry.md)), `loadtest`, plus `full` (all bonus services). The optional Datadog exporter is switched on by the overlay file `deploy/observability/compose.datadog.yaml` plus a `DD_API_KEY` secret, never by default (human decision D-07, 2026-12-06). An opt-in profile `viewer` (Aspire dashboard, loopback-only, with the overlay `deploy/observability/compose.viewer.yaml`) gives a live local view fed by the same collector (D-19, G2 2026-12-06); it is not part of `full`. Schema changes run only in the one-shot `migrate` container (EF Core bundle, DDL owner role) before the APIs start - never on API startup; the same image is the one-off ECS task in the pipeline. `docker compose up` gives the mandatory stack; `docker compose --env-file deploy/full.env up` gives the full stack. Networks: `edge` (published), `internal`, `observability`, with dev ports bound to loopback only. Every service has a health check and a resource limit.
2. **Capabilities are activated by configuration presence** (Redis connection, broker host, pricing URL, OTLP endpoint, collector config fragments). An empty value means an in-process fallback. This is what makes "config only" true for every environment.
3. **Reference cloud target: AWS ECS Fargate** (documentation only) with the 1:1 mapping, a cost estimate (~$265/month for a single-AZ demo, ~$145 cost-optimised, ~$580-680 HA) and CI/CD promotion by image digest from GHCR, as described in the deployment view section 9. The Azure equivalent is documented as a column, not designed in depth. **EKS** is documented as a variant that continues deployment option B (deployment view 9.7, ~$315/month); keeping ECS as the reference was **decided by Anton at G2, 2026-12-06 (D-21)**, and the whole cloud target stays documentation only (**D-06**).
4. **Compose is deployment option A and stays the default** (amended 2026-12-06). Kubernetes is **not** the assessment's default orchestrator, but by Anton's decision D-20 a **local Kubernetes option B** (kind + Terragrunt + OpenTofu + Helm) ships alongside Compose for reviewers who prefer it, delivered after M5 (D-24) - [ADR 0020](0020-local-kubernetes-with-terragrunt.md), deployment view section 10. It reuses the container contract unchanged (env config, `/health/live|ready`, stdout logs, OTLP, stateless, non-root, port 8080), the same images, env names and service DNS names; the profiles above map 1:1 to its Terragrunt units and Helm values. Mandatory scope never depends on it.

## Consequences
- **Positive:** reviewers get a one-command run; milestones are switched on independently; images are promoted unchanged across environments; the cloud story is concrete (diagram, mapping, cost, failure modes) at zero spend.
- **Negative:** compose cannot show autoscaling or AZ failure; these are argued on paper. Optional `depends_on` needs Compose v2.20+ (documented in README prerequisites). Committed `deploy/full.env` and `deploy/observability.env` must stay free of secrets, including Datadog keys (gitleaks enforces this).
- **Follow-ups:** No cloud IaC now - Anton decided at G2 (D-06, [architecture overview](../README.md#decisions-requiring-anton-at-g2)) that the cloud target is documentation only; if a real deploy is ever approved it uses the Terragrunt + OpenTofu toolchain of option B rather than CDK ([ADR 0020](0020-local-kubernetes-with-terragrunt.md)). One-shot `migrate` container: ruled by the Architecture Lead with `dba-tech-leader` consulted (was Q6); option B runs the same image as a Helm hook Job. Pin image versions and digests in F-40; option B (F-47, after M5) consumes the same pins.

## Links
- [Deployment view](../deployment.md) sections 2, 3, 9, 10 (option B)
- [ADR 0020](0020-local-kubernetes-with-terragrunt.md) local Kubernetes option B
- [ADR 0010](0010-api-gateway-yarp.md) gateway, [ADR 0012](0012-observability-opentelemetry.md) observability, [ADR 0013](0013-availability-caching-redis.md) caching
- [ADR 0004](0004-service-decomposition-and-evolution.md) service decomposition, [ADR 0006](0006-async-messaging-with-outbox.md) messaging, [ADR 0014](0014-identity-and-access.md) token signing and service trust

# ADR-0020: Local Kubernetes deployment option with Terragrunt and OpenTofu/Terraform

- **Status:** Accepted (G2, 2026-12-06) - option decided by Anton (D-20); D-21 ECS reference + EKS variant, D-22 OpenTofu, D-23 `k8s-smoke` cadence as recommended; **D-24 deviates: F-47 is delivered after M5, not in M4**
- **Date:** 2026-12-06 (amended at G2 the same day)
- **Deciders:** Anton (human, decision driver below), arch-architecture-lead (approver), arch-cloud-architect (author), devops-tech-leader (implements), arch-security-architect (cluster, IaC state and supply-chain threats), dba-tech-leader (consulted: database in the cluster, migrate Job)
- **Traces:** B-01, B-04, B-24, S-08 - F-40, F-41, F-43, F-64, **F-47 (new feature, after M5 - D-24)** - [deployment view](../deployment.md) section 10
- **Decision driver:** human decision 2026-12-06 - **"Deployment: Let's add another deployment option with a locally running K8S cluster and Terragrunt/Terraform IaaC. It will live alongside with Docker Compose option and will let the reviewer decide which one to take."**

## Context and problem statement

[ADR 0011](0011-deployment-topology-and-cloud-target.md) made Docker Compose
with profiles the assessment topology and said "no Kubernetes now". Anton
decided to add a **second, optional** deployment path: a local Kubernetes
cluster provisioned with Terragrunt and Terraform-compatible IaC. The reviewer
picks one of the two paths.

The new path must not weaken what ADR 0011 guarantees: one command from a
clean clone, mandatory scope runs on its own, the same images and configuration
contract everywhere, and **no application code change** between environments.
It also has to work on Anton's machine: Windows, Docker Desktop, repository
under `D:\Git`.

## Decision drivers

1. **Human decision (2026-12-06):** local Kubernetes + Terragrunt/Terraform IaC, alongside Compose; reviewer's choice.
2. **Compose stays the default** and the source of truth for the mandatory stack; option B must never block M0-M3.
3. **Same container images, same env-var names and values** (12-factor), same health endpoints; Kubernetes-specific wiring lives only in IaC and chart values.
4. One command per path, from a clean clone, on Windows, macOS and Linux.
5. Laptop-sized: core path under ~3 GiB, full path under ~6 GiB of Docker memory.
6. Security parity with Compose: the `edge` / `internal` / `observability` split is enforced (NetworkPolicy), no secrets in the repo or in plain IaC state shared by mistake.
7. A credible bridge to a real cloud cluster (same modules and charts, different environment), without paid resources.
8. Pinned, licence-clean, maintained components (no retired or vendor-restricted dependencies).

## Verified facts this ADR relies on (checked 2026-12-06)

| Fact | Consequence | Source |
|------|-------------|--------|
| **kind** v0.33.0 is the latest release (Aug 2026), default node image `kindest/node:v1.37.0` pinned by digest | Pin kind and the node image digest | [kind releases](https://github.com/kubernetes-sigs/kind/releases) |
| kind ships "out-of-the-box support for network policy via sigs.k8s.io/kube-network-policies" since **v0.24.0**; kindnet implements NetworkPolicy (and AdminNetworkPolicy) with first-packet inspection | NetworkPolicies that mirror the compose networks are **enforced** on the default kind CNI - no Calico/Cilium needed | [kind releases](https://github.com/kubernetes-sigs/kind/releases), [kindnet network policies](https://kindnet.sigs.k8s.io/docs/user/network-policies/) |
| minikube's default CNI does **not** enforce NetworkPolicy; `--cni calico` is required | minikube needs an extra CNI to meet driver 6 | [minikube network policy](https://minikube.sigs.k8s.io/docs/handbook/network_policy/) |
| k3s enables an embedded kube-router network policy controller, Traefik and ServiceLB by default; k3s 1.37 bundles Traefik 3.7 and Gateway API CRDs | k3d is lighter and policy-capable, but brings its own ingress that we would disable | [k3s networking services](https://docs.k3s.io/networking/networking-services), [K3s 1.37 release](https://docs.k3s.io/blog/2026/09/10/K3s-1.37-release) |
| On Docker Desktop (Windows/macOS) kind node IPs are not reachable from the host; use `extraPortMappings`, cloud-provider-kind or a proxy. WSL2 guidance: >= 8 GB memory for the VM | Edge ports are published with `extraPortMappings`; prerequisites state 8 GB for Docker | [kind known issues](https://kind.sigs.k8s.io/docs/user/known-issues/), [kind on WSL2](https://kind.sigs.k8s.io/docs/user/using-wsl2/) |
| cloud-provider-kind implements Gateway API and Ingress, but on Windows/macOS must run as an **administrator / sudo host process** and calls itself "very alpha" | Not used for the one-command path | [cloud-provider-kind](https://github.com/kubernetes-sigs/cloud-provider-kind), [kind ingress](https://kind.sigs.k8s.io/docs/user/ingress/) |
| **Ingress NGINX** (community controller) had best-effort maintenance until **March 2026**; since then no releases, bug fixes or security patches. Kubernetes recommends Gateway API or another controller | ingress-nginx is excluded | [Kubernetes blog, 2025-11-11](https://www.kubernetes.io/blog/2025/11/11/ingress-nginx-retirement/), [Steering/SRC statement, 2026-01-29](https://www.kubernetes.io/blog/2026/01/29/ingress-nginx-statement/) |
| **Envoy Gateway** 1.10 released 2026-11-05, supported to 2027-05-05; quarterly minors with 6 months support; 1.9 bundles Gateway API CRDs v1.6.1 | Chosen implementation **if** a Gateway API edge is enabled (optional unit) | [Envoy Gateway releases](https://gateway.envoyproxy.io/news/releases/), [Envoy Gateway 1.9](https://gateway.envoyproxy.io/news/releases/v1.9/) |
| **Terragrunt** 1.0 shipped Stacks GA; 1.1 (2026-07-02) adds stack dependencies and a default content-addressable store; latest seen 1.1.4. CLI is `terragrunt run --all <cmd>` | Pin Terragrunt 1.1.x; explicit units (stacks optional later) | [Terragrunt 1.1](https://www.gruntwork.io/blog/terragrunt-1-1-released), [Terragrunt 1.0](https://www.gruntwork.io/blog/terragrunt-1-0-released), [releases](https://github.com/gruntwork-io/terragrunt/releases) |
| **Terraform** is BSL 1.1 since Aug 2023 (HashiCorp acquired by IBM in 2025); **OpenTofu** is MPL-2.0 under the Linux Foundation; same HCL, state format and largely the same providers (OpenTofu 1.13.2 / Terraform 1.17.0 as of 2026-10-27) | Either binary can run the same modules; licence and features decide | [Encore comparison, 2026](https://encore.dev/articles/opentofu-vs-terraform-2026) (vendor-authored; facts cross-checked with the OpenTofu releases below) |
| OpenTofu 1.7 added **client-side state and plan encryption**; 1.11 (2025-12-09) added ephemeral values and write-only attributes | Local `*.tfstate` holding generated passwords can be encrypted at rest | [OpenTofu 1.7](https://opentofu.org/blog/opentofu-1-7-0/), [OpenTofu 1.11](https://opentofu.org/blog/opentofu-1-11-0) |
| Current Terragrunt releases default to `tofu`; `TG_TF_PATH` / `terraform_binary` select the binary | One root setting, overridable per machine | [How to configure Terragrunt for OpenTofu (secondary source)](https://oneuptime.com/blog/post/2026-03-20-terragrunt-configure-opentofu/view) |
| **Helm 4.0** released Nov 2025; Helm 3 bug fixes ended 2026-09-09, security fixes end **2027-02-10** | Helm 4 CLI for lint/template; Terraform `helm` provider 3.x for apply | [Helm 3 EOL](https://helm.sh/blog/helm-v3-end-of-life), [Helm provider releases](https://github.com/hashicorp/terraform-provider-helm/releases) |
| **Bitnami** (Broadcom): from 2025-09-29 the free catalog shrank to a limited set of latest-tag dev images; older Debian images moved to a no-update "Bitnami Legacy" archive; hardened images are paid. Helm itself is unaffected | **No Bitnami charts or images.** Use official upstream images (`postgres`, `redis`, `rabbitmq`, `axllent/mailpit`, `otel/...`) | [The New Stack](https://thenewstack.io/broadcom-ends-free-bitnami-images-forcing-users-to-find-alternatives/), [CNCF on Helm](https://www.cncf.io/blog/2025/09/24/cncfs-helm-project-remains-fully-open-source-and-unaffected-by-recent-vendor-deprecations/), [Broadcom](https://community.broadcom.com/blogs/beltran-rueda-borrego/2025/08/18/how-to-prepare-for-the-bitnami-changes-coming-soon) |
| **CloudNativePG** 1.30.0 (2026-07-06), default PostgreSQL 18.4, supports Kubernetes 1.36; minor lines EOL quickly (1.28 EOL 2026-06-30) | Strong operator, but another fast-moving component to pin; uses its own PostgreSQL images | [CloudNativePG 1.30.0](https://www.postgresql.org/about/news/cloudnativepg-1300-released-3337/) |
| **RabbitMQ Cluster Operator** is MPL-2.0, deploys RabbitMQ 4.3.x by default, needs Kubernetes >= 1.31 and **cert-manager** from operator 2.20 | Extra operator + cert-manager for one single-node broker | [rabbitmq/cluster-operator](https://github.com/rabbitmq/cluster-operator) |
| **OpenTelemetry Collector Helm chart** supports `deployment`, `daemonset`, `statefulset` modes; image repository is a value | Use the official chart (no operator, no cert-manager) with our pinned contrib image | [OTel collector chart](https://opentelemetry.io/docs/platforms/kubernetes/helm/collector/) |

## Considered options

### 1. Local cluster

| Option | Pros | Cons |
|--------|------|------|
| **kind (chosen)** | Upstream Kubernetes conformance (used by Kubernetes CI); works on Docker Desktop on Windows/macOS and native Docker on Linux; default CNI **enforces NetworkPolicy** since v0.24; `kind load docker-image` side-loads locally built images; Terraform provider `tehcyx/kind` creates the cluster from HCL; `helm/kind-action` and plain `kind` work on GitHub-hosted runners | Control plane ~0.6-0.9 GiB; no built-in LoadBalancer on Docker Desktop (we use `extraPortMappings` + NodePort) |
| k3d (k3s in Docker) | Lightest; network policy controller, Traefik and ServiceLB built in | Bundled Traefik duplicates YARP and must be disabled; Terraform provider is community-maintained with a smaller user base; k3s differs from upstream in packaging (SQLite/kine, embedded components) |
| minikube | Mature, many add-ons, multiple drivers | Default CNI does not enforce NetworkPolicy (needs `--cni calico`); heavier; driver differences on Windows (Hyper-V vs Docker) make "one command" less predictable |
| Docker Desktop built-in Kubernetes | Zero extra tool on Windows/macOS | Not available on Linux CI runners; not scriptable from Terraform; version tied to Docker Desktop |

### 2. IaC binary under Terragrunt

| Option | Pros | Cons |
|--------|------|------|
| **OpenTofu (chosen, D-22)** | MPL-2.0, Linux Foundation; **state encryption** (1.7+) protects the local state that holds generated passwords; Terragrunt's default binary; `opentofu/setup-opentofu` action for CI | Smaller ecosystem of paid tooling (irrelevant here); a reviewer with only `terraform` installed must set one variable |
| Terraform (supported, not default) | Most familiar name; HCP integration | BSL 1.1 (fine for our use, but not open source); no client-side state encryption, so local state is plaintext; Terraform Stacks are HCP-centric and not needed under Terragrunt |

The modules use only syntax common to both. The single OpenTofu-only element, the
`encryption` block, is generated by `root.hcl` only when the binary is `tofu`, so
`TG_TF_PATH=terraform terragrunt run --all apply` still works (with plaintext
local state and a warning).

### 3. Application manifests

| Option | Pros | Cons |
|--------|------|------|
| **One umbrella Helm chart `hotel` with a shared library chart (chosen)** | One `values.yaml` switch per compose profile (`pricing.enabled`, ...); one `_dotnet-service.tpl` renders Deployment, Service, probes, security context, ServiceAccount and NetworkPolicy for every .NET service, so adding a service is ~20 lines of values; pre-install/pre-upgrade hook for `migrate`; native `helm_release` in Terraform with atomic rollback; `helm lint` + `helm template` + kubeconform in CI | Go templating is less readable than plain YAML; one release means one rollback unit |
| One chart per service | Independent releases | 8-9 near-identical charts; profile wiring spread over many releases; more Terragrunt units |
| Kustomize base + overlays | Plain YAML, built into kubectl | No conditionals: 7 profiles x environments become many overlays; no hook ordering for `migrate`; Terraform needs a community `kustomization` provider |
| Plain manifests via `kubernetes_manifest` | No templating layer | Verbose HCL, CRD planning pitfalls, poor diff for reviewers |

### 4. Stateful and platform components

| Component | Options considered | Chosen | Why |
|-----------|-------------------|--------|-----|
| PostgreSQL 18 | CloudNativePG operator; Bitnami chart; **plain StatefulSet with the official image** | Plain single-replica StatefulSet, `postgres:18-alpine` (same image and tag as compose), the **same** `db/init/01-create-databases.sh` mounted from a ConfigMap, PVC on kind's default StorageClass | Parity with compose (same image, same init script, same roles); the cloud target uses a managed database (RDS) anyway, so operator features (HA, backups, failover) would not transfer; one less fast-moving component. CNPG is the documented upgrade path if in-cluster HA is ever wanted. Bitnami excluded (catalog changes) |
| RabbitMQ 4 | Cluster Operator (+ cert-manager); Bitnami; **plain StatefulSet** | Plain single-replica StatefulSet, `rabbitmq:4-management-alpine`, users/vhost/permissions from a definitions file (Secret) | Same broker topology contract as compose ([ADR 0006](0006-async-messaging-with-outbox.md)); operator + cert-manager would add ~2 components for one node. Cloud uses Amazon MQ |
| Redis 8 | Bitnami chart; **Deployment** | Deployment, `redis:8-alpine`, `maxmemory 96mb`, `allkeys-lru`, no volume, ACL password from a Secret | It is a cache; cold start is valid ([ADR 0013](0013-availability-caching-redis.md)) |
| Mailpit | Community chart; **own template** | Deployment, `axllent/mailpit` (pinned) | No official chart; 30 lines of template |
| OTel collector | OpenTelemetry Operator (CRDs, webhooks, cert-manager); **official collector Helm chart** | Official chart in `mode: deployment`, 1 replica, our pinned **contrib** image, config from the **same fragment files** as compose | No operator needed: apps push OTLP (no auto-instrumentation injection, no node log scraping), so DaemonSet mode is not needed either |
| Edge (north-south) | ingress-nginx (retired); cloud-provider-kind Gateway (admin host process, alpha); Traefik; Cilium Gateway (replaces the CNI); NGINX Gateway Fabric; **Envoy Gateway**; **no in-cluster proxy in front of YARP** | **Default: YARP `gateway` and `frontend` as NodePort Services published by kind `extraPortMappings` on `127.0.0.1:8080` / `127.0.0.1:3000`. Optional `edge` unit: Envoy Gateway + Gateway API (`Gateway`, `HTTPRoute` -> `gateway` Service)** | YARP is the application gateway ([ADR 0010](0010-api-gateway-yarp.md)); a second L7 proxy by default would add a hop, ~250 MiB and a second place for forwarded-header trust. The optional Envoy Gateway unit plays the role the ALB plays in the cloud (TLS termination, one Gateway object), keeps Gateway API visible for reviewers who want it, is CNI-agnostic and runs fully in-cluster (no admin process on Windows) |
| Images | Local registry container; **`kind load docker-image`**; GHCR pull | Default `image_source = local`: `docker compose build` (same Dockerfiles and tags `ghcr.io/${GHCR_OWNER:-local}/<svc>:${TAG}`) then `kind load docker-image`; `image_source = ghcr`: pull released images **by digest** from GHCR | No registry container to run or trust; works identically on Docker Desktop; GHCR mode demonstrates "build once, promote by digest". Never `:latest`; `imagePullPolicy: IfNotPresent` |
| Migrations | Init container in each API; Terraform-ordered Job; **Helm pre-install/pre-upgrade hook Job** | `migrate` Job (same `booking-migrate` image, `booking_migrator` role) as a Helm `pre-install,pre-upgrade` hook, `backoffLimit: 6` (waits for the DB by retrying), `hook-delete-policy: before-hook-creation` | Same semantics as compose `service_completed_successfully` and the cloud one-off task: APIs never migrate; a failed migration fails the release before any API pod changes. Works with plain `helm upgrade` too |
| Secrets | SOPS-encrypted files in git; External Secrets + a local vault; **Kubernetes Secrets created by IaC** | `data` unit generates passwords with `random_password`, writes one Kubernetes Secret per service with the **same variable names** as compose (`ConnectionStrings__BookingDb`, ...); state encrypted by OpenTofu. Datadog key is **not** managed by IaC (created from the shell by the script, never in state) | Nothing secret in the repo; no key management for reviewers (SOPS needs an age key per reviewer); same names mean no code change |

## Decision outcome

**Chosen: add "Deployment option B: local Kubernetes" next to Compose (option A).
kind cluster, provisioned and populated by Terragrunt 1.1 driving OpenTofu
(Terraform-compatible), one umbrella Helm chart for the platform services plus a
small data chart, official upstream images only, NetworkPolicies that mirror the
compose networks, YARP as the only default L7 gateway, optional Envoy Gateway
edge unit.**

### 1. Positioning (binding rules)

1. **Compose (option A) remains the default** in the README, the reviewer's first instruction and the source of truth for the mandatory stack (M0-M3). Option B is never required for any mandatory acceptance criterion.
2. **Same images** (built by the same Dockerfiles, same tags/digests) and the **same environment variable names and values** as compose. Service DNS names are identical (`db`, `redis`, `rabbitmq`, `mailpit`, `otel-collector`, `booking-api`, `pricing-api`, `gateway`, `frontend`), so connection strings and `deploy/full.env` values are reused verbatim. No `#if`, no Kubernetes client library, no code path that knows about Kubernetes.
3. **Health contract reused:** `/health/live` -> `livenessProbe` and `startupProbe`; `/health/ready` -> `readinessProbe`; gateway readiness = `/health/live` (no downstreams, [ADR 0010](0010-api-gateway-yarp.md)); frontend `/healthz`.
4. **Capabilities still switch on by configuration presence** (deployment view P3): a disabled profile simply omits the env var, exactly like compose.
5. Option B is **feature-complete per milestone, not ahead of it**: it deploys whatever services exist on `main`.
6. **Timing (D-24, Anton at G2 2026-12-06):** option B is built by F-47 **after M5**, when gateway, cache, messaging, notification and pricing already exist, so the chart and NetworkPolicies are written once for core + M5 services. Before that, Compose is the only deployment path and no M0-M5 feature carries option-B work in its Definition of Done; services added after F-47 (analytics-api M6, loyalty-api M7, the collector/viewer of F-64 if it lands later) bring their chart values and NetworkPolicy rules with them.

### 2. One command per path

| Path | Command (repo root) | Prerequisites |
|------|---------------------|---------------|
| **A - Compose (default)** | `docker compose up` (core) / `docker compose --env-file deploy/full.env up` (full) | Docker (Compose v2.20+) |
| **B - local Kubernetes** | `pwsh scripts/k8s.ps1 up` (core) / `pwsh scripts/k8s.ps1 up -Profile full` / `... -Datadog`; teardown `pwsh scripts/k8s.ps1 down` | Docker, PowerShell 7 (already a repo prerequisite), kind, kubectl, OpenTofu, Terragrunt; Helm CLI only for chart development. `pwsh scripts/k8s.ps1 tools` checks versions and prints install hints (winget / Homebrew / pinned download) |
| B - power users | `cd deploy/k8s/live/local && terragrunt run --all apply --non-interactive` with `HOTEL_PROFILE=core\|full\|observability` | same |

`scripts/k8s.ps1 up` = check tools and Docker memory -> `docker compose build` for
the images of the selected profile -> `terragrunt run --all apply
--non-interactive` -> wait for the `hotel` release -> print URLs
(`http://localhost:3000` or `http://localhost:8080`) and the `kubectl port-forward`
helpers for psql, Swagger, RabbitMQ and Mailpit UIs. `make k8s-up` is an optional
alias for Linux/macOS users; PowerShell is the canonical entry point because
Anton and the repository scripts are Windows-first.

**Run one path at a time**: both publish `localhost:3000` / `:8080`. The script
refuses to start if the ports are taken.

### 3. Repository layout (owned by DevOps; illustrative)

```text
deploy/k8s/
  root.hcl                          # local backend under live/<env>/.state/, provider generation, tofu encryption block, common inputs
  versions.hcl                      # pinned tool, provider, chart and image versions (single place to bump)
  modules/
    kind-cluster/                   # tehcyx/kind: 1 control-plane node, extraPortMappings 3000/8080 on 127.0.0.1, extraMounts for telemetry, node image by digest
    platform/                       # namespaces + Pod Security labels, default-deny NetworkPolicies, optional Envoy Gateway (helm) + Gateway API objects
    data/                           # random_password -> Secrets; helm_release of charts/hotel-data (postgres, redis, rabbitmq, mailpit)
    observability/                  # telemetry PV/PVC (hostPath via extraMount), collector config ConfigMap from deploy/observability/otelcol/*.yaml, helm_release open-telemetry/opentelemetry-collector
    apps/                           # image side-load hook, helm_release of charts/hotel (migrate hook, services, NetworkPolicies)
  charts/
    hotel/                          # umbrella: gateway, frontend, booking-api, pricing-api, notification-worker, analytics-api, loyalty-api, migrate Job
      charts/hotel-lib/             # library chart: _dotnet-service.tpl, _networkpolicy.tpl, _securitycontext.tpl
      values.yaml                   # core defaults; profile switches
      values-full.yaml              # = compose profile full
    hotel-data/                     # postgres StatefulSet + init ConfigMap, redis, rabbitmq StatefulSet + definitions, mailpit
  live/
    local/
      env.hcl                       # HOTEL_PROFILE -> booleans, image_source, datadog flag
      cluster/terragrunt.hcl
      platform/terragrunt.hcl       # dependency: cluster
      data/terragrunt.hcl           # dependency: platform
      observability/terragrunt.hcl  # dependency: platform (skipped unless profile observability|full)
      apps/terragrunt.hcl           # dependencies: data, observability (optional)
    # aws-eks/ (not written; see section 6)
scripts/k8s.ps1                     # up | down | status | forward <svc> | tools | telemetry-pull
```

Units are explicit directories so a reviewer can read the dependency graph; a
`terragrunt.stack.hcl` can generate the same units later without changing the
modules. Provider versions are pinned and `.terraform.lock.hcl` is committed for
every unit; chart dependencies are locked in `Chart.lock`.

### 4. Feature parity (compose profile -> Terragrunt / Helm)

| Compose mode / profile | Option B switch | Units applied | Helm values |
|------------------------|-----------------|---------------|-------------|
| core (default `docker compose up`) | `HOTEL_PROFILE=core` (default) | cluster, platform, data (postgres only), apps | `bookingApi`, `frontend`, `migrate` enabled; frontend `API_UPSTREAM=http://booking-api:8080`; `127.0.0.1:3000` |
| `gateway` | part of `full` (or `-Enable gateway`) | apps | `gateway.enabled=true`; `127.0.0.1:8080` |
| `cache` | `-Enable cache` / `full` | data, apps | `redis.enabled=true` (data chart); `ConnectionStrings__Redis=redis:6379,...` |
| `messaging` | `-Enable messaging` / `full` | data, apps | `rabbitmq.enabled`, `mailpit.enabled` (data chart); `notificationWorker.enabled`; `RabbitMq__Host=rabbitmq` |
| `pricing` | `-Enable pricing` / `full` | apps | `pricingApi.enabled`; `Pricing__BaseUrl=http://pricing-api:8080` |
| `analytics` (M6), `loyalty` (M7) | `full` | apps | `analyticsApi.enabled`, `loyaltyApi.enabled` |
| `observability` | `HOTEL_PROFILE=observability` / `full` | observability, apps | collector release; `OTEL_EXPORTER_OTLP_ENDPOINT=http://otel-collector:4317` |
| `full` (`deploy/full.env`) | `HOTEL_PROFILE=full` | all | `values-full.yaml` - the env values are **the same strings** as `deploy/full.env` |
| Datadog overlay (`compose.datadog.yaml`) | `-Datadog` (needs `DD_API_KEY` in the shell) | observability | collector args add `--config=.../datadog.yaml`; `DD_API_KEY` from Secret `otel-datadog` created by the script with `kubectl create secret` (not by IaC, never in state); `DD_SITE` plain value |
| Viewer overlay (`compose.viewer.yaml`, D-19) | `-Viewer` | observability | `values-viewer.yaml`: `aspire-dashboard` Deployment + ClusterIP Service in `hotel-observability`, collector args add `--config=.../viewer.yaml`; UI only via `pwsh scripts/k8s.ps1 forward viewer` (`127.0.0.1:18888`), no NodePort ([ADR 0012](0012-observability-opentelemetry.md)) |
| `loadtest` (k6) | not deployed in-cluster | - | k6 runs on the host or in CI against `http://localhost:8080`, same scripts |

### 5. Platform rules

- **Namespaces:** `hotel` (edge and internal workloads, Pod Security `enforce: restricted`), `hotel-data` (data stores, `enforce: baseline`, `warn: restricted` - official database images need their own UID/chown behaviour), `hotel-observability` (collector, `restricted`), `envoy-gateway-system` (optional). In `hotel`, `ExternalName` Services `db`, `redis`, `rabbitmq`, `mailpit`, `otel-collector` point at the other namespaces, so the compose DNS names keep working.
- **NetworkPolicy (enforced by kindnet):** default-deny ingress **and** egress per namespace, plus DNS egress to kube-dns; allow-lists mirror the compose networks by pod label `hotel.io/zone: edge|internal|observability` and per-port rules (details in the deployment view section 10.4). NetworkPolicy is L4: the "`/internal/*` never routed" rule remains the YARP allow-list plus service tokens ([ADR 0014](0014-identity-and-access.md)).
- **Pods:** `runAsNonRoot`, `readOnlyRootFilesystem` (with an `emptyDir` `/tmp`), `allowPrivilegeEscalation: false`, `capabilities.drop: [ALL]`, `seccompProfile: RuntimeDefault`; **`automountServiceAccountToken: false`** on every workload and a dedicated ServiceAccount per workload with **no RBAC bindings** (no app talks to the Kubernetes API).
- **Resources:** requests = about half of the compose limits, limits = the compose limits (deployment view 2.6), so GC sizing behaves the same.
- **State:** local backend, one state file per unit under `deploy/k8s/live/local/.state/` (git-ignored), encrypted by OpenTofu with a PBKDF2 passphrase generated on first run into git-ignored `deploy/k8s/.local/state.key`; kubeconfig written to git-ignored `deploy/k8s/.local/kubeconfig` and context `kind-hotel`.

### 6. Relationship to the reference cloud target (ADR 0011)

The same `platform`, `observability` and `apps` modules and both charts work on any
conformant cluster. A future `live/aws-eks/` environment would replace only:
`cluster` (an EKS module instead of kind), `data` (RDS, ElastiCache, Amazon MQ, SES
endpoints and Secrets Manager via External Secrets instead of in-cluster stores -
`hotel-data` chart disabled), and the edge (a cloud load balancer in front of the
`gateway` Service, or Envoy Gateway with a cloud LB). Container env values change
exactly as in the existing ECS mapping (deployment view 9.2).

**Decided by Anton at G2, 2026-12-06 (D-21), as recommended:** keep **ECS Fargate** as the documented
reference cloud target and add **EKS as a documented variant** of option B
(mapping row and cost delta), not a replacement. Reasons: ECS has no control-plane
fee (~$73/month on EKS) or cluster upgrades, the costed design and failure modes
already exist, and the assessment does not deploy to the cloud (D-06). Switching
the reference to EKS would maximise reuse of option B (same charts, Terragrunt
modules end to end) at roughly +$50/month for the demo footprint and more
operational surface; it is a reasonable choice if Anton values "one IaC path from
laptop to cloud" over cost and simplicity.

## Consequences

- **Positive:** reviewers choose between a 1-command Compose run and a 1-command production-like Kubernetes run built from the same images and configuration; Kubernetes readiness is demonstrated (probes, PSA restricted, NetworkPolicy, non-root, no SA tokens, IaC with locked providers) instead of argued; the IaC layout is the seed for a real cloud environment; ADR 0011's container contract is validated by a second orchestrator.
- **Negative:** a second deployment path to maintain - every new service needs chart values and NetworkPolicy rules (~10-15 min per service, added to that feature's Definition of Done); more prerequisites (kind, kubectl, OpenTofu, Terragrunt) and ~1 GiB more memory than Compose; slower cold start (~4-7 min including image side-load vs < 5 min for Compose); local IaC state is a new sensitive artifact; kindnet NetworkPolicy enforcement is newer than Calico's (verified by a negative connectivity test, fallback: kind with `disableDefaultCNI` + Calico).
- **Neutral:** Compose remains the gate for M0-M3 and for CI's `compose-smoke`; option B gets its own `k8s-smoke` CI job on deploy-path PRs + nightly + manual (D-23). Option B adds no new runtime dependency to the application.
- **Timing trade-off (D-24):** delivering after M5 avoids re-working the chart for each M5 service and keeps M4 focused on the mandatory hardening, but option B is not demonstrable in the M4 review window and its `k8s-smoke` / NetworkPolicy fitness functions start only with F-47.
- **Follow-ups:** new feature **F-47** "Local Kubernetes deployment with Terragrunt/OpenTofu" (E4, **after M5** per D-24, size L ~3.5-4 h focused for core + M5 services, then ~0.1-0.25 h per later service) - product-owner to add to the features plan, roadmap and a GitHub issue; `devops-tech-leader` implements; `arch-security-architect` re-confirmation of threats T-55..T-60 / RR-16..RR-17 **done 2026-12-06** ([threat model section 7](../../security/threat-model.md#security-architect-re-confirmation-2026-12-06-before-g2-merge) - controls F-47 must meet: no SA token or RBAC also for third-party charts, explicit `listenAddress: 127.0.0.1`, enforced state + plan encryption, Datadog egress excluding private ranges); spike on Windows (`D:\Git`) for `extraMounts` path handling and CRLF in mounted shell scripts before the full build-out.

## Links

- [Deployment view](../deployment.md) section 10 (option B topology, mapping, networking, config, observability, budget, CI, choosing A or B)
- [ADR 0011](0011-deployment-topology-and-cloud-target.md) (Compose topology, ECS reference), [ADR 0010](0010-api-gateway-yarp.md) (YARP stays the application gateway), [ADR 0012](0012-observability-opentelemetry.md) (collector, file exporter, Datadog fragment), [ADR 0006](0006-async-messaging-with-outbox.md) (broker topology), [ADR 0013](0013-availability-caching-redis.md) (Redis), [ADR 0014](0014-identity-and-access.md) (service trust), [ADR 0016](0016-edge-protection-rate-limiting-and-headers.md) (forwarded headers, edge)
- [Threat model](../../security/threat-model.md) T-55..T-60, RR-16, RR-17
- Sources (checked 2026-12-06): listed in the "Verified facts" table above

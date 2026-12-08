# F-47 (ADR 0020): the single place to bump option B's tools, providers and images. Read by root.hcl, by
# scripts/k8s.ps1 (`tools`) and by scripts/ci/install-k8s-tools.sh (checksums live there).
locals {
  tools = {
    kind       = "0.33.0"
    kubectl    = "1.37.3"
    tofu       = "1.13.2"
    terragrunt = "1.1.4"
  }

  # The node image kind v0.33.0 was released with, by digest (never a moving tag).
  node_image = "kindest/node:v1.37.0@sha256:a1ed56cfb0e7b93589bdf97c8cd566405a265939e3620fc4f5de89adff580ae5"

  # Ranges only here; the exact versions and their hashes are in each unit's committed .terraform.lock.hcl.
  providers = {
    kind       = { source = "tehcyx/kind", version = ">= 0.9.0, < 1.0.0" }
    helm       = { source = "hashicorp/helm", version = ">= 3.0.0, < 4.0.0" }
    kubernetes = { source = "hashicorp/kubernetes", version = ">= 2.36.0, < 4.0.0" }
    random     = { source = "hashicorp/random", version = ">= 3.6.0, < 4.0.0" }
  }

  # Third-party images: the compose.yaml tags, pinned here by digest (multi-arch index, threat model T-59). Bump by hand
  # with the compose tag: `docker buildx imagetools inspect <tag>` prints the digest. A PostgreSQL major bump starts an
  # empty cluster next to the old data (PG 18 layout /var/lib/postgresql/<major>/docker), exactly as in compose.
  images = {
    postgres = "postgres:18.7-alpine@sha256:4239b4eefbca93fc6c8acc998198c6fdccfdf74d1c05f4aebf882998bdc01411"
    redis    = "redis:8.12-alpine@sha256:87c61606a75b9881ae72965b6c1e3a6d676294877cad108035812c34b06b7434"
    rabbitmq = "rabbitmq:4.4.1-management-alpine@sha256:74a59d9520d8b80f11871ba942e8a63645050b6500b5b74c22475c91ac4ad089"
    mailpit  = "axllent/mailpit:v1.34.1@sha256:1c0beb8db617aa61841cfcbb166529a6c246f606059038e3b0bf08d609fbfb3d"
    # F-64: the compose tags of the collector and the opt-in viewer.
    otelcol          = "otel/opentelemetry-collector-contrib:0.166.0@sha256:3e18fe04181de50bdd72e23ad4a4d6214b54351e63d496f1c58127cc4541ad7f"
    aspire_dashboard = "mcr.microsoft.com/dotnet/aspire-dashboard:13.6.5@sha256:e2b7cf9a4ead932de46c6fa2a289c7d6159cfcf06a51aa65f38253a8fae75407"
  }
}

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

  # Third-party images: the same pins as compose.yaml (the application images are built by compose).
  images = {
    postgres = "postgres:18.7-alpine"
    redis    = "redis:8.12-alpine"
    rabbitmq = "rabbitmq:4.4.1-management-alpine"
    mailpit  = "axllent/mailpit:v1.34.1"
  }
}

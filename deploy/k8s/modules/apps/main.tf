# F-47 unit `apps` (ADR 0020): side-loads the images compose built into the kind node, then installs the hotel chart
# (migrate hook Jobs first, then the services) with values.yaml, plus values-full.yaml for profile full.
variable "kubeconfig_path" {
  type = string
}

variable "cluster_name" {
  type = string
}

variable "repo_root" {
  type = string
}

variable "profile" {
  type = string
  validation {
    condition     = contains(["core", "full"], var.profile)
    error_message = "profile must be core or full."
  }
}

variable "image_registry" {
  type        = string
  default     = "ghcr.io/local"
  description = "ghcr.io/$${GHCR_OWNER:-local}, as compose tags the images."
  # It ends up in a shell command (kind load): accept only what a registry path can be.
  validation {
    condition     = can(regex("^ghcr\\.io/[a-z0-9][a-z0-9-]{0,38}$", var.image_registry))
    error_message = "image_registry must be ghcr.io/<owner> (GHCR_OWNER: lower-case letters, digits, hyphens)."
  }
}

variable "image_tag" {
  type    = string
  default = "dev"
  validation {
    condition     = can(regex("^[A-Za-z0-9_][A-Za-z0-9_.-]{0,127}$", var.image_tag))
    error_message = "image_tag must be a Docker tag (letters, digits, _ . -)."
  }
}

variable "migrate_image" {
  type        = string
  description = "PostgreSQL client image of the migrate Jobs (versions.hcl, by digest)."
}

variable "image_ids" {
  type        = map(string)
  default     = {}
  description = "service -> local Docker image ID (scripts/k8s.ps1). A change re-loads the images and rolls the pods."
}

provider "kubernetes" {
  config_path    = var.kubeconfig_path
  config_context = "kind-${var.cluster_name}"
}

provider "helm" {
  kubernetes = {
    config_path    = var.kubeconfig_path
    config_context = "kind-${var.cluster_name}"
  }
}

locals {
  full     = var.profile == "full"
  services = local.full ? ["booking-api", "frontend", "gateway", "notification-worker", "pricing-api", "analytics-api", "loyalty-api"] : ["booking-api", "frontend"]
  images   = [for s in local.services : "${var.image_registry}/${s}:${var.image_tag}"]
}

# A re-created cluster has a new kube-system UID: the images are loaded into it again.
data "kubernetes_namespace_v1" "kube_system" {
  metadata {
    name = "kube-system"
  }
}

# kind nodes do not see the host's Docker images: copy them in (no registry to run or trust, ADR 0020).
resource "terraform_data" "load_images" {
  triggers_replace = {
    images  = local.images
    ids     = var.image_ids
    cluster = data.kubernetes_namespace_v1.kube_system.metadata[0].uid
  }

  provisioner "local-exec" {
    command = "kind load docker-image --name ${var.cluster_name} ${join(" ", local.images)}"
  }
}

resource "helm_release" "hotel" {
  name      = "hotel"
  namespace = "hotel"
  chart     = "${var.repo_root}/deploy/k8s/charts/hotel"
  atomic    = true
  wait      = true
  timeout   = 600

  # values.yaml (core) is the chart's default; values-full.yaml is layered on top for profile full.
  values = concat(
    local.full ? [file("${var.repo_root}/deploy/k8s/charts/hotel/values-full.yaml")] : [],
    [yamlencode({
      image        = { registry = var.image_registry, tag = var.image_tag }
      imageIds     = var.image_ids
      migrateImage = var.migrate_image
      # The scripts compose mounts into /scripts, read from the repository at apply time.
      sqlScripts = { for f in fileset("${var.repo_root}/db/scripts", "*.sql") : f => replace(file("${var.repo_root}/db/scripts/${f}"), "\r\n", "\n") }
    })],
  )

  depends_on = [terraform_data.load_images]
}

output "urls" {
  value = local.full ? ["http://localhost:8080", "http://localhost:3000"] : ["http://localhost:3000"]
}

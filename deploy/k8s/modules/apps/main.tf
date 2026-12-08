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
}

variable "image_tag" {
  type    = string
  default = "dev"
}

variable "image_ids" {
  type        = map(string)
  default     = {}
  description = "service -> local Docker image ID (scripts/k8s.ps1). A change re-loads the images and rolls the pods."
}

provider "helm" {
  kubernetes = {
    config_path    = var.kubeconfig_path
    config_context = "kind-${var.cluster_name}"
  }
}

locals {
  full     = var.profile == "full"
  services = local.full ? ["booking-api", "frontend", "gateway", "notification-worker", "pricing-api"] : ["booking-api", "frontend"]
  images   = [for s in local.services : "${var.image_registry}/${s}:${var.image_tag}"]
}

# kind nodes do not see the host's Docker images: copy them in (no registry to run or trust, ADR 0020).
resource "terraform_data" "load_images" {
  triggers_replace = {
    images = local.images
    ids    = var.image_ids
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
      image    = { registry = var.image_registry, tag = var.image_tag }
      imageIds = var.image_ids
      # The scripts compose mounts into /scripts, read from the repository at apply time.
      sqlScripts = { for f in fileset("${var.repo_root}/db/scripts", "*.sql") : f => replace(file("${var.repo_root}/db/scripts/${f}"), "\r\n", "\n") }
    })],
  )

  depends_on = [terraform_data.load_images]
}

output "urls" {
  value = local.full ? ["http://localhost:8080", "http://localhost:3000"] : ["http://localhost:3000"]
}

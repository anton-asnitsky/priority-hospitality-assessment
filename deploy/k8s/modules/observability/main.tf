# F-64 unit `observability` (ADR 0012, deployment.md 10.6): the OpenTelemetry collector for profile full, with the same
# pinned image and the same config fragments as compose (deploy/observability/otelcol/*.yaml). -Viewer adds the Aspire
# dashboard with a generated OTLP key; -Datadog loads datadog.yaml with DD_API_KEY from the otel-datadog Secret that
# scripts/k8s.ps1 creates from the shell (never an input here, never in state). Core profile: nothing is installed.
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

variable "collector_image" {
  type        = string
  description = "otel/opentelemetry-collector-contrib by digest (versions.hcl)."
}

variable "viewer_image" {
  type        = string
  description = "mcr.microsoft.com/dotnet/aspire-dashboard by digest (versions.hcl)."
}

variable "otelcol_user" {
  type        = string
  default     = "10001:10001"
  description = "uid:gid of the collector, the owner of <repo>/observability/data on Linux."
  validation {
    condition     = can(regex("^[1-9][0-9]{0,9}:[1-9][0-9]{0,9}$", var.otelcol_user))
    error_message = "otelcol_user must be uid:gid, neither of them 0 (root)."
  }
}

variable "viewer" {
  type    = bool
  default = false
}

variable "datadog" {
  type    = bool
  default = false
}

variable "datadog_site" {
  type    = string
  default = "datadoghq.com"
  validation {
    condition     = can(regex("^[a-z0-9.-]+$", var.datadog_site))
    error_message = "datadog_site must be a host name such as datadoghq.eu."
  }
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
  full      = var.profile == "full"
  namespace = "hotel-observability"
  uid       = tonumber(split(":", var.otelcol_user)[0])
  gid       = tonumber(split(":", var.otelcol_user)[1])
  fragments = {
    for f in ["base.yaml", "file.yaml", "datadog.yaml", "viewer.yaml"] :
    f => replace(file("${var.repo_root}/deploy/observability/otelcol/${f}"), "\r\n", "\n")
  }
}

# The viewer's OTLP API key: generated, never the compose dev-only default.
resource "random_password" "viewer_otlp_key" {
  count   = local.full && var.viewer ? 1 : 0
  length  = 32
  special = false
}

resource "kubernetes_secret_v1" "viewer_otlp_key" {
  count = local.full && var.viewer ? 1 : 0

  metadata {
    name      = "viewer-otlp-key"
    namespace = local.namespace
  }
  data = {
    VIEWER_OTLP_KEY = random_password.viewer_otlp_key[0].result
  }
}

resource "helm_release" "observability" {
  count     = local.full ? 1 : 0
  name      = "hotel-observability"
  namespace = local.namespace
  chart     = "${var.repo_root}/deploy/k8s/charts/hotel-observability"
  atomic    = true
  wait      = true
  timeout   = 300

  values = [yamlencode({
    collector = { image = var.collector_image, uid = local.uid, gid = local.gid }
    fragments = local.fragments
    datadog   = { enabled = var.datadog, site = var.datadog_site }
    viewer    = { enabled = var.viewer, image = var.viewer_image }
  })]

  depends_on = [kubernetes_secret_v1.viewer_otlp_key]
}

output "telemetry_dir" {
  value = local.full ? abspath("${var.repo_root}/observability/data") : ""
}

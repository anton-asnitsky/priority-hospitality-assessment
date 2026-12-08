# F-47 unit `platform` (ADR 0020 section 5): namespaces with Pod Security labels, then the hotel-network chart:
# default-deny NetworkPolicies and the allow-lists that mirror the compose networks. They exist before the migrate
# hook Jobs of the apps unit run.
variable "kubeconfig_path" {
  type = string
}

variable "cluster_name" {
  type = string
}

variable "repo_root" {
  type = string
}

variable "datadog" {
  type        = bool
  default     = false
  description = "F-64: open internet egress on 443 for the otel-collector only (k8s.ps1 up -Datadog)."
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
  # hotel: the application tier, Pod Security `restricted` enforced.
  # hotel-data: official database images, `baseline` enforced and `restricted` reported (warn/audit).
  # hotel-observability (F-64): the collector and the opt-in viewer, `restricted` enforced.
  namespaces = {
    hotel               = { enforce = "restricted", zone = "apps" }
    hotel-data          = { enforce = "baseline", zone = "data" }
    hotel-observability = { enforce = "restricted", zone = "observability" } # F-64: collector and the opt-in viewer
  }
}

resource "kubernetes_namespace_v1" "ns" {
  for_each = local.namespaces

  metadata {
    name = each.key
    labels = {
      "hotel.io/namespace"                         = each.value.zone
      "pod-security.kubernetes.io/enforce"         = each.value.enforce
      "pod-security.kubernetes.io/enforce-version" = "latest"
      "pod-security.kubernetes.io/warn"            = "restricted"
      "pod-security.kubernetes.io/warn-version"    = "latest"
      "pod-security.kubernetes.io/audit"           = "restricted"
      "pod-security.kubernetes.io/audit-version"   = "latest"
    }
  }
}

# The namespaces' `default` ServiceAccounts mount no token either: a pod created without its own ServiceAccount (an
# ad-hoc `kubectl run`, a future chart) gets no API credentials (threat model T-55).
resource "kubernetes_default_service_account_v1" "default" {
  for_each = local.namespaces

  metadata {
    namespace = kubernetes_namespace_v1.ns[each.key].metadata[0].name
  }
  automount_service_account_token = false
}

resource "helm_release" "network" {
  name      = "hotel-network"
  namespace = kubernetes_namespace_v1.ns["hotel"].metadata[0].name
  chart     = "${var.repo_root}/deploy/k8s/charts/hotel-network"
  atomic    = true
  wait      = true
  timeout   = 120

  values = [yamlencode({ datadogEgress = var.datadog })]

  depends_on = [kubernetes_namespace_v1.ns]
}

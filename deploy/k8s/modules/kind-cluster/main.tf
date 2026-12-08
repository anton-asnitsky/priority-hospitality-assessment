# F-47 unit `cluster`: one kind node. The browser-facing NodePorts are published on the loopback interface only,
# the same addresses compose uses (127.0.0.1:3000 frontend, 127.0.0.1:8080 gateway), and so is the API server.
variable "cluster_name" {
  type = string
}

variable "node_image" {
  type        = string
  description = "kindest/node image pinned by digest (versions.hcl)."
}

variable "kubeconfig_path" {
  type = string
}

variable "repo_root" {
  type = string
}

resource "kind_cluster" "hotel" {
  name            = var.cluster_name
  node_image      = var.node_image
  kubeconfig_path = var.kubeconfig_path
  wait_for_ready  = true

  kind_config {
    kind        = "Cluster"
    api_version = "kind.x-k8s.io/v1alpha4"

    networking {
      api_server_address = "127.0.0.1"
    }

    node {
      role = "control-plane"

      # frontend Service (NodePort 30300) -> http://localhost:3000
      extra_port_mappings {
        container_port = 30300
        host_port      = 3000
        listen_address = "127.0.0.1"
        protocol       = "TCP"
      }

      # gateway Service (NodePort 30800) -> http://localhost:8080 (profile full)
      extra_port_mappings {
        container_port = 30800
        host_port      = 8080
        listen_address = "127.0.0.1"
        protocol       = "TCP"
      }

      # F-64 (deployment.md 10.6): the collector's files land in the same host folder as compose's, through a static
      # hostPath PersistentVolume on this mount. scripts/k8s.ps1 creates the folder first.
      extra_mounts {
        host_path      = abspath("${var.repo_root}/observability/data")
        container_path = "/telemetry"
      }
    }
  }
}

output "kubeconfig_path" {
  value = kind_cluster.hotel.kubeconfig_path
}

output "context" {
  value = "kind-${var.cluster_name}"
}

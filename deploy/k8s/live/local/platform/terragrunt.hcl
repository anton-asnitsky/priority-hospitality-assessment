# F-47 unit 2/4: namespaces, Pod Security, NetworkPolicies, ExternalName Services (deployment.md 10.3, 10.4).
include "root" {
  path   = find_in_parent_folders("root.hcl")
  expose = true
}

terraform {
  source = "${get_repo_root()}/deploy/k8s/modules//platform"
}

dependencies {
  paths = ["../cluster"]
}

inputs = {
  # F-64: `pwsh scripts/k8s.ps1 up -Profile full -Datadog` (HOTEL_DATADOG=true) opens the collector's Datadog egress.
  datadog = include.root.locals.env.datadog
}

# F-47 unit 2/4: namespaces, Pod Security, NetworkPolicies, ExternalName Services (deployment.md 10.3, 10.4).
include "root" {
  path = find_in_parent_folders("root.hcl")
}

terraform {
  source = "${get_repo_root()}/deploy/k8s/modules//platform"
}

dependencies {
  paths = ["../cluster"]
}

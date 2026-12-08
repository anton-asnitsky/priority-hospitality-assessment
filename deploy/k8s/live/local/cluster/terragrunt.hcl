# F-47 unit 1/4: the kind cluster (deployment.md 10.3).
include "root" {
  path   = find_in_parent_folders("root.hcl")
  expose = true
}

terraform {
  source = "${get_repo_root()}/deploy/k8s/modules//kind-cluster"
}

inputs = {
  node_image = include.root.locals.versions.node_image
}

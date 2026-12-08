# F-47 unit 3/4: generated Secrets and the data stores (deployment.md 10.3, 10.5).
include "root" {
  path   = find_in_parent_folders("root.hcl")
  expose = true
}

terraform {
  source = "${get_repo_root()}/deploy/k8s/modules//data"
}

dependencies {
  paths = ["../platform"]
}

inputs = {
  profile = include.root.locals.env.profile
  images  = include.root.locals.versions.images
}

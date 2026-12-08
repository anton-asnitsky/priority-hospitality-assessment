# F-47 unit 4/4: image side-load, migrate hook Jobs and the services (deployment.md 10.3).
include "root" {
  path   = find_in_parent_folders("root.hcl")
  expose = true
}

terraform {
  source = "${get_repo_root()}/deploy/k8s/modules//apps"
}

dependencies {
  paths = ["../data", "../observability"]
}

inputs = {
  migrate_image  = include.root.locals.versions.images.postgres
  profile        = include.root.locals.env.profile
  image_registry = "ghcr.io/${get_env("GHCR_OWNER", "local")}"
  image_tag      = get_env("TAG", "dev")
  # JSON {"booking-api": "sha256:...", ...}, written by scripts/k8s.ps1 from `docker image inspect`.
  image_ids = jsondecode(get_env("HOTEL_IMAGE_IDS", "{}"))
}

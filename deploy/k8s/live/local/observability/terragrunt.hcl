# F-64 unit: the otel-collector and the opt-in viewer, profile full only (deployment.md 10.6). After platform (its
# namespace and NetworkPolicies), before apps, so the services' first spans and logs are not lost.
include "root" {
  path   = find_in_parent_folders("root.hcl")
  expose = true
}

terraform {
  source = "${get_repo_root()}/deploy/k8s/modules//observability"
}

dependencies {
  paths = ["../platform"]
}

inputs = {
  profile         = include.root.locals.env.profile
  collector_image = include.root.locals.versions.images.otelcol
  viewer_image    = include.root.locals.versions.images.aspire_dashboard
  otelcol_user    = include.root.locals.env.otelcol_user
  viewer          = include.root.locals.env.viewer
  datadog         = include.root.locals.env.datadog
  datadog_site    = get_env("DD_SITE", "datadoghq.com")
}

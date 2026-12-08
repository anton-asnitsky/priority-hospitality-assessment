# F-47: the local environment. HOTEL_PROFILE selects the compose-equivalent mode (scripts/k8s.ps1 -Profile):
#   core = `docker compose up`                             -> http://localhost:3000
#   full = `docker compose --env-file deploy/full.env up`  -> http://localhost:8080 (and :3000)
locals {
  cluster_name = "hotel"
  profile      = get_env("HOTEL_PROFILE", "core")
  full         = local.profile == "full"
  # F-64 switches of the observability unit (full profile only): scripts/k8s.ps1 -Datadog, -Viewer.
  datadog = local.full && get_env("HOTEL_DATADOG", "false") == "true"
  viewer  = local.full && get_env("HOTEL_VIEWER", "false") == "true"
  # Linux: the host UID/GID, so the collector can write <repo>/observability/data (compose: OTELCOL_USER).
  otelcol_user = get_env("HOTEL_OTELCOL_USER", "10001:10001")
}

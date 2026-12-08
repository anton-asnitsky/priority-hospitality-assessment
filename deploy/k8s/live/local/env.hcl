# F-47: the local environment. HOTEL_PROFILE selects the compose-equivalent mode (scripts/k8s.ps1 -Profile):
#   core = `docker compose up`                             -> http://localhost:3000
#   full = `docker compose --env-file deploy/full.env up`  -> http://localhost:8080 (and :3000)
locals {
  cluster_name = "hotel"
  profile      = get_env("HOTEL_PROFILE", "core")
  full         = local.profile == "full"
}

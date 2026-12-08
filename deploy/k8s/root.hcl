# F-47 (ADR 0020, deployment.md section 10): settings every unit under live/ inherits.
#   - local state, one file per unit, under the git-ignored deploy/k8s/.local/state/
#   - state and plan encrypted by OpenTofu (enforced), key from the git-ignored deploy/k8s/.local/state.key
#     that scripts/k8s.ps1 generates on first run (or HOTEL_STATE_KEY)
#   - provider version ranges from versions.hcl; exact versions are locked in each unit's .terraform.lock.hcl
locals {
  versions = read_terragrunt_config("${get_parent_terragrunt_dir()}/versions.hcl").locals
  env      = read_terragrunt_config("${get_parent_terragrunt_dir()}/live/local/env.hcl").locals

  local_dir = "${get_parent_terragrunt_dir()}/.local"
  unit      = basename(path_relative_to_include())

  state_key = get_env("HOTEL_STATE_KEY", try(trimspace(file("${local.local_dir}/state.key")), ""))
}

remote_state {
  backend = "local"
  generate = {
    path      = "backend.tf"
    if_exists = "overwrite_terragrunt"
  }
  config = {
    path = "${local.local_dir}/state/${local.unit}.tfstate"
  }
}

# Client-side encryption of state and plans (OpenTofu 1.7+, threat model T-58). `enforced` makes tofu refuse to
# write either unencrypted. Terraform has no encryption block: TG_TF_PATH=terraform needs the generate below removed.
generate "encryption" {
  path      = "encryption.tf"
  if_exists = "overwrite_terragrunt"
  contents  = <<-HCL
    variable "state_passphrase" {
      type        = string
      sensitive   = true
      description = "PBKDF2 passphrase of the state and plan encryption (deploy/k8s/.local/state.key)."
    }

    terraform {
      encryption {
        key_provider "pbkdf2" "local" {
          passphrase = var.state_passphrase
        }
        method "aes_gcm" "local" {
          keys = key_provider.pbkdf2.local
        }
        state {
          method   = method.aes_gcm.local
          enforced = true
        }
        plan {
          method   = method.aes_gcm.local
          enforced = true
        }
      }
    }
  HCL
}

generate "versions" {
  path      = "versions.tf"
  if_exists = "overwrite_terragrunt"
  contents  = <<-HCL
    terraform {
      required_version = "~> 1.13"
      required_providers {
      %{~for name, p in local.versions.providers}
        ${name} = {
          source  = "${p.source}"
          version = "${p.version}"
        }
      %{~endfor}
      }
    }
  HCL
}

inputs = {
  state_passphrase = local.state_key
  cluster_name     = local.env.cluster_name
  kubeconfig_path  = "${local.local_dir}/kubeconfig"
  repo_root        = get_repo_root()
}

#!/bin/sh
# F-47: installs the pinned option-B tools for CI (kind, kubectl, OpenTofu, Terragrunt, kubeconform) from their release
# downloads and verifies each file against the SHA-256 recorded here before it is made executable or extracted, like
# scripts/ci/install-scanners.sh. Versions match deploy/k8s/versions.hcl (checked below).
# Usage: sh scripts/ci/install-k8s-tools.sh [install-dir]   (default: $RUNNER_TEMP/k8s-tools, added to GITHUB_PATH)
set -eu

KIND_VERSION=0.33.0
KIND_SHA256=aee6151561422756b764a4ae28e7f44cda5af5a9eead3cc9985112b1de8d8e0d
KUBECTL_VERSION=1.37.3
KUBECTL_SHA256=9a1b55af2795b25dd288dbef62387db9b5530087ab918d28c6ad067f2e3cb07c
TOFU_VERSION=1.13.2
TOFU_SHA256=723bebb0df8411daff1e5fc3862e28ff5581fe5634087f4c29a9aa41d78208b5
TERRAGRUNT_VERSION=1.1.4
TERRAGRUNT_SHA256=a2640da8455fa5f3671167e6373832b0907b9dc972dd01c2093cc7808934e158
KUBECONFORM_VERSION=0.7.0
KUBECONFORM_SHA256=c31518ddd122663b3f3aa874cfe8178cb0988de944f29c74a0b9260920d115d3

root=$(cd "$(dirname "$0")/../.." && pwd)
for pin in "kind=$KIND_VERSION" "kubectl=$KUBECTL_VERSION" "tofu=$TOFU_VERSION" "terragrunt=$TERRAGRUNT_VERSION"; do
  grep -Eq "^[[:space:]]*${pin%%=*}[[:space:]]*=[[:space:]]*\"${pin#*=}\"" "$root/deploy/k8s/versions.hcl" \
    || { echo "install-k8s-tools.sh: ${pin%%=*} ${pin#*=} does not match deploy/k8s/versions.hcl" >&2; exit 1; }
done

dir=${1:-${RUNNER_TEMP:-/tmp}/k8s-tools}
mkdir -p "$dir"
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT

fetch() { # url sha256 file
  curl -fsSL --retry 3 -o "$tmp/$3" "$1"
  echo "$2  $tmp/$3" | sha256sum -c -
}

fetch "https://github.com/kubernetes-sigs/kind/releases/download/v${KIND_VERSION}/kind-linux-amd64" "$KIND_SHA256" kind
install -m 0755 "$tmp/kind" "$dir/kind"
fetch "https://dl.k8s.io/release/v${KUBECTL_VERSION}/bin/linux/amd64/kubectl" "$KUBECTL_SHA256" kubectl
install -m 0755 "$tmp/kubectl" "$dir/kubectl"
fetch "https://github.com/opentofu/opentofu/releases/download/v${TOFU_VERSION}/tofu_${TOFU_VERSION}_linux_amd64.zip" "$TOFU_SHA256" tofu.zip
unzip -q -o "$tmp/tofu.zip" tofu -d "$dir"
fetch "https://github.com/gruntwork-io/terragrunt/releases/download/v${TERRAGRUNT_VERSION}/terragrunt_linux_amd64" "$TERRAGRUNT_SHA256" terragrunt
install -m 0755 "$tmp/terragrunt" "$dir/terragrunt"
fetch "https://github.com/yannh/kubeconform/releases/download/v${KUBECONFORM_VERSION}/kubeconform-linux-amd64.tar.gz" "$KUBECONFORM_SHA256" kubeconform.tgz
tar -xzf "$tmp/kubeconform.tgz" -C "$dir" kubeconform

if [ -n "${GITHUB_PATH:-}" ]; then echo "$dir" >> "$GITHUB_PATH"; fi
"$dir/kind" version
"$dir/kubectl" version --client
"$dir/tofu" version
"$dir/terragrunt" --version
"$dir/kubeconform" -v

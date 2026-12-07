#!/bin/sh
# F-43: installs the pinned security scanners for CI (gitleaks, Trivy) from their GitHub releases and
# verifies each archive against the SHA-256 recorded here before anything is extracted. No third-party
# GitHub Action runs the scanners, so a moved tag upstream cannot change what CI executes.
# Usage: sh scripts/ci/install-scanners.sh [install-dir]   (default: $RUNNER_TEMP/scanners, added to GITHUB_PATH)
set -eu

GITLEAKS_VERSION=8.30.1
GITLEAKS_SHA256=551f6fc83ea457d62a0d98237cbad105af8d557003051f41f3e7ca7b3f2470eb
TRIVY_VERSION=0.77.0
TRIVY_SHA256=c9504e6ff8184b91e8e7266c84ad8538f76347f1e5488e07cb083855883cd9a6

dir=${1:-${RUNNER_TEMP:-/tmp}/scanners}
mkdir -p "$dir"
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT

fetch() { # url sha256 archive member
  curl -fsSL --retry 3 -o "$tmp/$3" "$1"
  echo "$2  $tmp/$3" | sha256sum -c -
  tar -xzf "$tmp/$3" -C "$dir" "$4"
}

fetch "https://github.com/gitleaks/gitleaks/releases/download/v${GITLEAKS_VERSION}/gitleaks_${GITLEAKS_VERSION}_linux_x64.tar.gz" \
  "$GITLEAKS_SHA256" gitleaks.tar.gz gitleaks
fetch "https://github.com/aquasecurity/trivy/releases/download/v${TRIVY_VERSION}/trivy_${TRIVY_VERSION}_Linux-64bit.tar.gz" \
  "$TRIVY_SHA256" trivy.tar.gz trivy

if [ -n "${GITHUB_PATH:-}" ]; then echo "$dir" >> "$GITHUB_PATH"; fi
"$dir/gitleaks" version
"$dir/trivy" --version

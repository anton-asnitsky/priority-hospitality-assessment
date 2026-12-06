#!/usr/bin/env sh
# Configures this repository for AWS AI-DLC on Claude Code.
# Requires the AI-DLC CLI. Install it first:
#   curl -fsSL https://github.com/awslabs/aidlc-workflows/releases/latest/download/install.sh | sh
set -eu
cd "$(dirname "$0")/.."
command -v aidlc >/dev/null 2>&1 || {
  echo "aidlc not found - install: curl -fsSL https://github.com/awslabs/aidlc-workflows/releases/latest/download/install.sh | sh" >&2
  exit 1
}
aidlc version
aidlc config --harness claude
aidlc doctor
echo
echo "Done. Open Claude Code here and run:  /aidlc mvp Build the platform described in docs/product/vision.md"

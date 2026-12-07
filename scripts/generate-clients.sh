#!/bin/sh
# F-52 (D-15, ADR 0008): regenerates the Kiota C# clients that consumers build from provider-owned OpenAPI documents.
#   sh scripts/generate-clients.sh           regenerate the committed clients
#   sh scripts/generate-clients.sh --check   fail if a committed client is stale (CI)
# Needs `dotnet tool restore` (Kiota is pinned in dotnet-tools.json). Kiota runs offline: no update checks.
set -eu

cd "$(dirname "$0")/.."
export KIOTA_OFFLINE_ENABLED=true KIOTA_TUTORIAL_ENABLED=false KIOTA_UPDATE_CHECK_ENABLED=false

# notification-worker -> booking-api /internal/guests/* (docs/api/booking-internal.yaml). The token endpoint is called
# by ServiceTokenProvider, not through the generated client.
target=src/Notification.Worker/Infrastructure/Contacts/Generated
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT

dotnet kiota generate --language CSharp \
  --openapi docs/api/booking-internal.yaml \
  --include-path '/internal/guests/**' \
  --class-name BookingInternalClient \
  --namespace-name Notification.Worker.Infrastructure.Contacts.Generated \
  --exclude-backward-compatible \
  --log-level Warning \
  --output "$tmp/out" > /dev/null
rm -f "$tmp/out/.kiota.log"
# Lock file paths and line endings must not depend on the machine.
sed -i -e 's/\r$//' $(find "$tmp/out" -type f)
sed -i -e 's|"descriptionLocation": "[^"]*"|"descriptionLocation": "../../../../../docs/api/booking-internal.yaml"|' "$tmp/out/kiota-lock.json"

if [ "${1:-}" = "--check" ]; then
  if ! diff -ru "$target" "$tmp/out"; then
    echo "::error::$target is stale. Run: sh scripts/generate-clients.sh" >&2
    exit 1
  fi
  echo "$target is current."
else
  rm -rf "$target"
  mkdir -p "$(dirname "$target")"
  cp -r "$tmp/out" "$target"
  echo "Wrote $target."
fi

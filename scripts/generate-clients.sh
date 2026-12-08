#!/bin/sh
# F-52, F-53, F-68 (D-15, ADR 0008): regenerates the Kiota C# clients that consumers build from provider-owned OpenAPI
# documents.
#   sh scripts/generate-clients.sh           regenerate the committed clients
#   sh scripts/generate-clients.sh --check   fail if a committed client is stale (CI)
# Needs `dotnet tool restore` (Kiota is pinned in dotnet-tools.json). Kiota runs offline: no update checks.
# The token endpoint is called by ServiceTokenProvider (BuildingBlocks.ServiceClients), never through a generated client.
set -eu

cd "$(dirname "$0")/.."
export KIOTA_OFFLINE_ENABLED=true KIOTA_TUTORIAL_ENABLED=false KIOTA_UPDATE_CHECK_ENABLED=false
mode=${1:-}
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
stale=0

# generate <target dir> <openapi> <include path> <class> <namespace>
generate() {
  target=$1
  out="$tmp/$(echo "$target" | tr '/' '_')"
  dotnet kiota generate --language CSharp \
    --openapi "$2" \
    --include-path "$3" \
    --class-name "$4" \
    --namespace-name "$5" \
    --exclude-backward-compatible \
    --log-level Warning \
    --output "$out" > /dev/null
  rm -f "$out/.kiota.log"
  # Lock file paths and line endings must not depend on the machine.
  sed -i -e 's/\r$//' $(find "$out" -type f)
  depth=$(echo "$target" | tr -cd '/' | wc -c)
  up=$(printf '../%.0s' $(seq 0 "$depth"))
  sed -i -e "s|\"descriptionLocation\": \"[^\"]*\"|\"descriptionLocation\": \"${up}$2\"|" "$out/kiota-lock.json"

  if [ "$mode" = "--check" ]; then
    if ! diff -ru "$target" "$out"; then
      echo "::error::$target is stale. Run: sh scripts/generate-clients.sh" >&2
      stale=1
    else
      echo "$target is current."
    fi
  else
    rm -rf "$target"
    mkdir -p "$(dirname "$target")"
    cp -r "$out" "$target"
    echo "Wrote $target."
  fi
}

# notification-worker -> booking-api GET /internal/guests/{id}/contact (F-52)
generate src/Notification.Worker/Infrastructure/Contacts/Generated docs/api/booking-internal.yaml '/internal/guests/**' \
  BookingInternalClient Notification.Worker.Infrastructure.Contacts.Generated
# pricing-api -> booking-api GET /internal/rooms (F-53)
generate src/Pricing.Api/Infrastructure/Inventory/Generated docs/api/booking-internal.yaml '/internal/rooms' \
  BookingInternalClient Pricing.Api.Infrastructure.Inventory.Generated
# analytics-api -> booking-api GET /internal/rooms (F-68)
generate src/Analytics.Api/Infrastructure/Inventory/Generated docs/api/booking-internal.yaml '/internal/rooms' \
  BookingInternalClient Analytics.Api.Infrastructure.Inventory.Generated
# booking-api -> pricing-api GET /api/prices/quote (F-53, ADR 0008)
generate src/Booking.Infrastructure/Pricing/Generated docs/api/pricing-api.yaml '/api/prices/quote' \
  PricingApiClient Booking.Infrastructure.Pricing.Generated

exit $stale

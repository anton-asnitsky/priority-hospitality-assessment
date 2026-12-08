#!/bin/sh
# Regenerates the idempotent SQL of every service's migrations (project rule), without the UTF-8 BOM that `dotnet ef`
# writes (psql would fail on it):
#   db/scripts/booking.sql        src/Booking.Infrastructure        (F-34)
#   db/scripts/notification.sql   src/Notification.Worker           (F-52)
#   db/scripts/pricing.sql        src/Pricing.Api                   (F-53)
#   db/scripts/analytics.sql      src/Analytics.Api                 (F-68)
#   db/scripts/loyalty.sql        src/Loyalty.Api                   (F-71)
#   sh db/generate-script.sh           regenerate the committed files
#   sh db/generate-script.sh --check   fail if a committed file is stale (CI)
# Needs a built solution (Release) and `dotnet tool restore`. On Windows run it from Git Bash.
set -eu

cd "$(dirname "$0")/.."
tmp=$(mktemp)
trap 'rm -f "$tmp" "$tmp.clean"' EXIT
status=0

for pair in booking:src/Booking.Infrastructure notification:src/Notification.Worker pricing:src/Pricing.Api analytics:src/Analytics.Api loyalty:src/Loyalty.Api; do
  name=${pair%%:*}
  project=${pair#*:}
  target=db/scripts/$name.sql
  dotnet ef migrations script --idempotent \
    --project "$project" --startup-project "$project" \
    --configuration Release --no-build --output "$tmp" > /dev/null
  # Strip the BOM and any CR so the file is identical on every OS.
  sed -e '1s/^\xEF\xBB\xBF//' -e 's/\r$//' "$tmp" > "$tmp.clean"

  if [ "${1:-}" = "--check" ]; then
    if ! diff -u "$target" "$tmp.clean"; then
      echo "::error::$target is stale. Run: sh db/generate-script.sh" >&2
      status=1
    else
      echo "$target is current."
    fi
  else
    cp "$tmp.clean" "$target"
    echo "Wrote $target."
  fi
done

exit $status

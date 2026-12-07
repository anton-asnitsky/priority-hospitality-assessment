#!/bin/sh
# Regenerates db/scripts/booking.sql, the idempotent SQL of all Booking migrations (project rule),
# without the UTF-8 BOM that `dotnet ef` writes (psql would fail on it).
#   sh db/generate-script.sh           regenerate the committed file
#   sh db/generate-script.sh --check   fail if the committed file is stale (CI)
# Needs a built solution (Release) and `dotnet tool restore`. On Windows run it from Git Bash.
set -eu

cd "$(dirname "$0")/.."
target=db/scripts/booking.sql
tmp=$(mktemp)
trap 'rm -f "$tmp"' EXIT

dotnet ef migrations script --idempotent \
  --project src/Booking.Infrastructure --startup-project src/Booking.Infrastructure \
  --configuration Release --no-build --output "$tmp" > /dev/null
# Strip the BOM and any CR so the file is identical on every OS.
sed -e '1s/^\xEF\xBB\xBF//' -e 's/\r$//' "$tmp" > "$tmp.clean"
mv "$tmp.clean" "$tmp"

if [ "${1:-}" = "--check" ]; then
  if ! diff -u "$target" "$tmp"; then
    echo "::error::$target is stale. Run: sh db/generate-script.sh" >&2
    exit 1
  fi
  echo "$target is current."
else
  cp "$tmp" "$target"
  echo "Wrote $target."
fi

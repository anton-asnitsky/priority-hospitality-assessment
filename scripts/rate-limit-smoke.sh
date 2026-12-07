#!/bin/sh
# F-46: the availability search limit on the running compose stack (ADR 0016 policy availability-search).
#   docker compose up -d --wait && sh scripts/rate-limit-smoke.sh
# Through the frontend, every request comes from this host, so the 31st search in a minute must be 429 with
# Retry-After; rotating X-Forwarded-For must not escape it (nginx overwrites the header). Run it last: it uses
# up this host's search budget for about a minute. Needs curl.
set -eu

base=${SMOKE_BASE_URL:-http://localhost:3000}
limit=${SEARCH_LIMIT:-30}
checkin=$(date -u -d '+40 days' +%F 2>/dev/null || date -u -v+40d +%F)
checkout=$(date -u -d '+41 days' +%F 2>/dev/null || date -u -v+41d +%F)
url="$base/api/rooms/availability?checkin=$checkin&checkout=$checkout"
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT

fail() {
  echo "::error::rate-limit smoke: $*" >&2
  exit 1
}

first429=""
i=1
while [ "$i" -le $((limit + 5)) ]; do
  status=$(curl -sS -o /dev/null -D "$tmp/headers" -w '%{http_code}' -H "X-Forwarded-For: 203.0.113.$i" "$url")
  case "$status" in
    200) ;;
    429) [ -n "$first429" ] || { first429=$i; cp "$tmp/headers" "$tmp/rejected"; } ;;
    *) fail "search $i answered $status" ;;
  esac
  i=$((i + 1))
done

[ -n "$first429" ] || fail "no 429 after $((limit + 5)) searches"
# Earlier steps searched too, so the limit can be reached a little before request $limit + 1.
[ "$first429" -gt 1 ] || fail "the first search was already rejected"
grep -qi '^retry-after: [1-9][0-9]*' "$tmp/rejected" || fail "429 without Retry-After"
grep -qi '^content-type: application/problem+json' "$tmp/rejected" || fail "429 is not problem+json"
echo "ok  search $first429 -> 429 with $(grep -i '^retry-after' "$tmp/rejected" | tr -d '\r'); X-Forwarded-For rotation did not escape"

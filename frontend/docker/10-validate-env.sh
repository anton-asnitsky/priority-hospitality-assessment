#!/bin/sh
# Runs before the template is rendered (20-envsubst-on-templates.sh): HOTEL_TIME_ZONE is written into the
# nginx config and index.html, so only an IANA-shaped id is accepted (F-40 security review).
set -eu
case "${HOTEL_TIME_ZONE:-}" in
  '' | *[!A-Za-z0-9_+/-]*)
    echo "HOTEL_TIME_ZONE must be an IANA time zone id such as Asia/Jerusalem, got '${HOTEL_TIME_ZONE:-}'." >&2
    exit 1
    ;;
esac

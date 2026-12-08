#!/bin/sh
# F-47: option-B-only checks of the stack `pwsh scripts/k8s.ps1 up -Profile full` started (CI job k8s-smoke). The
# application smoke tests (compose-smoke.sh, gateway-smoke.sh) run against it separately, unchanged.
# Covers: NetworkPolicy enforcement (a denied flow times out, an allowed one connects), Pod Security and the pod
# hardening of ADR 0020 section 5, generated secrets (no dev-only value in any Secret), readiness of the full stack,
# a price quote through the gateway and a booking e-mail in Mailpit. Needs kubectl, curl and jq;
# MAILPIT_URL must reach a `kubectl port-forward` of svc/mailpit.
set -eu
# Windows (Git Bash): jq.exe writes CRLF unless -b, and a trailing \r breaks `read` and string comparisons.
if command jq -b -n 1 > /dev/null 2>&1; then jq() { command jq -b "$@"; }; fi

export KUBECONFIG=${KUBECONFIG:-deploy/k8s/.local/kubeconfig}
gw=${GATEWAY_URL:-http://localhost:8080}
mailpit=${MAILPIT_URL:-http://localhost:8025}/api/v1
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT

fail() {
  echo "::error::k8s smoke: $*" >&2
  exit 1
}

# probe <deployment> <host> <port>: "open" if a TCP connection is made, "blocked" if it times out. BusyBox wget is in
# every image under test; a non-HTTP port answers garbage or closes, which still proves the connection was made.
probe() {
  out=$(kubectl -n hotel exec "deploy/$1" -- sh -c "timeout 6 wget -q -T 4 -O /dev/null http://$2:$3/ 2>&1; echo \"exit=\$?\"" 2>&1 || true)
  case "$out" in
    *"timed out"* | *exit=143* | *exit=124*) echo blocked ;;
    *exit=*) echo open ;;
    *) fail "probe $1 -> $2:$3 could not run: $out" ;;
  esac
}

expect_flow() { # expect_flow open|blocked <from> <host> <port>
  result=$(probe "$2" "$3" "$4")
  [ "$result" = "$1" ] || fail "$2 -> $3:$4 is $result, expected $1"
  echo "ok  $2 -> $3:$4 $result"
}

# --- NetworkPolicy (deployment.md 10.4): compose networks, enforced by kindnet ---
expect_flow open booking-api db 5432
expect_flow blocked frontend db 5432
expect_flow open frontend gateway 8080
expect_flow blocked frontend pricing-api 8080
expect_flow blocked frontend analytics-api 8080
expect_flow open gateway analytics-api 8080
expect_flow open analytics-api booking-api 8080
expect_flow blocked analytics-api redis 6379
expect_flow blocked frontend loyalty-api 8080
expect_flow open gateway loyalty-api 8080
expect_flow blocked loyalty-api redis 6379
expect_flow blocked gateway db 5432
expect_flow blocked gateway redis 6379
expect_flow blocked notification-worker redis 6379
expect_flow open booking-api redis 6379
expect_flow blocked booking-api mailpit 1025
expect_flow open notification-worker mailpit 1025
# No pod reaches the internet (only DNS leaves the namespace).
expect_flow blocked booking-api 1.1.1.1 80
# F-64: OTLP from the services to the collector, nothing else (compose network `observability`).
collector=otel-collector.hotel-observability.svc.cluster.local
expect_flow open booking-api "$collector" 4317
expect_flow open notification-worker "$collector" 4317
expect_flow open gateway "$collector" 4317
expect_flow open pricing-api "$collector" 4317
expect_flow open analytics-api "$collector" 4317
expect_flow open loyalty-api "$collector" 4317
expect_flow blocked frontend "$collector" 4317
expect_flow blocked booking-api "$collector" 13133

# --- Pod Security and hardening (ADR 0020 section 5) ---
for ns in hotel hotel-data hotel-observability; do
  kubectl get namespace "$ns" -o json > "$tmp/ns"
  jq -e '.metadata.labels["pod-security.kubernetes.io/enforce"] != null' "$tmp/ns" > /dev/null || fail "$ns has no Pod Security label"
done
for ns in hotel hotel-observability; do
  [ "$(kubectl get namespace "$ns" -o jsonpath='{.metadata.labels.pod-security\.kubernetes\.io/enforce}')" = restricted ] \
    || fail "namespace $ns does not enforce restricted"
done
for ns in hotel hotel-data hotel-observability; do
  kubectl -n "$ns" get pods -o json > "$tmp/pods"
  jq -r '.items[] | select(.status.phase == "Running") | .metadata.name' "$tmp/pods" | while read -r pod; do
    jq -e --arg p "$pod" '.items[] | select(.metadata.name == $p) |
        .spec.automountServiceAccountToken == false
        and .spec.securityContext.runAsNonRoot == true
        and .spec.securityContext.seccompProfile.type == "RuntimeDefault"
        and all(.spec.containers[]; .securityContext.readOnlyRootFilesystem == true
              and .securityContext.allowPrivilegeEscalation == false
              and .securityContext.capabilities.drop == ["ALL"])' "$tmp/pods" > /dev/null \
      || fail "$ns/$pod is not hardened (non-root, read-only root, no capabilities, no token)"
    [ -z "$(kubectl -n "$ns" exec "$pod" -- sh -c 'ls /var/run/secrets/kubernetes.io/serviceaccount 2>/dev/null' 2>/dev/null || true)" ] \
      || fail "$ns/$pod has a service account token mounted"
    echo "ok  $ns/$pod hardened"
  done
done

# --- No ServiceAccount can read the API beyond discovery (threat model T-55: no RBAC bindings) ---
for ns in hotel hotel-data hotel-observability; do
  for sa in $(kubectl -n "$ns" get serviceaccounts -o jsonpath='{.items[*].metadata.name}'); do
    for verb_resource in "get secrets" "list pods" "create pods" "get configmaps"; do
      # shellcheck disable=SC2086 # two words on purpose: verb and resource
      if kubectl auth can-i $verb_resource -n "$ns" --as="system:serviceaccount:$ns:$sa" > /dev/null 2>&1; then
        fail "ServiceAccount $ns/$sa can $verb_resource"
      fi
    done
  done
  kubectl -n "$ns" get serviceaccount default -o jsonpath='{.automountServiceAccountToken}' | grep -qx false \
    || fail "the default ServiceAccount of $ns automounts a token"
done
echo "ok  no ServiceAccount can read secrets or pods; default ServiceAccounts mount no token"

# --- Secrets are generated: no committed dev-only default reaches the cluster ---
for ns in hotel hotel-data hotel-observability; do
  if kubectl -n "$ns" get secrets -o json | jq -r '.items[].data // {} | .[]' | while read -r v; do printf '%s' "$v" | base64 -d; echo; done | grep -q 'dev-only'; then
    fail "a Secret in $ns holds a dev-only default"
  fi
done
echo "ok  no dev-only values in any Secret"

# --- Full profile: readiness, pricing through the gateway, e-mail through Mailpit ---
for d in booking-api frontend gateway pricing-api analytics-api loyalty-api notification-worker; do
  kubectl -n hotel rollout status "deployment/$d" --timeout=120s > /dev/null || fail "$d is not ready"
done
kubectl -n hotel exec deploy/booking-api -- wget -qO- http://127.0.0.1:8080/health/ready > "$tmp/ready"
grep -q Healthy "$tmp/ready" || fail "booking-api readiness is not Healthy: $(cat "$tmp/ready")"
echo "ok  booking-api ready (database, cache, broker, pricing)"

checkin=$(date -u -d '+40 days' +%F)
checkout=$(date -u -d '+42 days' +%F)
status=$(curl -sS -o "$tmp/quote" -w '%{http_code}' "$gw/api/prices/quote?roomType=Suite&checkin=$checkin&checkout=$checkout")
[ "$status" = 200 ] || fail "quote through the gateway answered $status: $(cat "$tmp/quote")"
jq -e '.source == "PricingService"' "$tmp/quote" > /dev/null || fail "quote did not come from pricing-api: $(cat "$tmp/quote")"
echo "ok  price quote from pricing-api through the gateway"

# F-68: analytics-api through the gateway, Staff only; the inventory came from booking-api over the allowed flow.
kubectl -n hotel exec deploy/analytics-api -- wget -qO- http://127.0.0.1:8080/health/ready | grep -q Healthy \
  || fail "analytics-api readiness is not Healthy (database, inventory or consumer)"
staff=$(curl -sS -H 'Content-Type: application/json' -d '{"username":"staff","password":"staff-demo"}' "$gw/api/auth/token" | jq -r .accessToken)
[ -n "$staff" ] && [ "$staff" != null ] || fail "staff sign-in failed"
[ "$(curl -sS -o /dev/null -w '%{http_code}' "$gw/api/analytics/occupancy?from=$checkin&to=$checkout")" = 401 ] || fail "analytics without a token is not 401"
status=$(curl -sS -o "$tmp/occupancy" -w '%{http_code}' -H "Authorization: Bearer $staff" "$gw/api/analytics/occupancy?from=$checkin&to=$checkout")
[ "$status" = 200 ] || fail "staff occupancy answered $status: $(cat "$tmp/occupancy")"
jq -e '[.days[].roomsAvailable] | all(. == 12)' "$tmp/occupancy" > /dev/null || fail "analytics inventory is not 12 rooms: $(cat "$tmp/occupancy")"
echo "ok  analytics occupancy through the gateway (Staff, 12 sellable rooms), 401 without a token"

# F-71: loyalty-api through the gateway: database, consumer and outbox ready; tiers need a token.
kubectl -n hotel exec deploy/loyalty-api -- wget -qO- http://127.0.0.1:8080/health/ready | grep -q Healthy \
  || fail "loyalty-api readiness is not Healthy (database, consumer or outbox)"
[ "$(curl -sS -o /dev/null -w '%{http_code}' "$gw/api/loyalty/tiers")" = 401 ] || fail "loyalty without a token is not 401"
status=$(curl -sS -o "$tmp/tiers" -w '%{http_code}' -H "Authorization: Bearer $staff" "$gw/api/loyalty/tiers")
[ "$status" = 200 ] || fail "loyalty tiers answered $status: $(cat "$tmp/tiers")"
jq -e '[.[].tier] == ["Silver","Gold","Platinum"]' "$tmp/tiers" > /dev/null || fail "unexpected tiers: $(cat "$tmp/tiers")"
echo "ok  loyalty tiers through the gateway, 401 without a token"

token=$(curl -sS -H 'Content-Type: application/json' -d '{"username":"guest1","password":"guest1-demo"}' "$gw/api/auth/token" | jq -r .accessToken)
[ -n "$token" ] && [ "$token" != null ] || fail "demo sign-in failed"
curl -sS -o "$tmp/avail" "$gw/api/rooms/availability?checkin=$checkin&checkout=$checkout"
room=$(jq -r '.rooms[0].roomId // empty' "$tmp/avail")
[ -n "$room" ] || fail "no room available"
status=$(curl -sS -o "$tmp/booking" -w '%{http_code}' -H "Authorization: Bearer $token" -H 'Content-Type: application/json' \
  -d "{\"roomId\":$room,\"checkIn\":\"$checkin\",\"checkOut\":\"$checkout\"}" "$gw/api/bookings")
[ "$status" = 201 ] || fail "booking answered $status: $(cat "$tmp/booking")"
booking=$(jq -r .id "$tmp/booking")
for i in $(seq 1 60); do
  curl -sS "$mailpit/search?query=$booking" > "$tmp/mail" || true
  [ "$(jq '.messages_count // 0' "$tmp/mail" 2>/dev/null || echo 0)" -ge 1 ] && break
  sleep 1
done
[ "$(jq '.messages_count // 0' "$tmp/mail")" -ge 1 ] || fail "no e-mail about booking $booking in Mailpit"
echo "ok  booking $booking: event -> RabbitMQ -> notification-worker -> Mailpit"

echo "k8s smoke test passed"

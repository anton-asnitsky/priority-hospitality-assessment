#!/bin/sh
# F-47: `docker compose logs --no-log-prefix <service>` for option B (the smoke scripts' SMOKE_LOGS_CMD).
set -eu
exec kubectl --kubeconfig "${KUBECONFIG:-deploy/k8s/.local/kubeconfig}" -n hotel logs "deployment/$1" --all-containers --tail=-1

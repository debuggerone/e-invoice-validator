#!/usr/bin/env bash
set -euo pipefail
work="$(mktemp -d "$(pwd)/var/api-worker-sandbox.XXXXXXXX")"
pid=''
cleanup() { if [[ -n "$pid" ]]; then kill "$pid" 2>/dev/null || true; wait "$pid" 2>/dev/null || true; fi; rm -rf "$work"; }
trap cleanup EXIT
source tests/Smoke/synthetic-rule-package.sh
cat > "$work/worker/worker" <<'SH'
#!/bin/sh
[ ! -e /etc/passwd ] && [ -z "$EINVOICE_API_KEY" ] || exit 1
/usr/bin/cat >/dev/null
printf '%s' '{"Result":{"Issues":[],"Complete":true},"Error":null}'
SH
chmod +x "$work/worker/worker"
export EINVOICE_API_KEY=synthetic-key EINVOICE_RULE_PACKAGE_PATH="$work/package" EINVOICE_RULE_VERSION=1
export EINVOICE_VALIDATION_BWRAP="$(command -v bwrap)"
unset EINVOICE_VALIDATION_WORKER EINVOICE_VALIDATION_WORKER_ROOT
set +e
timeout 15s dotnet run --project src/EInvoice.Api --no-build >"$work/error.log" 2>&1
status=$?
set -e
[[ "$status" != 0 && "$status" != 124 ]] && grep -q 'must be configured together' "$work/error.log"
export EINVOICE_VALIDATION_WORKER_ROOT="$work/worker"
set +e
timeout 15s dotnet run --project src/EInvoice.Api --no-build >"$work/error.log" 2>&1
status=$?
set -e
[[ "$status" != 0 && "$status" != 124 ]] && grep -q 'requires EINVOICE_VALIDATION_WORKER' "$work/error.log"
export EINVOICE_VALIDATION_WORKER="$work/worker/worker"
unset EINVOICE_VALIDATION_BWRAP
set +e
timeout 15s dotnet run --project src/EInvoice.Api --no-build >"$work/error.log" 2>&1
status=$?
set -e
[[ "$status" != 0 && "$status" != 124 ]] && grep -q 'must be configured together' "$work/error.log"
export EINVOICE_VALIDATION_BWRAP="$(command -v bwrap)" EINVOICE_VALIDATION_WORKER_ROOT=relative
set +e
timeout 15s dotnet run --project src/EInvoice.Api --no-build >"$work/error.log" 2>&1
status=$?
set -e
[[ "$status" != 0 && "$status" != 124 ]] && grep -q 'Invalid validation worker limits' "$work/error.log"
export EINVOICE_VALIDATION_WORKER_ROOT="$work/worker" EINVOICE_VALIDATION_WORKER=relative
set +e
timeout 15s dotnet run --project src/EInvoice.Api --no-build >"$work/error.log" 2>&1
status=$?
set -e
[[ "$status" != 0 && "$status" != 124 ]] && grep -q 'must be an absolute path' "$work/error.log"
export EINVOICE_VALIDATION_WORKER="$work/worker/worker"
port=$(python3 -c 'import socket; s=socket.socket(); s.bind(("127.0.0.1",0)); print(s.getsockname()[1]); s.close()')
EINVOICE_ROUTE_INVENTORY="$work/routes.json" ASPNETCORE_URLS="http://127.0.0.1:$port" dotnet run --project src/EInvoice.Api --no-build >"$work/api.log" 2>&1 &
pid=$!
for _ in $(seq 1 100); do if curl --silent --fail "http://127.0.0.1:$port/healthz" >/dev/null; then break; fi; kill -0 "$pid"; sleep 0.1; done
curl --silent --fail -H 'Authorization: Bearer synthetic-key' -H 'Content-Type: application/xml' --data '<invoice/>' "http://127.0.0.1:$port/v1/invoices/validate" > "$work/result.json"
python3 - "$work/result.json" <<'PY'
import json, sys
with open(sys.argv[1], encoding='utf-8') as f:
    result=json.load(f)
assert result['complete'] and result['isValid'], result
PY

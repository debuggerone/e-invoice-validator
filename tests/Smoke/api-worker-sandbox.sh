#!/usr/bin/env bash
set -euo pipefail
work="$(mktemp -d "$(pwd)/var/api-worker-sandbox.XXXXXXXX")"
pid=''
cleanup() { if [[ -n "$pid" ]]; then kill "$pid" 2>/dev/null || true; wait "$pid" 2>/dev/null || true; fi; rm -rf "$work"; }
trap cleanup EXIT
mkdir -p "$work/package" "$work/worker"
cat > "$work/package/schema.xsd" <<'XSD'
<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:element name="invoice" type="xs:string"/></xs:schema>
XSD
cat > "$work/package/rules.xsl" <<'XSL'
<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:svrl="http://purl.oclc.org/dsdl/svrl"><xsl:template match="/"><svrl:schematron-output/></xsl:template></xsl:stylesheet>
XSL
schema_hash=$(sha256sum "$work/package/schema.xsd" | cut -d' ' -f1)
rule_hash=$(sha256sum "$work/package/rules.xsl" | cut -d' ' -f1)
cat > "$work/package/manifest.json" <<JSON
{"schemaVersion":1,"standard":"zugferd","version":"1","artifacts":{"schema":{"path":"schema.xsd","sha256":"$schema_hash","source":"https://example.org/schema","license":"test","distribution":"bundled"},"rules":{"path":"rules.xsl","sha256":"$rule_hash","source":"https://example.org/rules","license":"test","distribution":"bundled"}},"profiles":{"test":{"syntax":"CrossIndustryInvoice","documentIdentifiers":["test"],"steps":[{"id":"schema","type":"xsd","artifact":"schema","resultFormat":"schema-diagnostics","onFailure":"stop"},{"id":"rules","type":"xslt","artifact":"rules","resultFormat":"svrl","onFailure":"continue"}]}}}
JSON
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
python3 scripts/check_api_inventory.py "$work/routes.json"
base="http://127.0.0.1:$port/v1/invoices"
auth='Authorization: Bearer synthetic-key'
body='[{"id":"one","xml":"PGludm9pY2UvPg=="},{"id":"two","xml":"PGludm9pY2UvPg=="}]'
curl -fsS -H "$auth" --json "$body" "$base/validate-batch" > "$work/rows"
jq -se 'length == 2 and (map(.id) | sort) == ["one","two"] and all(.[]; (.ruleManifestSha256 | length) == 64 and (.sha256 | length) == 64)' "$work/rows"
submit() { curl -fsS -H "$auth" -H 'Prefer: respond-async' --json "$body" "$base/validate-batch" | jq -er .id; }
job=$(submit)
test "$job" = "$(submit)"
for _ in $(seq 1 80); do
    code=$(curl -sS -H "$auth" -o "$work/job" -w '%{http_code}' "$base/validation-jobs/$job")
    if [[ "$code" == 200 ]]; then break; fi
    test "$code" = 202
    sleep .25
done
test "$code" = 200
diff <(jq -sS 'sort_by(.index)' "$work/rows") <(jq -sS 'sort_by(.index)' "$work/job")
test "$(curl -sS -H "$auth" -o /dev/null -w '%{http_code}' --json "${body/two/one}" "$base/validate-batch")" = 400

#!/usr/bin/env bash
# The normal development API and the optional KoSIT adapter evaluate the same two public examples.
set -euo pipefail
work=$(mktemp -d "$PWD/var/ci/http-contract.XXXXXXXX")
pid=''
cleanup() {
  if [[ -n "$pid" ]]; then kill "$pid" 2>/dev/null || true; wait "$pid" 2>/dev/null || true; fi
  rm -rf "$work"
}
trap cleanup EXIT
export EINVOICE_API_KEY=synthetic-local-contract EINVOICE_RULE_VERSION=2026-08-31
export EINVOICE_RULE_PACKAGE_PATH="$PWD/var/ci/extracted/xrechnung-3.0.2-validator-configuration-2026-08-31"
export EINVOICE_KOSIT_JAVA="$(command -v java)" EINVOICE_KOSIT_WORK="$work"
export EINVOICE_KOSIT_JAR="$PWD/var/ci/validator-1.6.3-standalone.jar"
export EINVOICE_KOSIT_ZIP="$PWD/var/ci/downloads/xrechnung-3.0.2-validator-configuration-2026-08-31.zip"
port=$(python3 -c 'import socket; s=socket.socket(); s.bind(("127.0.0.1",0)); print(s.getsockname()[1]); s.close()')
export ASPNETCORE_URLS="http://127.0.0.1:$port"
dotnet build src/EInvoice.Api
dotnet run --no-build --no-launch-profile --project src/EInvoice.Api >"$work/api.log" 2>&1 &
pid=$!
for _ in $(seq 1 200); do
  if curl -sf "$ASPNETCORE_URLS/healthz" >/dev/null; then break; fi
  kill -0 "$pid" || { cat "$work/api.log"; exit 1; }
  sleep .2
done
base="$ASPNETCORE_URLS/v1/invoices"
valid=tests/Conformance/generated/xrechnung-ubl-invoice/positive-complete.xml
rejected=tests/Examples/invalid-invoice-type.xml
auth="Authorization: Bearer $EINVOICE_API_KEY"
xml=(curl -fsS --max-time 100 -H "$auth" -H 'Content-Type: application/xml')
"${xml[@]}" --data-binary "@$rejected" "$base/validate?language=de" > "$work/de.json"
"${xml[@]}" --data-binary "@$rejected" "$base/validate?language=en" > "$work/en.json"
jq -es 'all(.[]; .outcome == "rejected" and .calculations == null and any(.guidance[]; .rule == "BR-CL-01")) and
  (.[0].guidance | map(select(.rule == "BR-CL-01"))[0].hint) != (.[1].guidance | map(select(.rule == "BR-CL-01"))[0].hint)' "$work/de.json" "$work/en.json"
"${xml[@]}" --data-binary "@$valid" -D "$work/headers" "$base/kosit" > "$work/report.xml"
grep -qi '^X-KoSIT-Decision: accept' "$work/headers"
grep -q scenarioMatched "$work/report.xml"
"${xml[@]}" --data-binary "@$rejected" -D "$work/headers" "$base/kosit?format=html" > "$work/report.html"
grep -qi '^X-KoSIT-Decision: reject' "$work/headers"
grep -q BR-CL-01 "$work/report.html"
jq -n --arg valid "$(base64 -w0 "$valid")" --arg invalid "$(base64 -w0 "$rejected")" \
  '[{id:"A",xml:$valid},{id:"B",xml:$invalid},{id:"C",xml:"PA=="}]' > "$work/batch.json"
curl -fsS -H "$auth" --json "@$work/batch.json" "$base/validate-batch" |
  jq -se 'sort_by(.index) | length == 3 and .[0].outcome == "valid" and .[1].outcome == "rejected" and
    .[2].outcome != "valid" and all(.[]; .ruleVersion == "2026-08-31" and (.ruleManifestSha256 | length) == 64)'

#!/usr/bin/env bash
# Inputs must be synthetic, and the source PDF must have extractable text.
set -euo pipefail
if [ "$#" -ne 12 ] && [ "$#" -ne 14 ]; then
  echo "Usage: $0 <cli.dll> <worker> <rules> <version> <invoice.json> <source.pdf> <profile> <icc> <gs> <qpdf> <verapdf> <pdftotext> [api.dll port]" >&2
  exit 64
fi
cli=$1 worker=$2 rules=$3 version=$4 invoice=$5 source=$6 profile=$7 icc=$8 gs=$9
qpdf=${10} vera=${11} pdftext=${12}
mkdir -p "$(pwd)/var/ci/tmp"
scratch=$(mktemp -d "$(pwd)/var/ci/tmp/erp-pdf.XXXXXXXX")
api_pid=
cleanup() {
  status=$?
  if [ "$status" -ne 0 ]; then
    [ ! -f "$scratch/api.log" ] || tail -80 "$scratch/api.log" >&2
    for diagnostic in "$scratch"/*diagnostics.json; do
      [ ! -f "$diagnostic" ] || { printf 'Diagnostic from %s:\n' "$(basename "$diagnostic")" >&2; cat "$diagnostic" >&2; }
    done
  fi
  if [ -n "$api_pid" ]; then kill "$api_pid" 2>/dev/null || true; wait "$api_pid" 2>/dev/null || true; fi
  rm -rf "$scratch"
}
trap cleanup EXIT
EINVOICE_VALIDATION_WORKER="$worker" dotnet "$cli" issue-existing-pdf "$rules" "$version" "$invoice" "$source" "$scratch/hybrid.pdf" "$profile" "$icc" "$gs" "$qpdf" "$vera" "$pdftext" "$scratch/work" 2> "$scratch/diagnostics.json"
dotnet "$cli" extract-pdf "$scratch/hybrid.pdf" "$scratch/extracted.xml" "$qpdf" "$vera" "$scratch/work" 2> "$scratch/extract-diagnostics.json"
EINVOICE_VALIDATION_WORKER="$worker" dotnet "$cli" issue-xml "$rules" "$version" "$invoice" "$scratch/expected.xml" 2> "$scratch/xml-diagnostics.json"
cmp "$scratch/extracted.xml" "$scratch/expected.xml"
EINVOICE_VALIDATION_WORKER="$worker" dotnet "$cli" embed-pdf "$rules" "$version" "$invoice" "$source" "$scratch/from-template.pdf" "$profile" "$qpdf" "$vera" "$scratch/work" 2> "$scratch/embed-diagnostics.json"
dotnet "$cli" extract-pdf "$scratch/from-template.pdf" "$scratch/template-xml" "$qpdf" "$vera" "$scratch/work" 2> "$scratch/template-extract-diagnostics.json"
cmp "$scratch/template-xml" "$scratch/expected.xml"
"$vera" --format xml --flavour 3b "$scratch/hybrid.pdf" > "$scratch/verification.xml"
"$qpdf" --show-npages "$source" > "$scratch/pages-before"
"$qpdf" --show-npages "$scratch/hybrid.pdf" > "$scratch/pages-after"
cmp "$scratch/pages-before" "$scratch/pages-after"
"$pdftext" -enc UTF-8 -layout "$source" "$scratch/before.txt"
"$pdftext" -enc UTF-8 -layout "$scratch/hybrid.pdf" "$scratch/after.txt"
cmp "$scratch/before.txt" "$scratch/after.txt"
python3 - "$scratch/verification.xml" <<'PY'
import sys, xml.etree.ElementTree as ET
root = ET.parse(sys.argv[1]).getroot()
reports = [x for x in root.iter() if x.tag.split('}')[-1] == 'validationReport']
if len(reports) != 1 or reports[0].get('isCompliant') != 'true':
    raise SystemExit('Independent PDF/A validation did not confirm compliance')
PY
if [ "$#" -eq 14 ]; then
  api=${13} port=${14}
  python3 - "$invoice" "$source" "$scratch/request.json" <<'PY'
import base64, json, sys
from pathlib import Path
invoice = Path(sys.argv[1]).read_text(encoding='utf-8').strip()
json.loads(invoice)
Path(sys.argv[3]).write_text('{"invoice":' + invoice + ',"pdf":' + json.dumps(base64.b64encode(Path(sys.argv[2]).read_bytes()).decode('ascii')) + '}', encoding='utf-8')
Path(sys.argv[3]).with_name('shared-invoice.json').write_text(invoice, encoding='utf-8')
PY
  mkdir -m 700 "$scratch/idempotency"
  env -u EINVOICE_HYBRID_FONT_PATH EINVOICE_API_KEY=synthetic-test EINVOICE_RULE_PACKAGE_PATH="$rules" EINVOICE_RULE_VERSION="$version" EINVOICE_VALIDATION_WORKER="$worker" EINVOICE_TRUST_MODE=development EINVOICE_IDEMPOTENCY_PATH="$scratch/idempotency" EINVOICE_QPDF_PATH="$qpdf" EINVOICE_VERAPDF_PATH="$vera" EINVOICE_PDFTOTEXT_PATH="$pdftext" EINVOICE_GHOSTSCRIPT_PATH="$gs" EINVOICE_HYBRID_ICC_PATH="$icc" EINVOICE_HYBRID_WORK_PATH="$scratch/api-work" ASPNETCORE_URLS="http://127.0.0.1:$port" dotnet "$api" > "$scratch/api.log" 2>&1 &
  api_pid=$!
  ready=false
  for _ in {1..60}; do
    if curl -fsS "http://127.0.0.1:$port/healthz" > /dev/null; then ready=true; break; fi
    if ! kill -0 "$api_pid" 2>/dev/null; then exit 1; fi
    sleep 1
  done
  [ "$ready" = true ]
  profile_query=$(python3 -c 'import sys,urllib.parse; print(urllib.parse.quote(sys.argv[1], safe=""))' "$profile")
  for convert in true false; do
    status=$(curl -sS -o "$scratch/api-$convert.pdf" -w '%{http_code}' -H 'Authorization: Bearer synthetic-test' -H 'Content-Type: application/json' --data-binary "@$scratch/request.json" "http://127.0.0.1:$port/v1/invoices/issue-existing-pdf?profile=$profile_query&convert=$convert")
    [ "$status" = 200 ]
    dotnet "$cli" extract-pdf "$scratch/api-$convert.pdf" "$scratch/api-$convert.xml" "$qpdf" "$vera" "$scratch/work" 2> "$scratch/api-extract-$convert.json"
    cmp "$scratch/api-$convert.xml" "$scratch/expected.xml"
    "$pdftext" -enc UTF-8 -layout "$scratch/api-$convert.pdf" "$scratch/api-$convert.txt"
    cmp "$scratch/before.txt" "$scratch/api-$convert.txt"
  done
  status=$(curl -sS -D "$scratch/unsupported-headers" -o "$scratch/unsupported.json" -w '%{http_code}' -H 'Authorization: Bearer synthetic-test' -H 'Content-Type: application/json' --data-binary "@$scratch/request.json" "http://127.0.0.1:$port/v1/invoices/issue-existing-pdf?profile=UNKNOWN&convert=false")
  [ "$status" = 503 ]
  python3 -c 'import json,sys; result=json.load(open(sys.argv[1])); assert result["outcome"] == "incomplete" and result["complete"] is False and result["issues"]' "$scratch/unsupported.json"
  grep -qi '^Cache-Control: no-store' "$scratch/unsupported-headers"
  echo "Runner-user threads before shared CLI: $(ps -u "$(id -u)" -T --no-headers | wc -l)"
  EINVOICE_IDEMPOTENCY_PATH="$scratch/idempotency" EINVOICE_IDEMPOTENCY_KEY=template-cli EINVOICE_IDEMPOTENCY_MODE=shared-v1 EINVOICE_VALIDATION_WORKER="$worker" dotnet "$cli" embed-pdf "$rules" "$version" "$scratch/shared-invoice.json" "$source" "$scratch/shared-template.pdf" "$profile" "$qpdf" "$vera" "$scratch/work"
  status=$(curl -sS -D "$scratch/template-headers" -o "$scratch/shared-template-http.pdf" -w '%{http_code}' -H 'Authorization: Bearer synthetic-test' -H 'Content-Type: application/json' -H 'Idempotency-Key: template-cli' -H 'Idempotency-Mode: shared-v1' --data-binary "@$scratch/request.json" "http://127.0.0.1:$port/v1/invoices/issue-existing-pdf?profile=$profile_query&convert=false")
  [ "$status" = 200 ]
  grep -qi '^Idempotency-Replayed: true' "$scratch/template-headers"
  cmp "$scratch/shared-template.pdf" "$scratch/shared-template-http.pdf"
  status=$(curl -sS -o "$scratch/shared-converted-http.pdf" -w '%{http_code}' -H 'Authorization: Bearer synthetic-test' -H 'Content-Type: application/json' -H 'Idempotency-Key: converted-http' -H 'Idempotency-Mode: shared-v1' --data-binary "@$scratch/request.json" "http://127.0.0.1:$port/v1/invoices/issue-existing-pdf?profile=$profile_query&convert=true")
  [ "$status" = 200 ]
  EINVOICE_IDEMPOTENCY_PATH="$scratch/idempotency" EINVOICE_IDEMPOTENCY_KEY=converted-http EINVOICE_IDEMPOTENCY_MODE=shared-v1 EINVOICE_VALIDATION_WORKER="$worker" dotnet "$cli" issue-existing-pdf "$rules" "$version" "$scratch/shared-invoice.json" "$source" "$scratch/shared-converted-cli.pdf" "$profile" "$icc" "$gs" "$qpdf" "$vera" "$pdftext" "$scratch/work"
  cmp "$scratch/shared-converted-http.pdf" "$scratch/shared-converted-cli.pdf"
fi
echo 'Existing PDF conversion and independent PDF/A checks passed.'

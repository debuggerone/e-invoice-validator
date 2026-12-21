#!/usr/bin/env bash
# Run after integration with synthetic CII invoice input and licensed test tools.
set -euo pipefail
if [ "$#" -ne 10 ]; then
  echo "Usage: $0 <cli.dll> <api.dll> <worker> <rules> <version> <invoice.json> <qpdf> <verapdf> <icc> <font>" >&2
  exit 64
fi
cli=$1 api=$2 worker=$3 rules=$4 version=$5 invoice=$6 qpdf=$7 vera=$8 icc=$9 font=${10}
pdftext=$(command -v pdftotext)
mkdir -p "$(pwd)/var/ci/tmp"
scratch=$(mktemp -d "$(pwd)/var/ci/tmp/erp-pdf-parity.XXXXXXXX")
mkdir -m 700 "$scratch/idempotency"
api_pid=
cleanup() {
  if [ -n "$api_pid" ]; then kill "$api_pid" 2>/dev/null || true; wait "$api_pid" 2>/dev/null || true; fi
  rm -rf "$scratch"
}
trap cleanup EXIT
EINVOICE_VALIDATION_WORKER="$worker" dotnet "$cli" issue-pdf "$rules" "$version" "$invoice" "$scratch/cli.pdf" XRECHNUNG "$icc" "$font" "$qpdf" "$vera" "$scratch/work" --culture=de-DE --design=Modern
for tool in relative-qpdf "$scratch/missing-qpdf"; do
  status=0
  EINVOICE_VALIDATION_WORKER="$worker" dotnet "$cli" issue-pdf "$rules" "$version" "$invoice" "$scratch/failed.pdf" XRECHNUNG "$icc" "$font" "$tool" "$vera" "$scratch/work" >"$scratch/out" 2>"$scratch/error" || status=$?
  test "$status" = 3 && test ! -s "$scratch/out" && test ! -e "$scratch/failed.pdf" || exit 1
  python3 -c 'import json,sys; assert json.loads(open(sys.argv[1]).read().splitlines()[-1])["outcome"] == "incomplete"' "$scratch/error"
done
env -u EINVOICE_GHOSTSCRIPT_PATH EINVOICE_API_KEY=synthetic-test EINVOICE_RULE_PACKAGE_PATH="$rules" EINVOICE_RULE_VERSION="$version" EINVOICE_VALIDATION_WORKER="$worker" EINVOICE_TRUST_MODE=development EINVOICE_IDEMPOTENCY_PATH="$scratch/idempotency" EINVOICE_QPDF_PATH="$qpdf" EINVOICE_VERAPDF_PATH="$vera" EINVOICE_PDFTOTEXT_PATH="$pdftext" EINVOICE_HYBRID_ICC_PATH="$icc" EINVOICE_HYBRID_FONT_PATH="$font" EINVOICE_HYBRID_WORK_PATH="$scratch/api-work" ASPNETCORE_URLS='http://127.0.0.1:15850' dotnet "$api" > "$scratch/api.log" 2>&1 &
api_pid=$!
ready=false
for _ in {1..60}; do
  if curl -fsS 'http://127.0.0.1:15850/healthz' > /dev/null; then ready=true; break; fi
  if ! kill -0 "$api_pid" 2>/dev/null; then exit 1; fi
  sleep 1
done
[ "$ready" = true ]
curl -fsS -o "$scratch/full-capabilities.json" -H 'Authorization: Bearer synthetic-test' 'http://127.0.0.1:15850/v1/invoices/capabilities'
python3 - "$scratch/full-capabilities.json" <<'PY'
import json, sys
with open(sys.argv[1], encoding='utf-8') as f: caps = json.load(f)
assert all(caps[k] for k in ('hybridExtractionConfigured', 'existingPdfEmbeddingConfigured',
    'hybridIssuanceConfigured', 'hybridComparisonConfigured', 'hybridHtmlRenderingConfigured'))
assert not caps['existingPdfConversionConfigured']  # Ghostscript was not configured.
PY
status=$(curl -sS -o "$scratch/api.pdf" -w '%{http_code}' -H 'Authorization: Bearer synthetic-test' -H 'Content-Type: application/json' --data-binary "@$invoice" 'http://127.0.0.1:15850/v1/invoices/issue-pdf?profile=XRECHNUNG&culture=de-DE&design=Modern')
[ "$status" = 200 ]
status=0
EINVOICE_VALIDATION_WORKER="$worker" dotnet "$cli" issue-pdf "$rules" "$version" "$invoice" "$scratch/unsupported.pdf" UNKNOWN "$icc" "$font" "$qpdf" "$vera" "$scratch/work" 2> "$scratch/unsupported-cli.json" || status=$?
[ "$status" = 3 ]
[ ! -e "$scratch/unsupported.pdf" ]
status=$(curl -sS -D "$scratch/unsupported-headers" -o "$scratch/unsupported-api.json" -w '%{http_code}' -H 'Authorization: Bearer synthetic-test' -H 'Content-Type: application/json' --data-binary "@$invoice" 'http://127.0.0.1:15850/v1/invoices/issue-pdf?profile=UNKNOWN')
[ "$status" = 503 ]
python3 -c 'import json,sys; result=json.load(open(sys.argv[1])); assert result["outcome"] == "incomplete" and result["complete"] is False and result["issues"]' "$scratch/unsupported-api.json"
grep -qi '^Cache-Control: no-store' "$scratch/unsupported-headers"
EINVOICE_IDEMPOTENCY_PATH="$scratch/idempotency" EINVOICE_IDEMPOTENCY_KEY=pdf-cli-first EINVOICE_IDEMPOTENCY_MODE=shared-v1 EINVOICE_VALIDATION_WORKER="$worker" dotnet "$cli" issue-pdf "$rules" "$version" "$invoice" "$scratch/shared-cli.pdf" XRECHNUNG "$icc" "$font" "$qpdf" "$vera" "$scratch/work" --culture=de-DE --design=Modern
status=$(curl -sS -D "$scratch/pdf-headers" -o "$scratch/shared-api.pdf" -w '%{http_code}' -H 'Authorization: Bearer synthetic-test' -H 'Content-Type: application/json' -H 'Idempotency-Key: pdf-cli-first' -H 'Idempotency-Mode: shared-v1' --data-binary "@$invoice" 'http://127.0.0.1:15850/v1/invoices/issue-pdf?profile=XRECHNUNG&culture=de-DE&design=Modern')
[ "$status" = 200 ]
grep -qi '^Idempotency-Replayed: true' "$scratch/pdf-headers"
cmp "$scratch/shared-cli.pdf" "$scratch/shared-api.pdf"
cp "$icc" "$scratch/changed.icc"
printf 'x' >> "$scratch/changed.icc"
status=0
EINVOICE_IDEMPOTENCY_PATH="$scratch/idempotency" EINVOICE_IDEMPOTENCY_KEY=pdf-cli-first EINVOICE_IDEMPOTENCY_MODE=shared-v1 EINVOICE_VALIDATION_WORKER="$worker" dotnet "$cli" issue-pdf "$rules" "$version" "$invoice" "$scratch/conflict.pdf" XRECHNUNG "$scratch/changed.icc" "$font" "$qpdf" "$vera" "$scratch/work" --culture=de-DE --design=Modern 2> "$scratch/pdf-conflict.json" || status=$?
[ "$status" = 2 ]
[ ! -e "$scratch/conflict.pdf" ]
status=$(curl -sS -o /dev/null -w '%{http_code}' -H 'Authorization: Bearer synthetic-test' -H 'Content-Type: application/json' -H 'Idempotency-Key: pdf-cli-first' -H 'Idempotency-Mode: shared-v1' --data-binary "@$invoice" 'http://127.0.0.1:15850/v1/invoices/issue-pdf?profile=XRECHNUNG&culture=de-DE&design=Classic')
[ "$status" = 409 ]
status=$(curl -sS -o "$scratch/api-first.pdf" -w '%{http_code}' -H 'Authorization: Bearer synthetic-test' -H 'Content-Type: application/json' -H 'Idempotency-Key: pdf-api-first' -H 'Idempotency-Mode: shared-v1' --data-binary "@$invoice" 'http://127.0.0.1:15850/v1/invoices/issue-pdf?profile=XRECHNUNG&culture=de-DE&design=Modern')
[ "$status" = 200 ]
EINVOICE_IDEMPOTENCY_PATH="$scratch/idempotency" EINVOICE_IDEMPOTENCY_KEY=pdf-api-first EINVOICE_IDEMPOTENCY_MODE=shared-v1 EINVOICE_VALIDATION_WORKER="$worker" dotnet "$cli" issue-pdf "$rules" "$version" "$invoice" "$scratch/cli-replay.pdf" XRECHNUNG "$icc" "$font" "$qpdf" "$vera" "$scratch/work" --culture=de-DE --design=Modern
cmp "$scratch/api-first.pdf" "$scratch/cli-replay.pdf"
dotnet "$cli" extract-pdf "$scratch/cli.pdf" "$scratch/cli.xml" "$qpdf" "$vera" "$scratch/work"
dotnet "$cli" extract-pdf "$scratch/api.pdf" "$scratch/api.xml" "$qpdf" "$vera" "$scratch/work"
cmp "$scratch/cli.xml" "$scratch/api.xml"
EINVOICE_QPDF_PATH="$qpdf" EINVOICE_VERAPDF_PATH="$vera" EINVOICE_HYBRID_WORK_PATH="$scratch/work" dotnet "$cli" render-html pdf "$scratch/cli.pdf" "$scratch/hybrid.html" de-DE 3b factur-x
dotnet "$cli" render-html xml "$scratch/cli.xml" "$scratch/xml.html" de-DE
cmp "$scratch/hybrid.html" "$scratch/xml.html"
status=$(curl -sS -o "$scratch/api-hybrid.html" -w '%{http_code}' -H 'Authorization: Bearer synthetic-test' -H 'Content-Type: application/pdf' --data-binary "@$scratch/cli.pdf" 'http://127.0.0.1:15850/v1/invoices/render-html?culture=de-DE&level=3b&jurisdiction=factur-x')
[ "$status" = 200 ]
cmp "$scratch/hybrid.html" "$scratch/api-hybrid.html"
pdftotext -enc UTF-8 -layout "$scratch/cli.pdf" "$scratch/cli.txt"
pdftotext -enc UTF-8 -layout "$scratch/api.pdf" "$scratch/api.txt"
cmp "$scratch/cli.txt" "$scratch/api.txt"
status=0
dotnet "$cli" compare-pdf - de-DE "$qpdf" "$vera" "$pdftext" "$scratch/work" 3b germany < "$scratch/cli.pdf" > "$scratch/cli-comparison.json" || status=$?
[[ "$status" = 0 || "$status" = 2 || "$status" = 3 ]]
status=$(curl -sS -o "$scratch/api-comparison.json" -w '%{http_code}' -H 'Authorization: Bearer synthetic-test' -H 'Content-Type: application/pdf' --data-binary "@$scratch/cli.pdf" 'http://127.0.0.1:15850/v1/invoices/hybrid/compare?culture=de-DE&level=3b&jurisdiction=germany')
[ "$status" = 200 ]
python3 - "$scratch/cli-comparison.json" "$scratch/api-comparison.json" "$scratch/cli.pdf" "$scratch/cli.xml" <<'PY'
import hashlib, json, sys
from pathlib import Path
def camel(value):
    if isinstance(value, list): return [camel(item) for item in value]
    if isinstance(value, dict): return {key[0].lower() + key[1:]: camel(item) for key, item in value.items()}
    return value
with open(sys.argv[1], encoding='utf-8') as f: cli = camel(json.load(f))
with open(sys.argv[2], encoding='utf-8') as f: api = json.load(f)
if cli != api or api['error'] is not None or not api['fields']:
    raise SystemExit('CLI and API PDF comparison differ or lack evidence')
if api['pdfSha256'] != hashlib.sha256(Path(sys.argv[3]).read_bytes()).hexdigest() or api['xmlSha256'] != hashlib.sha256(Path(sys.argv[4]).read_bytes()).hexdigest():
    raise SystemExit('Comparison digests do not identify the exact PDF and extracted XML')
PY
status=$(curl -sS -o /dev/null -w '%{http_code}' -H 'Authorization: Bearer synthetic-test' -H 'Content-Type: application/pdf' --data-binary "@$scratch/cli.pdf" 'http://127.0.0.1:15850/v1/invoices/hybrid/compare?jurisdiction=unknown')
[ "$status" = 400 ]
status=$(curl -sS -o /dev/null -w '%{http_code}' -H 'Authorization: Bearer synthetic-test' -H 'Content-Type: application/json' --data-binary "@$invoice" 'http://127.0.0.1:15850/v1/invoices/issue-pdf?profile=XRECHNUNG&design=1')
[ "$status" = 400 ]
kill "$api_pid"
wait "$api_pid" || true
api_pid=
env -u EINVOICE_GHOSTSCRIPT_PATH -u EINVOICE_HYBRID_ICC_PATH -u EINVOICE_HYBRID_FONT_PATH \
  EINVOICE_API_KEY=synthetic-test EINVOICE_RULE_PACKAGE_PATH="$rules" EINVOICE_RULE_VERSION="$version" EINVOICE_VALIDATION_WORKER="$worker" EINVOICE_TRUST_MODE=development EINVOICE_QPDF_PATH="$qpdf" EINVOICE_VERAPDF_PATH="$vera" EINVOICE_PDFTOTEXT_PATH="$pdftext" EINVOICE_HYBRID_WORK_PATH="$scratch/compare-only-work" ASPNETCORE_URLS='http://127.0.0.1:15850' dotnet "$api" > "$scratch/compare-only-api.log" 2>&1 &
api_pid=$!
ready=false
for _ in {1..60}; do
  if curl -fsS 'http://127.0.0.1:15850/healthz' > /dev/null; then ready=true; break; fi
  if ! kill -0 "$api_pid" 2>/dev/null; then exit 1; fi
  sleep 1
done
[ "$ready" = true ]
curl -fsS -o "$scratch/compare-only-capabilities.json" -H 'Authorization: Bearer synthetic-test' 'http://127.0.0.1:15850/v1/invoices/capabilities'
python3 - "$scratch/compare-only-capabilities.json" <<'PY'
import json, sys
with open(sys.argv[1], encoding='utf-8') as f: caps = json.load(f)
if not all(caps[k] for k in ('hybridExtractionConfigured', 'existingPdfEmbeddingConfigured', 'hybridComparisonConfigured', 'hybridHtmlRenderingConfigured')) or caps['existingPdfConversionConfigured'] or caps['hybridIssuanceConfigured']:
    raise SystemExit('Comparison-only capabilities are incorrect')
PY
status=$(curl -sS -o "$scratch/compare-only.json" -w '%{http_code}' -H 'Authorization: Bearer synthetic-test' -H 'Content-Type: application/pdf' --data-binary "@$scratch/cli.pdf" 'http://127.0.0.1:15850/v1/invoices/hybrid/compare?culture=de-DE&level=3b&jurisdiction=germany')
[ "$status" = 200 ]
cmp "$scratch/api-comparison.json" "$scratch/compare-only.json"
kill "$api_pid"
wait "$api_pid" || true
api_pid=
# A configured path is not a health probe: this intentionally nonexistent tool is never executed.
env EINVOICE_API_KEY=synthetic-test EINVOICE_RULE_PACKAGE_PATH="$rules" EINVOICE_RULE_VERSION="$version" EINVOICE_VALIDATION_WORKER="$worker" EINVOICE_TRUST_MODE=development EINVOICE_QPDF_PATH="$qpdf" EINVOICE_VERAPDF_PATH="$vera" EINVOICE_PDFTOTEXT_PATH="$pdftext" EINVOICE_HYBRID_ICC_PATH="$icc" EINVOICE_HYBRID_FONT_PATH="$font" EINVOICE_GHOSTSCRIPT_PATH="$scratch/private-nonexistent-ghostscript" EINVOICE_HYBRID_WORK_PATH="$scratch/convert-work" ASPNETCORE_URLS='http://127.0.0.1:15850' dotnet "$api" > "$scratch/convert-api.log" 2>&1 &
api_pid=$!
ready=false
for _ in {1..60}; do
  if curl -fsS 'http://127.0.0.1:15850/healthz' > /dev/null; then ready=true; break; fi
  if ! kill -0 "$api_pid" 2>/dev/null; then exit 1; fi
  sleep 1
done
[ "$ready" = true ]
curl -fsS -o "$scratch/convert-capabilities.json" -H 'Authorization: Bearer synthetic-test' 'http://127.0.0.1:15850/v1/invoices/capabilities'
python3 - "$scratch/convert-capabilities.json" <<'PY'
import json, sys
with open(sys.argv[1], encoding='utf-8') as f: caps = json.load(f)
assert caps['existingPdfConversionConfigured'] and caps['hybridIssuanceConfigured']
assert 'private-nonexistent-ghostscript' not in json.dumps(caps) and 'synthetic-test' not in json.dumps(caps)
PY
echo 'ERP PDF presentation and XML parity passed.'

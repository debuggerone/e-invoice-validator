#!/usr/bin/env bash
# Run after integration with a valid version-1 JSON invoice and matching trusted rules.
set -euo pipefail
if [ "$#" -ne 7 ]; then
  echo "Usage: $0 <cli.dll> <api.dll> <worker> <package> <rule-version> <invoice.json> <port>" >&2
  exit 64
fi
cli=$1
api=$2
worker=$3
package=$4
version=$5
invoice=$6
port=$7
python3 - "$cli" "$worker" <<'PY'
import json, os, subprocess, sys
environment = dict(os.environ, EINVOICE_VALIDATION_WORKER=sys.argv[2], EINVOICE_STDIN_TIMEOUT_SECONDS='1')
process = subprocess.Popen(['dotnet', sys.argv[1], 'issue-xml', 'unused', 'v1', '-', '-'], stdin=subprocess.PIPE,
                           stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=environment)
try:
    process.wait(timeout=10)
    if process.returncode != 3 or json.loads(process.stderr.read())['outcome'] != 'incomplete':
        raise SystemExit('Open stdin did not produce an incomplete timeout result')
finally:
    if process.poll() is None:
        process.kill()
        process.wait()
    process.stdin.close()
environment['EINVOICE_STDIN_TIMEOUT_SECONDS'] = '30'
environment['EINVOICE_CLI_TIMEOUT_SECONDS'] = '1'
process = subprocess.Popen(['dotnet', sys.argv[1], 'issue-xml', 'unused', 'v1', '-', '-'], stdin=subprocess.PIPE,
                           stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=environment)
try:
    process.wait(timeout=10)
    report = json.loads(process.stderr.read())
    if process.returncode != 3 or report.get('error') != 'cli-isolation' or process.stdout.read():
        raise SystemExit('The whole-command deadline did not stop a blocked CLI worker')
finally:
    if process.poll() is None:
        process.kill()
        process.wait()
    process.stdin.close()
PY
mkdir -p "$(pwd)/var/ci/tmp"
scratch=$(mktemp -d "$(pwd)/var/ci/tmp/erp-issuance.XXXXXXXX")
mkdir -m 700 "$scratch/idempotency"
api_pid=
cleanup() {
  if [ -n "$api_pid" ]; then kill "$api_pid" 2>/dev/null || true; wait "$api_pid" 2>/dev/null || true; fi
  rm -rf "$scratch"
}
trap cleanup EXIT
EINVOICE_VALIDATION_WORKER="$worker" dotnet "$cli" issue-xml "$package" "$version" "$invoice" - > "$scratch/cli.xml" 2> "$scratch/diagnostic.json"
python3 -c 'import json,sys; assert json.load(open(sys.argv[1]))["outcome"] == "valid"' "$scratch/diagnostic.json"
syntax=$(python3 -c 'import json,sys; print(json.load(open(sys.argv[1]))["document"]["syntax"])' "$invoice")
dotnet "$cli" inspect "$scratch/cli.xml" --large-input > "$scratch/large-inspect.json"
dotnet "$cli" convert "$syntax" "$scratch/cli.xml" "$scratch/large-converted.xml" --large-input > "$scratch/large-convert.json"
cmp "$scratch/cli.xml" "$scratch/large-converted.xml"
python3 - "$cli" "$worker" "$package" "$version" "$invoice" "$scratch/cli.xml" "$scratch" <<'PY'
import json, os, subprocess, sys
from pathlib import Path
cli, worker, package, version, invoice, expected, scratch = sys.argv[1:]
env = dict(os.environ, EINVOICE_VALIDATION_WORKER=worker)
args = ['dotnet', cli, 'issue-xml', package, version]
read_fd, write_fd = os.pipe()
try:
    os.write(write_fd, b'unused-input')
    os.close(write_fd)
    write_fd = -1
    file_input = subprocess.run(args + [invoice, '-'], stdin=read_fd, stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=env, timeout=90)
    if file_input.returncode != 0 or file_input.stdout != Path(expected).read_bytes() or os.read(read_fd, 128) != b'unused-input':
        raise SystemExit('File input consumed unrelated stdin or changed the issued XML')
finally:
    os.close(read_fd)
    if write_fd >= 0: os.close(write_fd)
stream_input = subprocess.run(args + ['-', '-'], input=Path(invoice).read_bytes(), stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=env, timeout=90)
if stream_input.returncode != 0 or stream_input.stdout != file_input.stdout or json.loads(stream_input.stderr)['outcome'] != 'valid':
    raise SystemExit('stdin and file issuance differ or lack JSON diagnostics')
v2_bad_format = subprocess.run(['dotnet', cli, 'issue-xml-v2', package, version, '-', '-', 'unsupported'],
                               input=b'{"version":"2","invoice":{}}', stdout=subprocess.PIPE,
                               stderr=subprocess.PIPE, env=env, timeout=90)
if v2_bad_format.returncode == 0 or v2_bad_format.stdout or json.loads(v2_bad_format.stderr).get('outcome') != 'incomplete':
    raise SystemExit('Version 2 issuance accepted an unknown format or produced output')
bad_usage = subprocess.run(['dotnet', cli, 'issue-xml'], stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=env, timeout=30)
if bad_usage.returncode != 64 or bad_usage.stdout or json.loads(bad_usage.stderr).get('error') != 'usage':
    raise SystemExit('Invalid issuance arguments did not produce JSON usage diagnostics')
oversized = Path(scratch) / 'oversized.json'
oversized.write_bytes(b' ' * 10_000_001)
destination = Path(scratch) / 'existing-output.xml'
destination.write_bytes(b'unchanged')
file_output = subprocess.run(args + [invoice, str(destination)], stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=env, timeout=90)
if file_output.returncode != 0 or file_output.stdout or destination.read_bytes() != file_input.stdout or json.loads(file_output.stderr).get('outcome') != 'valid':
    raise SystemExit('Supervised file issuance did not atomically publish the issued XML')
destination.write_bytes(b'unchanged')
too_large = subprocess.run(args + [str(oversized), str(destination)], stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=env, timeout=90)
if too_large.returncode != 3 or too_large.stdout or json.loads(too_large.stderr).get('outcome') != 'incomplete' or destination.read_bytes() != b'unchanged':
    raise SystemExit('Oversized JSON was accepted or damaged the destination')
deadline_env = dict(env, EINVOICE_CLI_TIMEOUT_SECONDS='1', EINVOICE_STDIN_TIMEOUT_SECONDS='30')
blocked = subprocess.Popen(args + ['-', str(destination)], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=deadline_env)
try:
    blocked.wait(timeout=10)
    if blocked.returncode != 3 or blocked.stdout.read() or json.loads(blocked.stderr.read()).get('error') != 'cli-isolation' or destination.read_bytes() != b'unchanged':
        raise SystemExit('A timed-out issuance replaced its destination')
finally:
    if blocked.poll() is None:
        blocked.kill()
        blocked.wait()
    blocked.stdin.close()
if list(Path(scratch).glob('.einvoice-supervised-*.tmp')):
    raise SystemExit('A supervised staging file was left after a handled failure')
PY
python3 - "$invoice" "$scratch/invalid-type.json" <<'PY'
from pathlib import Path
import re, sys
text = Path(sys.argv[1]).read_text(encoding='utf-8')
text, count = re.subn(r'("typeCode"\s*:\s*")380("\s*[,}])', r'\g<1>999\2', text, count=1)
if count != 1: raise SystemExit('Expected an invoice type 380 in the test fixture')
Path(sys.argv[2]).write_text(text, encoding='utf-8')
PY
status=0
EINVOICE_VALIDATION_WORKER="$worker" dotnet "$cli" issue-xml "$package" "$version" "$scratch/invalid-type.json" "$scratch/invalid-type.xml" 2> "$scratch/invalid-type-diagnostic.json" || status=$?
[ "$status" = 2 ]
[ ! -e "$scratch/invalid-type.xml" ]
printf 'unchanged' > "$scratch/rejected-existing.xml"
status=0
EINVOICE_VALIDATION_WORKER="$worker" dotnet "$cli" issue-xml "$package" "$version" "$scratch/invalid-type.json" "$scratch/rejected-existing.xml" 2> "$scratch/rejected-existing.json" || status=$?
[ "$status" = 2 ]
[ "$(cat "$scratch/rejected-existing.xml")" = unchanged ]
python3 -c 'import json,sys; assert json.load(open(sys.argv[1]))["outcome"] == "rejected"' "$scratch/rejected-existing.json"
mkdir -m 700 "$scratch/cli-idempotency"
EINVOICE_IDEMPOTENCY_PATH="$scratch/cli-idempotency" EINVOICE_IDEMPOTENCY_KEY=cli-1 EINVOICE_VALIDATION_WORKER="$worker" dotnet "$cli" issue-xml "$package" "$version" "$invoice" "$scratch/cli-first.xml" 2> "$scratch/cli-first.json"
EINVOICE_IDEMPOTENCY_PATH="$scratch/cli-idempotency" EINVOICE_IDEMPOTENCY_KEY=cli-1 EINVOICE_VALIDATION_WORKER="$scratch/missing-worker" dotnet "$cli" issue-xml "$package" "$version" "$invoice" "$scratch/cli-replay.xml" 2> "$scratch/cli-replay.json"
cmp "$scratch/cli-first.xml" "$scratch/cli-replay.xml"
cmp "$scratch/cli-first.json" "$scratch/cli-replay.json"
cp "$invoice" "$scratch/changed.json"
printf ' ' >> "$scratch/changed.json"
status=0
EINVOICE_IDEMPOTENCY_PATH="$scratch/cli-idempotency" EINVOICE_IDEMPOTENCY_KEY=cli-1 EINVOICE_VALIDATION_WORKER="$worker" dotnet "$cli" issue-xml "$package" "$version" "$scratch/changed.json" "$scratch/conflict.xml" 2> "$scratch/conflict.json" || status=$?
[ "$status" = 2 ]
[ ! -e "$scratch/conflict.xml" ]
python3 -c 'import json,sys; assert json.load(open(sys.argv[1]))["error"] == "idempotency-conflict"' "$scratch/conflict.json"
python3 - "$invoice" "$scratch/batch.json" <<'PY'
from pathlib import Path
import sys
invoice = Path(sys.argv[1]).read_text(encoding='utf-8')
Path(sys.argv[2]).write_text('{"documents":[{"correlationId":"valid","invoice":' + invoice + '},{"correlationId":"invalid","invoice":{}}]}', encoding='utf-8')
PY
status=0
EINVOICE_IDEMPOTENCY_PATH="$scratch/cli-idempotency" EINVOICE_IDEMPOTENCY_KEY=batch-1 EINVOICE_VALIDATION_WORKER="$worker" dotnet "$cli" issue-xml-batch "$package" "$version" "$scratch/batch.json" "$scratch/batch-first.json" 2> "$scratch/batch-first-diagnostic.json" || status=$?
[ "$status" = 2 ]
status=0
EINVOICE_IDEMPOTENCY_PATH="$scratch/cli-idempotency" EINVOICE_IDEMPOTENCY_KEY=batch-1 EINVOICE_VALIDATION_WORKER="$scratch/missing-worker" dotnet "$cli" issue-xml-batch "$package" "$version" "$scratch/batch.json" "$scratch/batch-replay.json" 2> "$scratch/batch-replay-diagnostic.json" || status=$?
[ "$status" = 2 ]
cmp "$scratch/batch-first.json" "$scratch/batch-replay.json"
cmp "$scratch/batch-first-diagnostic.json" "$scratch/batch-replay-diagnostic.json"
status=0
EINVOICE_MAX_IDEMPOTENCY_CONTENT_BYTES=60000000 EINVOICE_IDEMPOTENCY_PATH="$scratch/cli-idempotency" EINVOICE_IDEMPOTENCY_KEY=batch-large EINVOICE_VALIDATION_WORKER="$worker" dotnet "$cli" issue-xml-batch "$package" "$version" "$scratch/batch.json" "$scratch/batch-large.json" --large-input 2> "$scratch/batch-large-diagnostic.json" || status=$?
[ "$status" = 2 ]
python3 -c 'import json,sys; d=json.load(open(sys.argv[1]))["documents"]; assert d[0]["xml"] and d[1]["outcome"] == "rejected"' "$scratch/batch-large.json"
status=0
EINVOICE_MAX_IDEMPOTENCY_CONTENT_BYTES=60000000 EINVOICE_IDEMPOTENCY_PATH="$scratch/cli-idempotency" EINVOICE_IDEMPOTENCY_KEY=batch-large EINVOICE_VALIDATION_WORKER="$scratch/missing-worker" dotnet "$cli" issue-xml-batch "$package" "$version" "$scratch/batch.json" "$scratch/batch-large-replay.json" --large-input 2> "$scratch/batch-large-replay-diagnostic.json" || status=$?
[ "$status" = 2 ]
cmp "$scratch/batch-large.json" "$scratch/batch-large-replay.json"
# The key is a synthetic test value, never an operator credential.
env -u EINVOICE_QPDF_PATH -u EINVOICE_VERAPDF_PATH -u EINVOICE_HYBRID_WORK_PATH -u EINVOICE_HYBRID_ICC_PATH -u EINVOICE_HYBRID_FONT_PATH -u EINVOICE_GHOSTSCRIPT_PATH -u EINVOICE_PDFTOTEXT_PATH -u EINVOICE_EDIFACT_D96A_ARCHIVE -u EINVOICE_EDIFACT_D22A_ARCHIVE EINVOICE_API_KEY=synthetic-integration-test EINVOICE_RULE_PACKAGE_PATH="$package" EINVOICE_RULE_VERSION="$version" EINVOICE_VALIDATION_WORKER="$worker" EINVOICE_TRUST_MODE=development EINVOICE_IDEMPOTENCY_PATH="$scratch/idempotency" ASPNETCORE_URLS="http://127.0.0.1:$port" dotnet "$api" > "$scratch/api.log" 2>&1 &
api_pid=$!
ready=false
for _ in {1..60}; do
  if curl -fsS "http://127.0.0.1:$port/healthz" > /dev/null; then ready=true; break; fi
  if ! kill -0 "$api_pid" 2>/dev/null; then cat "$scratch/api.log" >&2; exit 1; fi
  sleep 1
done
if [ "$ready" != true ]; then echo 'API did not start' >&2; exit 1; fi
EINVOICE_VALIDATION_WORKER="$worker" dotnet "$cli" doctor "$package" > "$scratch/doctor.json"
status=$(curl -sS -o "$scratch/capabilities.json" -w '%{http_code}' -H 'Authorization: Bearer synthetic-integration-test' "http://127.0.0.1:$port/v1/invoices/capabilities")
[ "$status" = 200 ]
python3 - "$scratch/doctor.json" "$scratch/capabilities.json" <<'PY'
import json, sys
with open(sys.argv[1], encoding='utf-8') as f: cli = json.load(f)
with open(sys.argv[2], encoding='utf-8') as f: api = json.load(f)
for key in ('jsonContractVersions', 'xmlSyntaxes', 'profiles', 'inputFormats', 'outputFormats', 'pdfA3Levels', 'hybridJurisdictions', 'batchXmlIssuance', 'htmlRendering', 'transport'):
    if cli[key] != api[key]: raise SystemExit('Capability mismatch: ' + key)
if not cli['validationWorkerConfigured'] or not cli['supervisedErpCommands']:
    raise SystemExit('CLI doctor did not report the configured supervised worker')
if api['edifactDirectoriesConfigured'] or api['transport'] or any(api[k] for k in (
    'hybridExtractionConfigured', 'existingPdfEmbeddingConfigured', 'hybridIssuanceConfigured',
    'existingPdfConversionConfigured', 'hybridComparisonConfigured', 'hybridHtmlRenderingConfigured')):
    raise SystemExit('Unconfigured API features were reported as configured')
if 'synthetic-integration-test' in json.dumps(api) or sys.argv[1] in json.dumps(cli):
    raise SystemExit('Capability output disclosed a secret or path')
PY
status=$(curl -sS -o "$scratch/api-batch.json" -w '%{http_code}' -H 'Authorization: Bearer synthetic-integration-test' -H 'Content-Type: application/json' --data-binary "@$scratch/batch.json" "http://127.0.0.1:$port/v1/invoices/issue-xml-batch")
[ "$status" = 200 ]
python3 - "$scratch/batch-first.json" "$scratch/api-batch.json" <<'PY'
import json, sys
with open(sys.argv[1], encoding='utf-8') as f: cli = json.load(f)
with open(sys.argv[2], encoding='utf-8') as f: api = json.load(f)
if cli != api or [item['outcome'] for item in api['documents']] != ['valid', 'rejected']:
    raise SystemExit('CLI and API batch outcomes or document bytes differ')
PY
# The local interface is served with same-origin resource restrictions.
status=$(curl -sS -D "$scratch/ui-headers" -o "$scratch/ui.html" -w '%{http_code}' "http://127.0.0.1:$port/")
[ "$status" = 200 ]
grep -qi '^Content-Security-Policy:.*default-src' "$scratch/ui-headers"
grep -qi '^X-Content-Type-Options: nosniff' "$scratch/ui-headers"
grep -q 'id="invoice-form"' "$scratch/ui.html"
status=$(curl -sS -o "$scratch/ui-en.json" -w '%{http_code}' "http://127.0.0.1:$port/locales/en.json")
[ "$status" = 200 ]
python3 -c 'import json,sys; assert json.load(open(sys.argv[1]))["generate"]' "$scratch/ui-en.json"
status=$(curl -sS -o /dev/null -w '%{http_code}' "http://127.0.0.1:$port/v2/formats")
[ "$status" = 401 ]
status=$(curl -sS -o "$scratch/v2-formats.json" -w '%{http_code}' -H 'Authorization: Bearer synthetic-integration-test' "http://127.0.0.1:$port/v2/formats")
[ "$status" = 200 ]
python3 -c 'import json,sys; assert {x["id"] for x in json.load(open(sys.argv[1]))} >= {"xrechnung-ubl", "xrechnung-ubl-creditnote", "xrechnung-cii", "zugferd-en16931"}' "$scratch/v2-formats.json"
status=$(curl -sS -o "$scratch/v2-schema.json" -w '%{http_code}' -H 'Authorization: Bearer synthetic-integration-test' "http://127.0.0.1:$port/v2/schemas/invoice")
[ "$status" = 200 ]
python3 -c 'import json,sys; assert json.load(open(sys.argv[1]))["properties"]["version"]["const"] == "2"' "$scratch/v2-schema.json"
status=$(curl -sS -o "$scratch/v2-validation.json" -w '%{http_code}' -H 'Authorization: Bearer synthetic-integration-test' -H 'Content-Type: application/json' --data-binary @examples/erp/invoice-v2.json "http://127.0.0.1:$port/v2/invoices/validate?format=xrechnung-ubl&calculate=true")
if [ "$status" != 200 ]; then cat "$scratch/v2-validation.json" >&2; exit 1; fi
python3 -c 'import json,sys; r=json.load(open(sys.argv[1])); assert r["valid"] and r["complete"] and r["outcome"] == "valid"' "$scratch/v2-validation.json"
# Exercise the documented ERP request against the configured validation package.
status=$(curl -sS -o "$scratch/v2-issued.xml" -w '%{http_code}' -H 'Authorization: Bearer synthetic-integration-test' -H 'Content-Type: application/json' --data-binary @examples/erp/invoice-v2.json "http://127.0.0.1:$port/v2/invoices?format=xrechnung-ubl&calculate=true")
if [ "$status" != 200 ]; then cat "$scratch/v2-issued.xml" >&2; exit 1; fi
python3 - "$scratch/v2-issued.xml" <<'PYXML'
import sys, xml.etree.ElementTree as ET
root = ET.parse(sys.argv[1]).getroot()
cbc = '{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}'
assert root.findtext(cbc + 'ID') == 'INV-2026-001'
assert root.findtext(cbc + 'InvoiceTypeCode') == '380'
PYXML
# Version 2 uses the same authentication and rejects unsupported output formats.
status=$(curl -sS -o /dev/null -w '%{http_code}' -H 'Content-Type: application/json' --data-binary '{"version":"2","invoice":{}}' "http://127.0.0.1:$port/v2/invoices?format=xrechnung-ubl")
[ "$status" = 401 ]
status=$(curl -sS -o /dev/null -w '%{http_code}' -H 'Authorization: Bearer synthetic-integration-test' -H 'Content-Type: application/json' --data-binary '{"version":"2","invoice":{}}' "http://127.0.0.1:$port/v2/invoices?format=unknown")
[ "$status" = 400 ]
status=$(curl -sS -D "$scratch/issuance-headers" -o "$scratch/api.xml" -w '%{http_code}' -H 'Authorization: Bearer synthetic-integration-test' -H 'Content-Type: application/json' --data-binary "@$invoice" "http://127.0.0.1:$port/v1/invoices/issue-xml")
[ "$status" = 200 ]
cmp "$scratch/cli.xml" "$scratch/api.xml"
grep -qi '^Cache-Control: no-store' "$scratch/issuance-headers"
grep -qi '^X-Content-Type-Options: nosniff' "$scratch/issuance-headers"
dotnet "$cli" render-html xml - "$scratch/cli.html" de-DE < "$scratch/cli.xml" 2> "$scratch/render.json"
dotnet "$cli" render-html xml "$scratch/cli.xml" - de-DE > "$scratch/stdout.html" 2> /dev/null
cmp "$scratch/cli.html" "$scratch/stdout.html"
status=$(curl -sS -D "$scratch/render-headers" -o "$scratch/api.html" -w '%{http_code}' -H 'Authorization: Bearer synthetic-integration-test' -H 'Content-Type: application/vnd.invoice+xml' --data-binary "@$scratch/cli.xml" "http://127.0.0.1:$port/v1/invoices/render-html?culture=de-DE")
[ "$status" = 200 ]
cmp "$scratch/cli.html" "$scratch/api.html"
grep -qi '^Content-Security-Policy:.*default-src' "$scratch/render-headers"
grep -qi '^X-Content-Type-Options: nosniff' "$scratch/render-headers"
grep -qi '^Cache-Control: no-store' "$scratch/render-headers"
python3 -c 'import json,sys; assert json.load(open(sys.argv[1]))["outcome"] == "rendered"' "$scratch/render.json"
status=$(curl -sS -o /dev/null -w '%{http_code}' -H 'Content-Type: application/xml' --data-binary "@$scratch/cli.xml" "http://127.0.0.1:$port/v1/invoices/render-html")
[ "$status" = 401 ]
status=$(curl -sS -o /dev/null -w '%{http_code}' -H 'Authorization: Bearer synthetic-integration-test' -H 'Content-Type: application/xml' --data-binary "@$scratch/cli.xml" "http://127.0.0.1:$port/v1/invoices/render-html?level=3b")
[ "$status" = 400 ]
status=$(curl -sS -o "$scratch/render-error.json" -w '%{http_code}' -H 'Authorization: Bearer synthetic-integration-test' -H 'Content-Type: application/xml' --data-binary '<broken' "http://127.0.0.1:$port/v1/invoices/render-html")
[ "$status" = 422 ]
python3 -c 'import json,sys; result=json.load(open(sys.argv[1])); assert result["issues"] and isinstance(result["omissions"], list)' "$scratch/render-error.json"
status=$(curl -sS -o /dev/null -w '%{http_code}' -H 'Authorization: Bearer synthetic-integration-test' -H 'Content-Type: text/plain' --data-binary "@$scratch/cli.xml" "http://127.0.0.1:$port/v1/invoices/render-html")
[ "$status" = 415 ]
status=0
printf '<broken' | dotnet "$cli" render-html xml - "$scratch/cli.html" 2> "$scratch/render-failure.json" || status=$?
[ "$status" = 3 ]
cmp "$scratch/cli.html" "$scratch/api.html"
status=$(curl -sS -o "$scratch/inspect.json" -w '%{http_code}' -H 'Authorization: Bearer synthetic-integration-test' -H 'Content-Type: application/vnd.invoice+xml; charset=utf-8' --data-binary "@$scratch/cli.xml" "http://127.0.0.1:$port/v1/invoices/inspect")
[ "$status" = 200 ]
python3 -c 'import json,sys; result=json.load(open(sys.argv[1])); assert isinstance(result["document"], dict) and isinstance(result["issues"], list) and isinstance(result["unsupportedPaths"], list)' "$scratch/inspect.json"
status=$(curl -sS -o "$scratch/rejected.json" -w '%{http_code}' -H 'Authorization: Bearer synthetic-integration-test' -H 'Content-Type: application/json' --data-binary "@$scratch/invalid-type.json" "http://127.0.0.1:$port/v1/invoices/issue-xml")
[ "$status" = 422 ]
python3 -c 'import json,sys; result=json.load(open(sys.argv[1])); assert result["outcome"] == "rejected" and isinstance(result["complete"], bool) and result["issues"]' "$scratch/rejected.json"
status=$(curl -sS -o "$scratch/first.xml" -w '%{http_code}' -H 'Authorization: Bearer synthetic-integration-test' -H 'Content-Type: application/json' -H 'Idempotency-Key: integration-1' --data-binary "@$invoice" "http://127.0.0.1:$port/v1/invoices/issue-xml")
[ "$status" = 200 ]
status=$(curl -sS -D "$scratch/headers" -o "$scratch/replay.xml" -w '%{http_code}' -H 'Authorization: Bearer synthetic-integration-test' -H 'Content-Type: application/json' -H 'Idempotency-Key: integration-1' --data-binary "@$invoice" "http://127.0.0.1:$port/v1/invoices/issue-xml")
[ "$status" = 200 ]
cmp "$scratch/first.xml" "$scratch/replay.xml"
grep -qi '^Idempotency-Replayed: true' "$scratch/headers"
status=0
EINVOICE_IDEMPOTENCY_PATH="$scratch/idempotency" EINVOICE_IDEMPOTENCY_KEY=integration-1 EINVOICE_VALIDATION_WORKER="$worker" dotnet "$cli" issue-xml "$package" "$version" "$invoice" "$scratch/cross-interface.xml" 2> "$scratch/cross-interface.json" || status=$?
[ "$status" = 2 ]
[ ! -e "$scratch/cross-interface.xml" ]
python3 -c 'import json,sys; assert json.load(open(sys.argv[1]))["error"] == "idempotency-conflict"' "$scratch/cross-interface.json"
EINVOICE_IDEMPOTENCY_PATH="$scratch/idempotency" EINVOICE_IDEMPOTENCY_KEY=cli-shared EINVOICE_VALIDATION_WORKER="$worker" dotnet "$cli" issue-xml "$package" "$version" "$invoice" "$scratch/shared-cli.xml" 2> "$scratch/shared-cli.json"
status=$(curl -sS -o /dev/null -w '%{http_code}' -H 'Authorization: Bearer synthetic-integration-test' -H 'Content-Type: application/json' -H 'Idempotency-Key: cli-shared' --data-binary "@$invoice" "http://127.0.0.1:$port/v1/invoices/issue-xml")
[ "$status" = 409 ]
status=$(curl -sS -o /dev/null -w '%{http_code}' -H 'Authorization: Bearer synthetic-integration-test' -H 'Content-Type: application/json' -H 'Idempotency-Key: integration-1' --data-binary '{}' "http://127.0.0.1:$port/v1/invoices/issue-xml")
[ "$status" = 409 ]
EINVOICE_IDEMPOTENCY_PATH="$scratch/idempotency" EINVOICE_IDEMPOTENCY_KEY=shared-cli-first EINVOICE_IDEMPOTENCY_MODE=shared-v1 EINVOICE_VALIDATION_WORKER="$worker" dotnet "$cli" issue-xml "$package" "$version" "$invoice" "$scratch/shared-first.xml" 2> "$scratch/shared-first.json"
status=$(curl -sS -D "$scratch/shared-headers" -o "$scratch/shared-http.xml" -w '%{http_code}' -H 'Authorization: Bearer synthetic-integration-test' -H 'Content-Type: application/json' -H 'Idempotency-Key: shared-cli-first' -H 'Idempotency-Mode: shared-v1' --data-binary "@$invoice" "http://127.0.0.1:$port/v1/invoices/issue-xml")
[ "$status" = 200 ]
grep -qi '^Idempotency-Replayed: true' "$scratch/shared-headers"
cmp "$scratch/shared-first.xml" "$scratch/shared-http.xml"
status=$(curl -sS -o "$scratch/shared-http-first.xml" -w '%{http_code}' -H 'Authorization: Bearer synthetic-integration-test' -H 'Content-Type: application/json' -H 'Idempotency-Key: shared-http-first' -H 'Idempotency-Mode: shared-v1' --data-binary "@$invoice" "http://127.0.0.1:$port/v1/invoices/issue-xml")
[ "$status" = 200 ]
EINVOICE_IDEMPOTENCY_PATH="$scratch/idempotency" EINVOICE_IDEMPOTENCY_KEY=shared-http-first EINVOICE_IDEMPOTENCY_MODE=shared-v1 EINVOICE_VALIDATION_WORKER="$worker" dotnet "$cli" issue-xml "$package" "$version" "$invoice" "$scratch/shared-cli-replay.xml" 2> "$scratch/shared-cli-replay.json"
cmp "$scratch/shared-http-first.xml" "$scratch/shared-cli-replay.xml"
cmp "$scratch/shared-first.json" "$scratch/shared-cli-replay.json"
status=$(curl -sS -o /dev/null -w '%{http_code}' -H 'Authorization: Bearer synthetic-integration-test' -H 'Content-Type: application/json' -H 'Idempotency-Key: shared-cli-first' -H 'Idempotency-Mode: shared-v1' --data-binary "@$scratch/changed.json" "http://127.0.0.1:$port/v1/invoices/issue-xml")
[ "$status" = 409 ]
status=0
EINVOICE_IDEMPOTENCY_PATH="$scratch/idempotency" EINVOICE_IDEMPOTENCY_KEY=shared-batch EINVOICE_IDEMPOTENCY_MODE=shared-v1 EINVOICE_VALIDATION_WORKER="$worker" dotnet "$cli" issue-xml-batch "$package" "$version" "$scratch/batch.json" "$scratch/shared-batch.json" 2> "$scratch/shared-batch-diagnostic.json" || status=$?
[ "$status" = 2 ]
status=$(curl -sS -D "$scratch/shared-batch-headers" -o "$scratch/shared-batch-http.json" -w '%{http_code}' -H 'Authorization: Bearer synthetic-integration-test' -H 'Content-Type: application/json' -H 'Idempotency-Key: shared-batch' -H 'Idempotency-Mode: shared-v1' --data-binary "@$scratch/batch.json" "http://127.0.0.1:$port/v1/invoices/issue-xml-batch")
[ "$status" = 200 ]
grep -qi '^Idempotency-Replayed: true' "$scratch/shared-batch-headers"
cmp "$scratch/shared-batch.json" "$scratch/shared-batch-http.json"
status=$(curl -sS -o "$scratch/http-first-batch.json" -w '%{http_code}' -H 'Authorization: Bearer synthetic-integration-test' -H 'Content-Type: application/json' -H 'Idempotency-Key: shared-http-batch' -H 'Idempotency-Mode: shared-v1' --data-binary "@$scratch/batch.json" "http://127.0.0.1:$port/v1/invoices/issue-xml-batch")
[ "$status" = 200 ]
status=0
EINVOICE_IDEMPOTENCY_PATH="$scratch/idempotency" EINVOICE_IDEMPOTENCY_KEY=shared-http-batch EINVOICE_IDEMPOTENCY_MODE=shared-v1 EINVOICE_VALIDATION_WORKER="$worker" dotnet "$cli" issue-xml-batch "$package" "$version" "$scratch/batch.json" "$scratch/cli-replayed-batch.json" 2> "$scratch/cli-replayed-batch-diagnostic.json" || status=$?
[ "$status" = 2 ]
cmp "$scratch/http-first-batch.json" "$scratch/cli-replayed-batch.json"
cmp "$scratch/shared-batch-diagnostic.json" "$scratch/cli-replayed-batch-diagnostic.json"
status=$(curl -sS -o "$scratch/error.json" -w '%{http_code}' -H 'Authorization: Bearer synthetic-integration-test' -H 'Content-Type: application/json' --data-binary '{}' "http://127.0.0.1:$port/v1/invoices/issue-xml")
[ "$status" = 400 ]
status=$(curl -sS -o /dev/null -w '%{http_code}' -H 'Content-Type: application/json' --data-binary "@$invoice" "http://127.0.0.1:$port/v1/invoices/issue-xml")
[ "$status" = 401 ]
kill "$api_pid"
wait "$api_pid" || true
api_pid=
# A configured but unregistered version must not advertise the package's other profiles.
env -u EINVOICE_QPDF_PATH -u EINVOICE_VERAPDF_PATH -u EINVOICE_HYBRID_WORK_PATH -u EINVOICE_HYBRID_ICC_PATH -u EINVOICE_HYBRID_FONT_PATH -u EINVOICE_GHOSTSCRIPT_PATH -u EINVOICE_PDFTOTEXT_PATH -u EINVOICE_EDIFACT_D96A_ARCHIVE -u EINVOICE_EDIFACT_D22A_ARCHIVE EINVOICE_API_KEY=synthetic-integration-test EINVOICE_RULE_PACKAGE_PATH="$package" EINVOICE_RULE_VERSION=not-registered EINVOICE_TRUST_MODE=development ASPNETCORE_URLS="http://127.0.0.1:$port" dotnet "$api" > "$scratch/mismatch-api.log" 2>&1 &
api_pid=$!
ready=false
for _ in {1..60}; do
  if curl -fsS "http://127.0.0.1:$port/healthz" > /dev/null; then ready=true; break; fi
  if ! kill -0 "$api_pid" 2>/dev/null; then cat "$scratch/mismatch-api.log" >&2; exit 1; fi
  sleep 1
done
[ "$ready" = true ]
curl -fsS -H 'Authorization: Bearer synthetic-integration-test' "http://127.0.0.1:$port/v1/invoices/capabilities" > "$scratch/mismatch.json"
python3 - "$scratch/mismatch.json" <<'PY'
import json, sys
with open(sys.argv[1], encoding='utf-8') as f: caps = json.load(f)
assert caps['ruleVersion'] == 'not-registered' and caps['profiles'] == []
PY
if [ -n "${EINVOICE_TEST_EDIFACT_D96A_ARCHIVE:-}" ] || [ -n "${EINVOICE_TEST_EDIFACT_D22A_ARCHIVE:-}" ]; then
  kill "$api_pid"
  wait "$api_pid" || true
  api_pid=
  # Optional, separately provisioned pinned archives exercise positive directory discovery.
  env -u EINVOICE_QPDF_PATH -u EINVOICE_VERAPDF_PATH -u EINVOICE_HYBRID_WORK_PATH -u EINVOICE_HYBRID_ICC_PATH -u EINVOICE_HYBRID_FONT_PATH -u EINVOICE_GHOSTSCRIPT_PATH -u EINVOICE_PDFTOTEXT_PATH -u EINVOICE_EDIFACT_D96A_CODE_LISTS -u EINVOICE_EDIFACT_D22A_CODE_LISTS \
    EINVOICE_EDIFACT_D96A_ARCHIVE="${EINVOICE_TEST_EDIFACT_D96A_ARCHIVE:-}" \
    EINVOICE_EDIFACT_D22A_ARCHIVE="${EINVOICE_TEST_EDIFACT_D22A_ARCHIVE:-}" \
    EINVOICE_API_KEY=synthetic-integration-test EINVOICE_RULE_PACKAGE_PATH="$package" EINVOICE_RULE_VERSION="$version" EINVOICE_TRUST_MODE=development ASPNETCORE_URLS="http://127.0.0.1:$port" dotnet "$api" > "$scratch/edifact-api.log" 2>&1 &
  api_pid=$!
  ready=false
  for _ in {1..60}; do
    if curl -fsS "http://127.0.0.1:$port/healthz" > /dev/null; then ready=true; break; fi
    if ! kill -0 "$api_pid" 2>/dev/null; then cat "$scratch/edifact-api.log" >&2; exit 1; fi
    sleep 1
  done
  [ "$ready" = true ]
  curl -fsS -H 'Authorization: Bearer synthetic-integration-test' "http://127.0.0.1:$port/v1/invoices/capabilities" > "$scratch/edifact-capabilities.json"
  python3 - "$scratch/edifact-capabilities.json" "${EINVOICE_TEST_EDIFACT_D96A_ARCHIVE:-}" "${EINVOICE_TEST_EDIFACT_D22A_ARCHIVE:-}" <<'PY'
import json, sys
with open(sys.argv[1], encoding='utf-8') as f: caps = json.load(f)
assert caps['edifactDirectoriesConfigured'] == [name for name, path in zip(('D96A', 'D22A'), sys.argv[2:]) if path]
assert all(not path or path not in json.dumps(caps) for path in sys.argv[2:])
PY
fi
echo 'ERP XML issuance integration passed.'

#!/usr/bin/env bash
# Run only after integration with the built CLI, API and a trusted test rule package.
set -euo pipefail
if [ "$#" -ne 6 ]; then
  echo 'Usage: edifact-d01b-integration.sh <cli.dll> <api.dll> <worker> <rules> <version> <port>' >&2
  exit 64
fi
cli=$1 api=$2 worker=$3 rules=$4 version=$5 port=$6
mkdir -p "$(pwd)/var/ci/tmp"
scratch=$(mktemp -d "$(pwd)/var/ci/tmp/eancom-raw.XXXXXXXX")
api_pid=
cleanup() {
  if [ -n "$api_pid" ]; then kill "$api_pid" 2>/dev/null || true; wait "$api_pid" 2>/dev/null || true; fi
  rm -rf "$scratch"
}
trap cleanup EXIT
EINVOICE_API_KEY=synthetic-test EINVOICE_RULE_PACKAGE_PATH="$rules" EINVOICE_RULE_VERSION="$version" EINVOICE_VALIDATION_WORKER="$worker" EINVOICE_TRUST_MODE=development ASPNETCORE_URLS="http://127.0.0.1:$port" dotnet "$api" > "$scratch/api.log" 2>&1 &
api_pid=$!
ready=false
for _ in {1..60}; do
  if curl -fsS "http://127.0.0.1:$port/healthz" > /dev/null; then ready=true; break; fi
  if ! kill -0 "$api_pid" 2>/dev/null; then exit 1; fi
  sleep 1
done
[ "$ready" = true ]
# Synthetic typed subset fixture; it does not claim GS1 conformance.
printf "%s" "UNA:+.? 'UNB+UNOC:3+4006381333931:14+4006381333931:14+261211:1030+I1'UNH+M1+INVOIC:D:01B:UN:EAN010'BGM+380+INV1+9'DTM+137:20261211:102'NAD+BY+4006381333931::9'NAD+SU+4006381333931::9'CUX+2:EUR:4'LIN+1'PIA+1+4006381333931:SRV'IMD+F++:::Service'QTY+47:2:C62'MOA+203:20'PRI+AAA:10'UNS+S'MOA+9:20'UNT+15+M1'UNZ+1+I1'" > "$scratch/invoice.edi"
dotnet "$cli" edifact-read invoice "$scratch/invoice.edi" > "$scratch/invoice.json"
python3 - "$scratch/invoice.json" "$scratch/invoice-write.json" <<'PY'
import json, sys
from pathlib import Path
value = json.loads(Path(sys.argv[1]).read_text())
assert value['Succeeded'] and value['Envelope']['AssociationCode'] == 'EAN010'
Path(sys.argv[2]).write_text(json.dumps({'document': value['Document'], 'envelope': value['Envelope']}))
PY
dotnet "$cli" edifact-write invoice "$scratch/invoice-write.json" "$scratch/typed.edi" > /dev/null
status=0
dotnet "$cli" edifact-eancom-check "$scratch/typed.edi" > "$scratch/check.json" || status=$?
[ "$status" = 3 ]
python3 -c 'import json,sys; x=json.load(open(sys.argv[1])); assert x["SubsetMatches"] and not x["Complete"]' "$scratch/check.json"
status=$(curl -sS -o "$scratch/checked.json" -w '%{http_code}' -H 'Authorization: Bearer synthetic-test' -H 'Content-Type: application/edifact' --data-binary "@$scratch/typed.edi" "http://127.0.0.1:$port/v1/invoices/edifact/directory-check?directory=D01B")
[ "$status" = 200 ]
python3 -c 'import json,sys; x=json.load(open(sys.argv[1])); assert x["subsetMatches"] and not x["complete"]' "$scratch/checked.json"
python3 - "$scratch/invoice.edi" "$scratch/sparse.edi" <<'PY'
from pathlib import Path
import sys
text = Path(sys.argv[1]).read_text()
for segment in ("IMD+F++:::Service'", "MOA+203:20'", "PRI+AAA:10'"):
    assert segment in text
    text = text.replace(segment, '')
text = text.replace("QTY+47:2:C62'", "QTY+47:2'").replace("UNT+15+M1", "UNT+12+M1")
Path(sys.argv[2]).write_text(text)
PY
dotnet "$cli" edifact-read invoice "$scratch/sparse.edi" > "$scratch/sparse.json"
python3 - "$scratch/sparse.json" "$scratch/sparse-write.json" <<'PY'
import json, sys
from pathlib import Path
value = json.loads(Path(sys.argv[1]).read_text())
assert value['Succeeded'] and '/Lines/0/Description' in value['MissingFields'] and '/Seller/Name' in value['MissingFields']
Path(sys.argv[2]).write_text(json.dumps({'document': value['Document'], 'envelope': value['Envelope']}))
PY
dotnet "$cli" edifact-write invoice "$scratch/sparse-write.json" "$scratch/sparse-output.edi" > "$scratch/sparse-write-result.json"
python3 -c 'import json,sys; x=json.load(open(sys.argv[1])); assert "/Lines/0/UnitPrice" in x["MissingFields"]' "$scratch/sparse-write-result.json"
status=$(curl -sS -o "$scratch/sparse-api.json" -w '%{http_code}' -H 'Authorization: Bearer synthetic-test' -H 'Content-Type: application/edifact' --data-binary "@$scratch/sparse.edi" "http://127.0.0.1:$port/v1/invoices/edifact/invoice/read")
[ "$status" = 200 ]
python3 -c 'import json,sys; x=json.load(open(sys.argv[1])); assert x["succeeded"] and "/Lines/0/UnitPrice" in x["missingFields"]' "$scratch/sparse-api.json"
for pair in INVOIC:380 INVOIC:381 ORDERS:220; do
  type=${pair%:*} code=${pair#*:}
  printf "UNA:+.? 'UNB+UNOC:3+SENDER:14+RECEIVER:14+261211:1030+I1'UNH+M1+%s:D:01B:UN:EAN010'BGM+%s+DOC?+1+9'FTX+AAI+++extra'UNT+4+M1'UNZ+1+I1'" "$type" "$code" > "$scratch/input.edi"
  dotnet "$cli" edifact-read raw "$scratch/input.edi" > "$scratch/cli.json"
  python3 - "$scratch/cli.json" "$scratch/cli-message.json" <<'PY'
import json, sys
from pathlib import Path
value = json.loads(Path(sys.argv[1]).read_text())
assert value['Succeeded'] and value['Message']['Envelope']['AssociationCode'] == 'EAN010'
Path(sys.argv[2]).write_text(json.dumps(value['Message']))
PY
  dotnet "$cli" edifact-write raw "$scratch/cli-message.json" "$scratch/cli.edi" > /dev/null
  status=$(curl -sS -o "$scratch/api.json" -w '%{http_code}' -H 'Authorization: Bearer synthetic-test' -H 'Content-Type: application/edifact' --data-binary "@$scratch/input.edi" "http://127.0.0.1:$port/v1/invoices/edifact/raw/read")
  [ "$status" = 200 ]
  python3 - "$scratch/api.json" "$scratch/api-message.json" <<'PY'
import json, sys
from pathlib import Path
value = json.loads(Path(sys.argv[1]).read_text())
assert value['succeeded'] and value['message']['envelope']['associationCode'] == 'EAN010'
Path(sys.argv[2]).write_text(json.dumps(value['message']))
PY
  status=$(curl -sS -o "$scratch/write.json" -w '%{http_code}' -H 'Authorization: Bearer synthetic-test' -H 'Content-Type: application/json' --data-binary "@$scratch/api-message.json" "http://127.0.0.1:$port/v1/invoices/edifact/raw/write")
  [ "$status" = 200 ]
  python3 - "$scratch/write.json" "$scratch/api.edi" <<'PY'
import base64, json, sys
from pathlib import Path
value = json.loads(Path(sys.argv[1]).read_text())
assert value['succeeded'] and value['losses']
Path(sys.argv[2]).write_bytes(base64.b64decode(value['data'], validate=True))
PY
  dotnet "$cli" edifact-read raw "$scratch/cli.edi" > "$scratch/cli-roundtrip.json"
  dotnet "$cli" edifact-read raw "$scratch/api.edi" > "$scratch/api-roundtrip.json"
  python3 - "$scratch/cli-roundtrip.json" "$scratch/api-roundtrip.json" <<'PY'
import json, sys
from pathlib import Path
a, b = [json.loads(Path(p).read_text())['Message'] for p in sys.argv[1:]]
assert a == b and a['Segments'][3]['Elements'][3][0] == 'extra'
PY
done

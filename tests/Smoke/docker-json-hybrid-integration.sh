#!/usr/bin/env bash
# Exercise the packaged Docker API with an already provisioned CII invoice and tools.
set -euo pipefail
if [ "$#" -ne 5 ]; then echo 'Usage: docker-json-hybrid-integration.sh <rules> <version> <tools> <invoice.json> <profile>' >&2; exit 64; fi
rules=$1
version=$2
tools=$3
invoice=$4
profile_query=$(python3 -c 'import sys,urllib.parse; print(urllib.parse.quote(sys.argv[1], safe=""))' "$5")
name="einvoice-hybrid-test-${GITHUB_RUN_ID:-local}-${GITHUB_RUN_ATTEMPT:-1}"
work="${GITHUB_WORKSPACE:?}/var/runtime/docker-hybrid"
mkdir -p "$work"
printf "%s\n" synthetic-docker-test > "$work/api-key"
chmod 644 "$work/api-key"
cleanup() { status=$?; if [ "$status" -ne 0 ]; then docker logs "$name" 2>&1 || true; fi; docker rm -f "$name" > /dev/null 2>&1 || true; }
trap cleanup EXIT
cp /usr/share/fonts/truetype/dejavu/DejaVuSans.ttf "$tools/font.ttf"
# These are ephemeral CI fixtures. Permit the non-root container user to read
# the package and execute the provisioned tools; mounts remain read-only.
chmod -R a+rX "$rules" "$tools"
docker build -t einvoice-docker-hybrid-test .
docker run -d --name "$name" --read-only --tmpfs /tmp:rw,noexec,nosuid,size=512m --cap-drop ALL --security-opt no-new-privileges \
  -p 127.0.0.1:15879:8080 -v "$rules:/rules:ro" -v "$tools:/tools:ro" -v "$work/api-key:/run/secrets/einvoice_api_key:ro" \
  -e EINVOICE_HYBRID_DEBUG_DIAGNOSTICS=1 -e EINVOICE_API_KEY_FILE=/run/secrets/einvoice_api_key -e EINVOICE_RULE_PACKAGE_PATH=/rules -e EINVOICE_RULE_VERSION="$version" \
  -e EINVOICE_QPDF_PATH=/usr/local/bin/einvoice-qpdf -e EINVOICE_VERAPDF_PATH=/tools/verapdf/verapdf \
  -e EINVOICE_HYBRID_WORK_PATH=/tmp/einvoice-hybrid -e EINVOICE_HYBRID_ICC_PATH=/tools/downloads/srgb.icc \
  -e EINVOICE_HYBRID_FONT_PATH=/tools/font.ttf -e JAVA_HOME=/tools/jre \
  -e PATH=/tools/jre/bin:/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin \
  einvoice-docker-hybrid-test > /dev/null
ready=false
for _ in {1..60}; do
  if curl -fsS http://127.0.0.1:15879/healthz > /dev/null; then ready=true; break; fi
  sleep 1
done
[ "$ready" = true ]
for kind in xml pdf; do
  endpoint=issue-xml
  [ "$kind" != pdf ] || endpoint="issue-pdf?profile=$profile_query"
  status=$(curl -sS -o "$work/issued.$kind" -w '%{http_code}' -H 'Authorization: Bearer synthetic-docker-test' \
    -H 'Content-Type: application/json' --data-binary "@$invoice" "http://127.0.0.1:15879/v1/invoices/$endpoint")
  if [ "$status" != 200 ]; then cat "$work/issued.$kind" >&2; exit 1; fi
done
python3 - "$work/issued.xml" "$work/issued.pdf" <<'PY'
import sys
import xml.etree.ElementTree as ET
from pathlib import Path
ET.parse(sys.argv[1])
assert Path(sys.argv[2]).read_bytes().startswith(b'%PDF-')
PY

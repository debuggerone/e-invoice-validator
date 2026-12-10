#!/usr/bin/env bash
# Independent Oxalis local-mode AS4 receiver using only synthetic credentials.
set -euo pipefail
work="${1:?private work directory required}"
repo="${2:?repository root required}"
image='norstella/oxalis-as4@sha256:30597366cf0810eed9a3c84520b0a3ad150020234f478821a8d4c8d550f62fdf'
mkdir -p "$work/oxalis-conf" "$work/oxalis-inbound" "$work/oxalis-client" "$work/oxalis-trust/truststore"
keytool -importkeystore -noprompt -srckeystore "$work/two.p12" -srcstoretype PKCS12 \
  -srcstorepass interop-only -srcalias ap -destkeystore "$work/oxalis-conf/ap.jks" \
  -deststoretype JKS -deststorepass interop-only -destkeypass interop-only >/dev/null 2>&1
keytool -importcert -noprompt -alias sender -file "$work/one.cer" -keystore "$work/oxalis-trust/truststore/local-ap.jks" \
  -storetype JKS -storepass interop-only >/dev/null 2>&1
keytool -importcert -noprompt -alias receiver -file "$work/two.cer" -keystore "$work/oxalis-trust/truststore/local-smp.jks" \
  -storetype JKS -storepass interop-only >/dev/null 2>&1
jar -cf "$work/oxalis-conf/local-trust.jar" -C "$work/oxalis-trust" truststore
cat > "$work/oxalis-conf/oxalis.conf" <<'CONF'
oxalis.keystore {
  path = ap.jks
  password = interop-only
  key.alias = ap
  key.password = interop-only
}
oxalis.path.inbound = /oxalis/inbound
security.truststore.ap = "/truststore/local-ap.jks"
security.truststore.smp = "/truststore/local-smp.jks"
security.truststore.password = interop-only
lookup.locator.hostname = "local.invalid"
CONF
name="einvoice-oxalis-${GITHUB_RUN_ID:-local}-${GITHUB_RUN_ATTEMPT:-1}"
docker run -d --name "$name" -p 127.0.0.1:18764:8080 \
  -v "$work/oxalis-conf:/oxalis/conf" -v "$work/oxalis-inbound:/oxalis/inbound" "$image" >/dev/null
trap 'docker logs "$name" > "$work/oxalis-server.log" 2>&1 || true; docker rm -f "$name" >/dev/null 2>&1 || true' EXIT
for _ in $(seq 1 120); do
  if curl --silent --fail http://127.0.0.1:18764/as4 >/dev/null; then break; fi
  sleep 1
done
curl --silent --show-error --fail http://127.0.0.1:18764/as4 >/dev/null
dotnet run --project "$repo/tests/Smoke" --no-build -- --interop-send \
  "$work/one.p12" "$work/two.cer" http://127.0.0.1:18764/as4 \
  "$repo/resources/validation-rules/tests/conformance/peppol/3.0.22/invoice/invoice.xml" "$work/oxalis-client"
if ! find "$work/oxalis-inbound" -type f -print -quit | grep -q .; then
  echo 'Oxalis did not persist the synthetic inbound message.' >&2
  exit 1
fi

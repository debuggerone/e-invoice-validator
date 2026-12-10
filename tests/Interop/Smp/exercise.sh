#!/usr/bin/env bash
# Independent SMP exercise. All certificates and metadata are synthetic.
set -euo pipefail
work="${1:?private work directory required}"
repo="${2:?repository root required}"
image='phelger/phoss-smp-xml@sha256:a4a3d7c1a660dfb51f95e2c7bf7ea9d7fc88d511f2c4c20bdab3322e777b09f0'
mkdir -p "$work/smp-data"
cp "$work/two.p12" "$work/smp-key.p12"
chmod 644 "$work/smp-key.p12"
cat > "$work/application.properties" <<'PROPERTIES'
smp.backend=xml
smp.keystore.type=PKCS12
smp.keystore.path=/interop/smp-key.p12
smp.keystore.password=interop-only
smp.keystore.key.alias=ap
smp.keystore.key.password=interop-only
smp.identifiertype=peppol
smp.rest.type=peppol
smp.forceroot=true
smp.publicurl=http://localhost:18763
sml.enabled=false
sml.smpid=TEST-SMP
PROPERTIES
python3 - "$work" <<'PY'
import base64, pathlib, sys, urllib.parse, xml.etree.ElementTree as ET
p = pathlib.Path(sys.argv[1])
smp='http://busdox.org/serviceMetadata/publishing/1.0/'
id='http://busdox.org/transport/identifiers/1.0/'
wsa='http://www.w3.org/2005/08/addressing'
ET.register_namespace('smp',smp); ET.register_namespace('id',id); ET.register_namespace('wsa',wsa)
participant='9915:TESTRECEIVER'
document='urn:oasis:names:specification:ubl:schema:xsd:Invoice-2::Invoice##urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0::2.1'
process='urn:fdc:peppol.eu:2017:poacc:billing:01:1.0'
group=ET.Element(f'{{{smp}}}ServiceGroup')
ET.SubElement(group,f'{{{id}}}ParticipantIdentifier',scheme='iso6523-actorid-upis').text=participant
ET.SubElement(group,f'{{{smp}}}ServiceMetadataReferenceCollection')
ET.ElementTree(group).write(p/'smp-group.xml',encoding='utf-8',xml_declaration=True)
root=ET.Element(f'{{{smp}}}ServiceMetadata'); info=ET.SubElement(root,f'{{{smp}}}ServiceInformation')
ET.SubElement(info,f'{{{id}}}ParticipantIdentifier',scheme='iso6523-actorid-upis').text=participant
ET.SubElement(info,f'{{{id}}}DocumentIdentifier',scheme='busdox-docid-qns').text=document
processes=ET.SubElement(info,f'{{{smp}}}ProcessList'); proc=ET.SubElement(processes,f'{{{smp}}}Process')
ET.SubElement(proc,f'{{{id}}}ProcessIdentifier',scheme='cenbii-procid-ubl').text=process
endpoints=ET.SubElement(proc,f'{{{smp}}}ServiceEndpointList'); endpoint=ET.SubElement(endpoints,f'{{{smp}}}Endpoint',transportProfile='peppol-transport-as4-v2_0')
reference=ET.SubElement(endpoint,f'{{{wsa}}}EndpointReference'); ET.SubElement(reference,f'{{{wsa}}}Address').text='https://as4.interop.invalid/'
ET.SubElement(endpoint,f'{{{smp}}}RequireBusinessLevelSignature').text='false'
ET.SubElement(endpoint,f'{{{smp}}}Certificate').text=base64.b64encode((p/'one.cer').read_bytes()).decode('ascii')
ET.SubElement(endpoint,f'{{{smp}}}ServiceDescription').text='Synthetic independent interoperability test'
ET.SubElement(endpoint,f'{{{smp}}}TechnicalContactUrl').text='https://example.org/contact'
ET.ElementTree(root).write(p/'smp-info.xml',encoding='utf-8',xml_declaration=True)
(p/'smp-group-path').write_text(urllib.parse.quote('iso6523-actorid-upis::'+participant,safe=''))
(p/'smp-info-path').write_text(urllib.parse.quote('iso6523-actorid-upis::'+participant,safe='')+'/services/'+urllib.parse.quote('busdox-docid-qns::'+document,safe=''))
PY
name="einvoice-smp-${GITHUB_RUN_ID:-local}-${GITHUB_RUN_ATTEMPT:-1}"
docker run -d --name "$name" -p 127.0.0.1:18763:8080 -v "$work:/interop" \
  -e CONFIG_FILE=/interop/application.properties -e WEBAPP_DATAPATH=/interop/smp-data "$image" >/dev/null
trap 'docker logs "$name" > "$work/smp-server.log" 2>&1 || true; docker rm -f "$name" >/dev/null 2>&1 || true' EXIT
for _ in $(seq 1 120); do
  if curl --silent --fail http://127.0.0.1:18763/smp-status >/dev/null; then break; fi
  sleep 1
done
curl --silent --show-error --fail http://127.0.0.1:18763/smp-status >/dev/null
group="$(cat "$work/smp-group-path")"
info="$(cat "$work/smp-info-path")"
curl --silent --show-error --fail --user 'admin@helger.com:password' -X PUT -H 'Content-Type: application/xml' --data-binary "@$work/smp-group.xml" "http://127.0.0.1:18763/$group" >/dev/null
curl --silent --show-error --fail --user 'admin@helger.com:password' -X PUT -H 'Content-Type: application/xml' --data-binary "@$work/smp-info.xml" "http://127.0.0.1:18763/$info" >/dev/null
curl --silent --show-error --fail "http://127.0.0.1:18763/$info" > "$work/smp-signed.xml"
dotnet run --project "$repo/tests/Smoke" --no-build -- --interop-smp "$work/smp-signed.xml" "$work/two.cer" "$work/one.cer"

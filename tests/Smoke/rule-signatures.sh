#!/usr/bin/env bash
set -euo pipefail
work="$(mktemp -d "$(pwd)/var/rule-signatures.XXXXXXXX")"
trap 'rm -rf "$work"' EXIT
mkdir -p "$work/package"
openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:2048 -out "$work/private.pem" 2>/dev/null
openssl pkey -in "$work/private.pem" -pubout -out "$work/public.pem" 2>/dev/null
openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:2048 -out "$work/other.pem" 2>/dev/null
openssl pkey -in "$work/other.pem" -pubout -out "$work/other-public.pem" 2>/dev/null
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
cli=(dotnet run --project src/EInvoice.Cli --no-build --)
"${cli[@]}" rules-sign "$work/package" "$work/private.pem" "$work/signature"
"${cli[@]}" rules-verify "$work/package" "$work/public.pem" "$work/signature"
EINVOICE_RULE_PUBLIC_KEY_PATH="$work/public.pem" EINVOICE_RULE_SIGNATURE_PATH="$work/signature" "${cli[@]}" doctor "$work/package" > "$work/doctor.json"
python3 -c 'import json,sys; assert json.load(open(sys.argv[1]))["signedRuleTrustConfigured"]' "$work/doctor.json"
if EINVOICE_RULE_PUBLIC_KEY_PATH="$work/other-public.pem" EINVOICE_RULE_SIGNATURE_PATH="$work/signature" "${cli[@]}" doctor "$work/package"; then echo 'Doctor accepted the wrong trust key' >&2; exit 1; fi
if "${cli[@]}" rules-verify "$work/package" "$work/other-public.pem" "$work/signature"; then echo 'Wrong key accepted' >&2; exit 1; fi
cp "$work/signature" "$work/bad-signature"
truncate -s 1 "$work/bad-signature"
if "${cli[@]}" rules-verify "$work/package" "$work/public.pem" "$work/bad-signature"; then echo 'Bad signature accepted' >&2; exit 1; fi
cp "$work/package/manifest.json" "$work/original-manifest"
printf ' ' >> "$work/package/manifest.json"
if "${cli[@]}" rules-verify "$work/package" "$work/public.pem" "$work/signature"; then echo 'Changed manifest accepted' >&2; exit 1; fi
cp "$work/original-manifest" "$work/package/manifest.json"
printf ' ' >> "$work/package/schema.xsd"
if "${cli[@]}" rules-verify "$work/package" "$work/public.pem" "$work/signature"; then echo 'Changed asset accepted' >&2; exit 1; fi
cp "$work/original-manifest" "$work/package/manifest.json"
cat > "$work/package/schema.xsd" <<'XSD'
<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:element name="invoice" type="xs:string"/></xs:schema>
XSD
cp "$work/package/rules.xsl" "$work/package/france-rules.xsl"
python3 - "$work/package/manifest.json" <<'PY'
import json, sys
path = sys.argv[1]
with open(path, encoding='utf-8') as stream: manifest = json.load(stream)
manifest['standard'] = 'france-invoice'
manifest['version'] = '1.4.0.04'
manifest['artifacts']['france'] = dict(manifest['artifacts']['rules'], path='france-rules.xsl')
manifest['profiles']['test']['steps'].append({'id': 'france', 'type': 'xslt', 'artifact': 'france', 'resultFormat': 'svrl', 'onFailure': 'continue'})
with open(path, 'w', encoding='utf-8') as stream: json.dump(manifest, stream)
PY
"${cli[@]}" rules-sign "$work/package" "$work/private.pem" "$work/france-signature"
printf '<invoice/>' > "$work/invoice.xml"
"${cli[@]}" france-1.5-invoice "$work/package" "$work/invoice.xml" --other-processing "--public-key=$work/public.pem" "--signature=$work/france-signature" > "$work/france-good.json" || true
"${cli[@]}" france-1.5-invoice "$work/package" "$work/invoice.xml" --other-processing "--public-key=$work/other-public.pem" "--signature=$work/france-signature" > "$work/france-bad.json" || true
python3 - "$work/france-good.json" "$work/france-bad.json" <<'PY'
import json, sys
with open(sys.argv[1], encoding='utf-8') as stream: good = json.load(stream)
with open(sys.argv[2], encoding='utf-8') as stream: bad = json.load(stream)
assert good.get('BaselineManifestSha256'), 'Signed French package did not reach validation'
assert bad.get('outcome') == 'incomplete' and not bad.get('BaselineManifestSha256'), 'Wrong trust key accepted'
PY

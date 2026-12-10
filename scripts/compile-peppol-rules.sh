#!/usr/bin/env bash
# Offline compilation from already downloaded and pinned sources and compiler.
set -euo pipefail
if [ "$#" -ne 3 ]; then
  echo 'Usage: compile-peppol-rules.sh <verified-rules-dir> <pinned-schematron-checkout> <pinned-saxon-jar>' >&2
  exit 2
fi
rules="$1"
schematron="$2"
saxon="$3"
test "$(git -C "$schematron" rev-parse HEAD)" = 77dcd36c53d12ed786c144ece3b2af7694abdc56
test -z "$(git -C "$schematron" status --porcelain --untracked-files=all)"
test "$(wc -c < "$saxon")" -eq 5754909
printf '%s  %s\n' 491d8edf4ec811d15c2b2417b007218b9b938f15e4dfbad004025beb4e70e960 "$saxon" | sha256sum --check --status
python3 - "$rules" "${PEPPOL_RULE_VERSION:-3.0.22}" "$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)" <<'PYCODE'
import hashlib,json,pathlib,sys
root=pathlib.Path(sys.argv[3])
version=sys.argv[2]
if version not in ('3.0.22','3.1.0'): raise SystemExit('Unsupported Peppol version')
shared='resources/peppol-3.1.0' if version=='3.1.0' else 'resources/validation-rules/resources/validation-rules/peppol/3.0.22'
lock=json.loads((root/shared/'source-lock.json').read_text())
for item in lock['files']:
 data=(pathlib.Path(sys.argv[1])/pathlib.Path(item['path']).name).read_bytes()
 if len(data)!=item['size'] or hashlib.sha256(data).hexdigest()!=item['sha256']: raise SystemExit('Peppol source checksum mismatch')
PYCODE
compiler="$schematron/trunk/schematron/code"
for stage in iso_dsdl_include iso_abstract_expand iso_svrl_for_xslt2; do
  test -f "$compiler/$stage.xsl"
done
for rule in CEN-EN16931-UBL PEPPOL-EN16931-UBL; do
  java -cp "$saxon" net.sf.saxon.Transform -s:"$rules/$rule.sch" -xsl:"$compiler/iso_dsdl_include.xsl" -o:"$rules/$rule.included.xml"
  java -cp "$saxon" net.sf.saxon.Transform -s:"$rules/$rule.included.xml" -xsl:"$compiler/iso_abstract_expand.xsl" -o:"$rules/$rule.expanded.xml"
  java -cp "$saxon" net.sf.saxon.Transform -s:"$rules/$rule.expanded.xml" -xsl:"$compiler/iso_svrl_for_xslt2.xsl" -o:"$rules/$rule.xslt"
  test -s "$rules/$rule.xslt"
done

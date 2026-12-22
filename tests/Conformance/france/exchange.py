#!/usr/bin/env python3
"""Exercise public French exchange-schema bundles with synthetic negative documents."""
import hashlib
import json
from pathlib import Path
import subprocess
import sys
import xml.etree.ElementTree as ET

cli, work, archive = map(Path, sys.argv[1:4])
edition = sys.argv[4] if len(sys.argv) > 4 else "3.2"
work.mkdir(parents=True, exist_ok=True)
root = Path(__file__).resolve().parents[3]
variants = ('base-cii', 'full-cii', 'base-invoice', 'base-creditnote', 'full-invoice', 'full-creditnote', 'ereporting')
results = []
for variant in variants:
    package = work / ('schema-' + variant)
    try:
        prepared = subprocess.run([sys.executable, str(root / 'scripts/prepare-france-exchange-schema.py'), variant, str(archive), str(package), "--edition", edition],
                       capture_output=True, timeout=90)
        if edition == "3.3" and variant.endswith("-cii"):
            if prepared.returncode != 2 or b"omits the imported CII" not in prepared.stderr or package.exists():
                raise ValueError("Incomplete CII archive accepted")
            results.append({"variant": variant, "blockedMissingImport": True})
            continue
        prepared.check_returncode()
        descriptor = (package / 'schema-definition.json').read_bytes()
        meta = json.loads(descriptor)
        if meta["Manifest"]["Version"] != f"DGFiP-{edition}-{variant}":
            raise ValueError("Incorrect edition selected")
        if variant == "ereporting" and len(meta["Manifest"]["Assets"]) != 5:
            raise ValueError("Unexpected F10 asset set")
        document = work / ('empty-' + variant + '.xml')
        root_tag = ('{' + meta['RootNamespace'] + '}' if meta['RootNamespace'] else '') + meta['RootName']
        ET.ElementTree(ET.Element(root_tag)).write(document, encoding='utf-8', xml_declaration=True)
        process = subprocess.run(['dotnet', str(cli), 'france-schema-check', str(package), hashlib.sha256(descriptor).hexdigest(), str(document)],
                                 capture_output=True, timeout=90)
        payload = json.loads(process.stdout)
        item = {'variant': variant, 'exit': process.returncode, 'complete': payload.get('Complete'), 'schemaConformant': payload.get('SchemaConformant')}
        if process.returncode != 2 or not item['complete'] or item['schemaConformant']:
            item['error'] = 'Empty document was not conclusively rejected by the selected schema'
            item['errorType'] = payload.get('error')
            # These inputs and schemas are public and synthetic. Preserve the loader
            # diagnostic so a failed bundle can be corrected without another blind run.
            item['diagnostic'] = process.stderr.decode('utf-8', errors='replace')[:4000]
        if variant == 'ereporting':
            positive = work / 'minimal-ereporting.xml'
            positive.write_text('''<Report><ReportDocument><Id>sample</Id><IssueDateTime><DateTimeString>20261210120000</DateTimeString></IssueDateTime><TypeCode>IN</TypeCode><Sender><Id schemeId="0238">1234</Id><Name>Sender</Name><RoleCode>WK</RoleCode></Sender><Issuer><Id schemeId="0002">123456789</Id><Name>Issuer</Name><RoleCode>SE</RoleCode></Issuer></ReportDocument></Report>''', encoding='utf-8')
            accepted = subprocess.run(['dotnet', str(cli), 'france-schema-check', str(package), hashlib.sha256(descriptor).hexdigest(), str(positive)],
                                      capture_output=True, timeout=90)
            accepted_payload = json.loads(accepted.stdout)
            item['positiveExit'] = accepted.returncode
            if accepted.returncode != 0 or accepted_payload.get('Complete') is not True or accepted_payload.get('SchemaConformant') is not True:
                item['error'] = 'The minimal reporting document was not accepted by its selected schema'
                item['positiveErrorType'] = accepted_payload.get('error')
    except (OSError, ValueError, KeyError, subprocess.SubprocessError) as error:
        item = {'variant': variant, 'error': type(error).__name__}
    results.append(item)
(work / 'exchange-summary.json').write_text(json.dumps(results, indent=2) + '\n', encoding='utf-8')
print('French exchange-schema checks:', len(results), 'variants;', sum('error' in x for x in results), 'failures')
if any('error' in item for item in results):
    raise SystemExit(1)

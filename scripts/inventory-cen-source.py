#!/usr/bin/env python3
"""Capture EN 16931 source metadata; does not execute or validate rules."""
import hashlib, json, zipfile
from pathlib import Path
from xml.etree import ElementTree as ET

archive = Path('var/upstream/cen/source.zip')
out = Path('docs/validation/inventories')
out.mkdir(parents=True, exist_ok=True)
sha = lambda b: hashlib.sha256(b).hexdigest()
ns = {'s': 'http://purl.oclc.org/dsdl/schematron'}
commit = 'd0dea7300c2ad60d50af4a4f31e122fdbf7c0ed3'
with zipfile.ZipFile(archive) as z:
    names = z.namelist()
    root = names[0]
    for syntax, profiles in [('ubl', [('en16931-ubl-invoice', 27), ('en16931-ubl-creditnote', 28)]), ('cii', [('en16931-cii', 29)])]:
        source = f'{syntax}/schematron/preprocessed/EN16931-{syntax.upper()}-validation-preprocessed.sch'
        data = z.read(root + source)
        tree = ET.fromstring(data)
        assertions = []
        for pattern in tree.findall('s:pattern', ns):
            for rule in pattern.findall('s:rule', ns):
                for node in list(rule):
                    if node.tag not in (f"{{{ns['s']}}}assert", f"{{{ns['s']}}}report"):
                        continue
                    assertions.append({'id': node.get('id'), 'severity': node.get('flag'), 'pattern': pattern.get('id'), 'context': rule.get('context'), 'kind': node.tag.rsplit('}', 1)[-1], 'constant_true': node.get('test', '').strip() in ('true()', 'true( )'), 'witness_status': 'not established'})
        assets = []
        for name in names:
            rel = name.removeprefix(root)
            if not name.endswith('/') and (rel.startswith(f'{syntax}/schematron/') and rel.endswith('.sch') or rel.startswith(f'{syntax}/schema/') and rel.endswith('.xsd')):
                assets.append({'path': rel, 'sha256': sha(z.read(name))})
        for profile, issue in profiles:
            result = {'schema_version': 1, 'issue': issue, 'profile': profile, 'family': 'EN 16931', 'version': 'validation-1.3.17', 'source_repository': 'https://github.com/ConnectingEurope/eInvoicing-EN16931', 'source_commit': commit, 'source_archive_sha256': sha(archive.read_bytes()), 'rule_asset': source, 'rule_asset_sha256': sha(data), 'selection': 'All preprocessed assertions are candidates; syntax-specific applicability and runtime activation require reconciliation. No fixture coverage is asserted.', 'assets_scope': 'Source Schematron and schema XSD files under this syntax; code-list assertions are part of the preprocessed Schematron. Release bundles and external lists are not inventoried here.', 'assets': assets, 'assertions': assertions}
            (out / f'{profile}-1.3.17.json').write_text(json.dumps(result, indent=2, ensure_ascii=False) + '\n')
